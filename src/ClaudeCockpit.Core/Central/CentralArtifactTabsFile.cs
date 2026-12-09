// CentralArtifactTabsFile.cs – gemerkte Reiter der Anzeige claude.ai der Zentrale in central-artifact-tabs.json
// Zweck: Die Zentrale merkt Reihenfolge, vorderen Reiter und je
//        Reiter Schlüssel, normalisierten Link und Titel im Ordner der Statusdateien, damit sie nach einem Neustart die Reiter
//        wieder anbietet und ein Cockpit ohne Anfrage weiß, ob ein Artefakt dort schon als Reiter steht (CentralArtifactJump).
// Stand: 2026-11-25
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Central;

/// <summary>Gemerkte Reiter: Reihenfolge und Schlüssel des vorderen (null ohne Reiter).</summary>
public sealed record CentralArtifactTabsData(IReadOnlyList<ArtifactTabEntry> Tabs, string? Front);

/// <summary>Lesen und Schreiben von <c>central-artifact-tabs.json</c> (Regeln im Kopf der Datei).</summary>
public static class CentralArtifactTabsFile
{
    public const string FileName = "central-artifact-tabs.json";

    private sealed record FileDto(string? Front, List<EntryDto?>? Tabs);
    private sealed record EntryDto(string? Key, string? Url, string? Title);

    /// <summary>Schreibt die Reiter nach <c>‹folder›\central-artifact-tabs.json</c>; false bei Übergröße (> 64 KB) oder
    /// Dateifehler, die alte Fassung bleibt dann stehen.</summary>
    public static bool Save(string folder, CentralArtifactTabsData data)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(data);
        var bytes = Serialize(data);
        if (bytes.Length > CockpitStatusStore.MaxBytes) return false;
        var path = Path.Combine(folder, FileName);
        if (CockpitStatusStore.ReadSmallFile(path) is { } old && old.AsSpan().SequenceEqual(bytes)) return true;
        return CockpitStatusStore.TryWriteAtomic(path, bytes);
    }

    /// <summary>Ob <see cref="Save"/> die Reiter wegen der Größe (> 64 KB) nicht schreibt – der Aufrufer unterscheidet damit
    /// „zu groß“ von einem Dateifehler (zwei feste Protokollzeilen).</summary>
    public static bool IsTooLarge(CentralArtifactTabsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Serialize(data).Length > CockpitStatusStore.MaxBytes;
    }

    private static byte[] Serialize(CentralArtifactTabsData data)
    {
        var clean = Clean(data.Tabs, data.Front);
        var dto = new FileDto(clean.Front, clean.Tabs.Select(e => (EntryDto?)new EntryDto(e.Key, e.Url, e.Title)).ToList());
        return JsonSerializer.SerializeToUtf8Bytes(dto, Json.Web);
    }
    /// <summary>Löscht die Reiterdatei (nur Abmelden im Cockpit ohne erreichbare Zentrale, <see cref="CentralArtifactSignOutPlan"/>).
    /// true, wenn sie danach fehlt (auch, wenn sie schon fehlte); false bei einem Dateifehler. Wirft nie.</summary>
    public static bool Delete(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            File.Delete(Path.Combine(folder, FileName));   // eine fehlende Datei ist kein Fehler
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;   // ohne Ordner gibt es auch die Datei nicht
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Die gemerkten Reiter; fehlt, unlesbar, zu groß oder kein JSON → null.</summary>
    public static CentralArtifactTabsData? Load(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (CockpitStatusStore.ReadSmallFile(Path.Combine(folder, FileName)) is not { } raw) return null;
        try
        {
            var dto = JsonSerializer.Deserialize<FileDto>(CockpitStatusStore.WithoutBom(raw), Json.Web);
            if (dto?.Tabs is null) return null;
            var entries = dto.Tabs.Where(e => e is not null).Select(e => new ArtifactTabEntry(e!.Key ?? "", e.Url ?? "", e.Title));
            return Clean(entries, dto.Front);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException
                                      or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Ob ein Reiter den Schlüssel <paramref name="key"/> oder den normalisierten Link <paramref name="normalizedUrl"/>
    /// hat (Ordinal).</summary>
    public static bool Contains(CentralArtifactTabsData data, string key, string normalizedUrl)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Tabs.Any(t => string.Equals(t.Key, key, StringComparison.Ordinal)
                                  || string.Equals(t.Url, normalizedUrl, StringComparison.Ordinal));
    }

    private static CentralArtifactTabsData Clean(IEnumerable<ArtifactTabEntry> entries, string? front)
    {
        var result = new List<ArtifactTabEntry>();
        foreach (var e in entries)
        {
            if (e is null || string.IsNullOrEmpty(e.Key) || !ArtifactLinks.TryNormalize(e.Url, out var url)) continue;
            if (result.Any(t => t.Key == e.Key || t.Url == url)) continue;
            result.Add(new ArtifactTabEntry(e.Key, url, string.IsNullOrWhiteSpace(e.Title) ? null : e.Title));
        }
        var frontKey = front is not null && result.Any(t => t.Key == front) ? front : result.Count > 0 ? result[0].Key : null;
        return new CentralArtifactTabsData(result, frontKey);
    }
}
