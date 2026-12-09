// RecentFolders.cs – Logik der gemeinsamen Ordnerliste „zuletzt geöffnet“ (Startseite und Sprungliste)
// Stand: 2026-11-09
using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Ein Ordner der Liste „zuletzt geöffnet“.</summary>
/// <param name="Path">Normalisierter vollständiger Pfad (<see cref="RecentFolders.NormalizePath"/>).</param>
/// <param name="LastUsed">Zeitpunkt des letzten Starts von Claude in diesem Ordner.</param>
public sealed record RecentFolder(string Path, DateTimeOffset LastUsed);

/// <summary>Logik der gemeinsamen Ordnerliste. Regeln im Kopf der Datei.</summary>
public static class RecentFolders
{
    /// <summary>Höchstens so viele Ordner stehen in der Liste.</summary>
    public const int Max = 20;

    /// <summary>Längeres JSON gilt als kaputt; <see cref="RecentFolderStore"/> nimmt dieselbe Zahl
    /// als Grenze in Bytes.</summary>
    internal const int MaxJsonLength = 256 * 1024;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    /// <summary>Stellt <paramref name="path"/> mit der Zeit <paramref name="now"/> nach oben, entfernt andere Einträge
    /// für denselben Ordner und kürzt auf <see cref="Max"/>. Pfad ohne Laufwerk → <see cref="ArgumentException"/>.</summary>
    public static IReadOnlyList<RecentFolder> Touch(IReadOnlyList<RecentFolder> list, string path, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(path);
        var normalized = NormalizePath(path);
        if (!Path.IsPathFullyQualified(normalized))
            throw new ArgumentException($"Kein vollständiger Pfad: „{path}“.", nameof(path));
        return list
            .Where(f => !SamePath(f.Path, normalized))
            .Prepend(new RecentFolder(normalized, now))
            .Take(Max)
            .ToArray();
    }

    /// <summary>Entfernt jeden Eintrag für denselben Ordner wie <paramref name="path"/>; die übrigen bleiben.</summary>
    public static IReadOnlyList<RecentFolder> Remove(IReadOnlyList<RecentFolder> list, string path)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(path);
        return list.Where(f => !SamePath(f.Path, path)).ToArray();
    }

    /// <summary>Normalisierte Form eines vollständigen Pfads; „X:“ → „X:\“ ohne GetFullPath; Pfade ohne Laufwerk
    /// unverändert. Wirft nur bei <c>null</c>.</summary>
    public static string NormalizePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path is [var drive, ':'] && char.IsAsciiLetter(drive))
            return path + @"\";
        if (!Path.IsPathFullyQualified(path))
            return path;
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException
                                      or System.Security.SecurityException)
        {
            return path;   // ungültiges Zeichen oder zu lang: so lassen, wie es ist
        }
    }

    /// <summary>Derselbe Ordner: normalisierte Pfade gleich ohne Rücksicht auf Groß- und Kleinschreibung.</summary>
    public static bool SamePath(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return string.Equals(NormalizePath(a), NormalizePath(b), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Datei-Format <c>{"folders":[{"path":…,"lastUsed":…}]}</c>, Zeit über <see cref="IsoTime.Format"/>.</summary>
    public static string ToJson(IReadOnlyList<RecentFolder> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("folders");
            foreach (var folder in list)
            {
                writer.WriteStartObject();
                writer.WriteString("path", folder.Path);
                writer.WriteString("lastUsed", IsoTime.Format(folder.LastUsed));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Liest das Datei-Format; kaputt, fremd oder zu groß → leere Liste. Wirft nie.</summary>
    public static IReadOnlyList<RecentFolder> FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength)
            return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGet("folders", out var folders) || folders.ValueKind != JsonValueKind.Array)
                return [];
            var result = new List<RecentFolder>();
            foreach (var element in folders.EnumerateArray())
            {
                // Beide Pfade sind schon normalisiert: Vergleich wie SamePath, ohne erneut zu normalisieren.
                if (TryEntry(element) is not { } entry
                    || result.Any(f => string.Equals(f.Path, entry.Path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                result.Add(entry);
                if (result.Count == Max)
                    break;
            }
            return result.ToArray();
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            // ArgumentException: ein einsames Ersatzzeichen im .NET-String.
            return [];
        }
    }

    /// <summary>Ein Eintrag; null bei falschem Typ, ungültigem oder unvollständigem Pfad oder fehlender Zeit.</summary>
    private static RecentFolder? TryEntry(JsonElement element)
    {
        if (!element.TryGet("path", out var pathValue) || !pathValue.TryGetString(out var raw))
            return null;
        if (!element.TryGet("lastUsed", out var timeValue) || timeValue.ValueKind != JsonValueKind.String)
            return null;
        DateTimeOffset lastUsed;
        try
        {
            if (!timeValue.TryGetDateTimeOffset(out lastUsed))
                return null;
        }
        catch (InvalidOperationException)
        {
            return null;   // einsames Ersatzzeichen im Text
        }
        var path = NormalizePath(raw);
        return Path.IsPathFullyQualified(path) ? new RecentFolder(path, lastUsed) : null;
    }
}
