// HiddenProjects.cs – Logik der in der Zentrale ausgeblendeten Projekte
// Stand: 2026-12-22
using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.StartPage;

/// <summary>Ein ausgeblendetes Projekt der Zentrale.</summary>
/// <param name="Path">Normalisierter vollständiger Pfad (<see cref="RecentFolders.NormalizePath"/>).</param>
/// <param name="HiddenAt">Zeitpunkt des Ausblendens (Uhr des Hosts).</param>
public sealed record HiddenProject(string Path, DateTimeOffset HiddenAt);

/// <summary>Logik der ausgeblendeten Projekte (Regeln im Kopf der Datei).</summary>
public static class HiddenProjects
{
    /// <summary>Höchstens so viele Einträge.</summary>
    public const int Max = 500;

    /// <summary>Längeres JSON gilt als kaputt; <see cref="HiddenProjectStore"/> nimmt dieselbe Zahl als Grenze in Bytes.</summary>
    internal const int MaxJsonLength = 1024 * 1024;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    /// <summary>Blendet <paramref name="path"/> ab <paramref name="now"/> aus und ersetzt einen früheren Eintrag für
    /// denselben Ordner. Pfad ohne Laufwerk → <see cref="ArgumentException"/>.</summary>
    public static IReadOnlyList<HiddenProject> Hide(IReadOnlyList<HiddenProject> list, string path, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(path);
        var normalized = RecentFolders.NormalizePath(path);
        if (!Path.IsPathFullyQualified(normalized))
            throw new ArgumentException($"Kein vollständiger Pfad: „{path}“.", nameof(path));   // de: Programmierfehler
        return list
            .Where(p => !RecentFolders.SamePath(p.Path, normalized))
            .OrderByDescending(p => p.HiddenAt)
            .Take(Max - 1)
            .Prepend(new HiddenProject(normalized, now))
            .ToArray();
    }

    /// <summary>Entfernt jeden Eintrag für denselben Ordner wie <paramref name="path"/>; die übrigen bleiben.</summary>
    public static IReadOnlyList<HiddenProject> Unhide(IReadOnlyList<HiddenProject> list, string path)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(path);
        return list.Where(p => !RecentFolders.SamePath(p.Path, path)).ToArray();
    }

    /// <summary>Regel der Sprungliste: ausgeblendet, solange dort seit dem Ausblenden kein Claude gestartet wurde.</summary>
    public static bool IsHidden(IReadOnlyList<HiddenProject> list, RecentFolder folder)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(folder);
        return list.Any(p => folder.LastUsed <= p.HiddenAt && RecentFolders.SamePath(p.Path, folder.Path));
    }

    /// <summary>Datei-Format <c>{"projects":[{"path":…,"hiddenAt":…}]}</c>, Zeit über <see cref="IsoTime.Format"/>.</summary>
    public static string ToJson(IReadOnlyList<HiddenProject> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("projects");
            foreach (var project in list)
            {
                writer.WriteStartObject();
                writer.WriteString("path", project.Path);
                writer.WriteString("hiddenAt", IsoTime.Format(project.HiddenAt));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Liest das Datei-Format; kaputt, fremd oder zu groß → leere Liste. Wirft nie.</summary>
    public static IReadOnlyList<HiddenProject> FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJsonLength)
            return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGet("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
                return [];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<HiddenProject>();
            foreach (var element in projects.EnumerateArray())
            {
                if (TryEntry(element) is not { } entry || !seen.Add(entry.Path)) continue;
                result.Add(entry);
                if (result.Count == Max) break;
            }
            return result.ToArray();
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return [];   // ArgumentException: ein einsames Ersatzzeichen im .NET-String (JsonDocument.Parse)
        }
    }

    /// <summary>Ein Eintrag; null bei falschem Typ, ungültigem oder unvollständigem Pfad oder fehlender Zeit.</summary>
    private static HiddenProject? TryEntry(JsonElement element)
    {
        if (!element.TryGet("path", out var pathValue) || !pathValue.TryGetString(out var raw))
            return null;
        if (!element.TryGet("hiddenAt", out var timeValue) || timeValue.ValueKind != JsonValueKind.String)
            return null;
        DateTimeOffset hiddenAt;
        try
        {
            if (!timeValue.TryGetDateTimeOffset(out hiddenAt))
                return null;
        }
        catch (InvalidOperationException)
        {
            return null;   // einsames Ersatzzeichen im Text
        }
        var path = RecentFolders.NormalizePath(raw);
        return Path.IsPathFullyQualified(path) ? new HiddenProject(path, hiddenAt) : null;
    }
}
