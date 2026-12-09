// CentralRecentMessages.cs – „Letzte Nachrichten“ der Zentrale: das Ende des Protokolls einer Hauptsitzung lesen, nur lesend
// Stand: 2026-11-20
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Text;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Central;

/// <summary>Woher die „Letzten Nachrichten“ kamen (nur für die Protokollzeile des Aufrufers).</summary>
public enum CentralRecentSource { None, Claude, Archive }

/// <summary>Ergebnis von <see cref="CentralRecentMessages.Load"/>: Einträge (älteste zuerst) und
/// <see cref="CentralMessagesErrors"/> bzw. null; bei failed der Typ der ersten Ausnahme (nur fürs Protokoll, nie ihre
/// Meldung).</summary>
public sealed record CentralRecentResult(IReadOnlyList<CentralMessageItem> Items, string? Error, CentralRecentSource Source,
                                        string? Failure = null);

public static class CentralRecentMessages
{
    /// <summary>Höchstens so viele Einträge.</summary>
    public const int MaxItems = HostMessages.MaxCentralMessageItems;

    /// <summary>Höchstens so viele Zeichen je Text samt „…“ (= HostMessages).</summary>
    public const int MaxChars = HostMessages.MaxCentralMessageChars;

    /// <summary>Erstes Fenster am Ende der Datei.</summary>
    public const long FirstWindow = 1L << 20;   // 1 MiB

    /// <summary>Größtes Fenster (1, 4, 16 MiB: höchstens ≈ 21 MiB gelesen).</summary>
    public const long MaxWindow = 16L << 20;

    /// <summary>Höchstens so viele Projektordner durchsucht TranscriptIn ohne bekannten Projektordner.</summary>
    public const int MaxProjectDirs = 10_000;

    private const int WindowGrowth = 4;
    private const int SkipChunk = 4096;
    private const string AnswerSeparator = "\n\n";
    private const string Ellipsis = "…";

    private static readonly EnumerationOptions ProjectDirs = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    /// <summary>„Letzte Nachrichten“ einer Sitzung (Quelle und Regeln im Kopf).</summary>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (ClaudeHome.ProjectsDir); null = unbekannt.</param>
    /// <param name="projectDir">Claudes Projektordner der Sitzung aus den Daten; null = unbekannt.</param>
    /// <param name="archiveFolders">Ablageorte des Archivs (jetzige Orte der Konfiguration).</param>
    /// <param name="claudeRoots">Claudes Ordner (<see cref="ClaudeHome.RootOf"/>) – nie ein Archiv-Ort.</param>
    public static CentralRecentResult Load(string sessionId, string? projectsDir, string? projectDir,
                                           IReadOnlyList<string> archiveFolders, IReadOnlyList<string> claudeRoots,
                                           CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        ArgumentNullException.ThrowIfNull(archiveFolders);
        ArgumentNullException.ThrowIfNull(claudeRoots);
        string? failure = null;   // Typ der ersten Ausnahme (failed)

        if (TranscriptIn(projectsDir, projectDir, sessionId) is { } path)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                                                  bufferSize: 1);
                if (stream.Length > 0)
                    return new CentralRecentResult(ReadTail(stream, ct), null, CentralRecentSource.Claude);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // gerade verschwunden: weiter mit dem Archiv
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failure ??= e.GetType().Name;   // gesperrt oder keine Rechte: vielleicht hat das Archiv eine Kopie
            }
        }

        if (HandoffArguments.IsSessionId(sessionId))
        {
            foreach (var folder in archiveFolders)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (FromArchive(folder, claudeRoots, sessionId, ct) is { } items)
                        return new CentralRecentResult(items, null, CentralRecentSource.Archive);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException
                                              or InvalidOperationException or ArgumentException)
                {
                    failure ??= e.GetType().Name;
                }
            }
        }

        return new CentralRecentResult([], failure is not null ? CentralMessagesErrors.Failed : CentralMessagesErrors.NotFound,
                                       CentralRecentSource.None, failure);
    }

    /// <summary>Pfad des Protokolls einer Hauptsitzung in Claudes Ordner (Kopf, Quelle 1) nach der Pfadregel; keiner → null.
    /// Liest nur Verzeichnisse und Dateinamen.</summary>
    public static string? TranscriptIn(string? projectsDir, string? projectDir, string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (!HandoffArguments.IsSessionId(sessionId) || UrlPolicy.CheckLocalPath(projectsDir) is not { } checkedRoot) return null;
        var root = Path.TrimEndingDirectorySeparator(checkedRoot);
        var name = sessionId + ".jsonl";
        if (IsFolderName(projectDir) && Checked(Path.Combine(root, projectDir!, name)) is { } direct && File.Exists(direct))
            return direct;
        try
        {
            if (!Directory.Exists(root)) return null;
            foreach (var dir in Directory.EnumerateDirectories(root, "*", ProjectDirs).Order(StringComparer.OrdinalIgnoreCase)
                                         .Take(MaxProjectDirs))
            {
                if (Checked(Path.Combine(dir, name)) is { } found && found.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(found))
                    return found;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Ordner verschwand oder ist gesperrt: keine Datei
        }
        return null;
    }

    /// <summary>Einträge aus dem Ende von <paramref name="stream"/> (suchbar; Fenster im Kopf). Der Aufrufer besitzt den
    /// Stream.</summary>
    public static IReadOnlyList<CentralMessageItem> ReadTail(Stream stream, CancellationToken ct = default) =>
        ReadTail(stream, FirstWindow, MaxWindow, ct);

    /// <summary>Wie <see cref="ReadTail(Stream, CancellationToken)"/> mit eigenen Fenstern (Tests).</summary>
    internal static IReadOnlyList<CentralMessageItem> ReadTail(Stream stream, long firstWindow, long maxWindow, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfLessThan(firstWindow, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWindow, firstWindow);
        var length = stream.Length;
        for (var window = firstWindow; ; window = Math.Min(maxWindow, window * WindowGrowth))
        {
            ct.ThrowIfCancellationRequested();
            var start = Math.Max(0, length - window);
            var entries = Scan(stream, start, ct);
            var mayBeCut = start > 0 && entries.Count > 0 && entries[0].Role == CentralMessageRoles.Assistant ? 1 : 0;
            if (entries.Count - mayBeCut >= MaxItems || start == 0 || window >= maxWindow)
                return entries.Skip(Math.Max(0, entries.Count - MaxItems)).Select(e => e.ToItem()).ToList();
        }
    }

    // ── Lesen ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Einträge aller ganzen Zeilen ab <paramref name="start"/> (bei start &gt; 0 ab dem ersten Zeilenende).</summary>
    private static List<Entry> Scan(Stream stream, long start, CancellationToken ct)
    {
        if (start > 0)
        {
            if (!SeekPastNewline(stream, start - 1)) return [];
        }
        else
        {
            stream.Seek(0, SeekOrigin.Begin);
        }
        return Entries(ArchiveLineReader.Read(stream), ct);
    }

    /// <summary>Stellt den Stream hinter das erste „\n“ ab <paramref name="from"/>; keins → false.</summary>
    private static bool SeekPastNewline(Stream stream, long from)
    {
        var buffer = new byte[SkipChunk];
        var position = from;
        stream.Seek(from, SeekOrigin.Begin);
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            var nl = Array.IndexOf(buffer, (byte)'\n', 0, read);
            if (nl >= 0)
            {
                stream.Seek(position + nl + 1, SeekOrigin.Begin);
                return true;
            }
            position += read;
        }
        return false;
    }

    /// <summary>Eingaben und Antworten der Zeilen in Reihenfolge (Regeln im Kopf, „Einträge“).</summary>
    private static List<Entry> Entries(IEnumerable<RawLine> lines, CancellationToken ct)
    {
        var entries = new List<Entry>();
        foreach (var line in lines)
        {
            ct.ThrowIfCancellationRequested();
            if (!MayCarryText(line.Json)) continue;
            foreach (var e in ArchiveEvents.FromLine(line, isAgentTranscript: false))
            {
                switch (e.Kind)
                {
                    case ArchiveEventKind.Prompt:
                        entries.Add(new Entry(CentralMessageRoles.User, e.Time, e.Text));
                        break;
                    case ArchiveEventKind.Text when entries.Count > 0 && entries[^1].Role == CentralMessageRoles.Assistant:
                        entries[^1].Append(e.Time, e.Text);
                        break;
                    case ArchiveEventKind.Text:
                        entries.Add(new Entry(CentralMessageRoles.Assistant, e.Time, e.Text));
                        break;
                }
            }
        }
        return entries;
    }

    /// <summary>Vorprüfung (Kopf, „Einträge“): Objekt ohne isSidechain; user/assistant mit Text als Zeichenkette oder einem
    /// Textblock; attachment queued_command. Kaputt → false.</summary>
    private static bool MayCarryText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.Bool("isSidechain")) return false;
            return root.StrictStr("type") switch
            {
                "user" or "assistant" => HasText(root),
                "attachment" => root.TryGet("attachment", out var a) && a.StrictStr("type") == "queued_command",
                _ => false,
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool HasText(JsonElement root)
    {
        if (!root.TryGet("message", out var message) || !message.TryGet("content", out var content)) return false;
        if (content.ValueKind == JsonValueKind.String) return true;
        if (content.ValueKind != JsonValueKind.Array) return false;
        foreach (var block in content.EnumerateArray())
            if (block.ValueKind == JsonValueKind.String || block.StrictStr("type") == "text") return true;
        return false;
    }

    // ── Archiv ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Einträge aus der Kopie im Ablageort <paramref name="folder"/> (nur lesend); keine Kopie → null.</summary>
    private static IReadOnlyList<CentralMessageItem>? FromArchive(string folder, IReadOnlyList<string> claudeRoots, string sessionId,
                                                                 CancellationToken ct)
    {
        using var site = ArchiveSite.OpenReadOnly(folder, claudeRoots);
        if (site.Access != ArchiveAccess.Read || site.Index is not { } index || site.Store is not { } store) return null;
        var main = index.Session(sessionId)?.Agents.FirstOrDefault(a => a.Role == AgentRole.Main && !a.OlderVersion);
        if (main is null) return null;
        using var stream = new DirectorySource(store.SessionsRoot).Open(main.FileRel);
        return stream.Length > 0 ? ReadTail(stream, ct) : null;
    }

    // ── Pfade ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein einzelner Ordnername (kein Pfadteil, kein „.“/„..“, keine ungültigen Zeichen).</summary>
    private static bool IsFolderName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name.IndexOfAny(['\\', '/', ':']) < 0;

    /// <summary>Pfadregel auf den fertigen Pfad (Kopf, „Quelle“).</summary>
    private static string? Checked(string path) => UrlPolicy.CheckLocalPath(path);

    // ── Eintrag ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Eintrag beim Lesen; eine Antwort wächst um weitere Texte derselben Runde (bis über MaxChars).</summary>
    private sealed class Entry(string role, DateTimeOffset? at, string text)
    {
        private readonly StringBuilder _text = new(text);

        public string Role { get; } = role;

        private DateTimeOffset? At { get; set; } = at;

        public void Append(DateTimeOffset? at, string text)
        {
            if (at is not null) At = at;
            if (_text.Length > MaxChars) return;
            _text.Append(AnswerSeparator).Append(text);
        }

        public CentralMessageItem ToItem() =>
            new(Role, At, TextUtil.TruncateWithin(_text.ToString(), MaxChars, Ellipsis));
    }
}
