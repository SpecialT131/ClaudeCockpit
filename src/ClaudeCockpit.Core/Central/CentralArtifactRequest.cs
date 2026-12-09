// CentralArtifactRequest.cs – Wunsch „dieses Artefakt als Reiter der Zentrale zeigen“ in central-artifact-request.json
// Zweck: Ein Cockpit legt den Wunsch (Schlüssel, normalisierter Link, Titel,
//        Zeitpunkt) im Ordner der Statusdateien ab und schickt der Zentrale den Befehl CentralShowArtifact; die Zentrale holt
//        ihn mit TryTake. Mehrere Wünsche kurz hintereinander: Save ersetzt die Datei atomar, der letzte gilt.
// Stand: 2026-11-25
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ein Wunsch an die Zentrale; <paramref name="Url"/> ist der normalisierte Link.</summary>
public sealed record CentralArtifactRequestData(string Key, string Url, string? Title, DateTimeOffset At);

/// <summary>Ablegen und Abholen des Wunsches (Regeln im Kopf der Datei).</summary>
public static class CentralArtifactRequest
{
    public const string FileName = "central-artifact-request.json";

    /// <summary>Älter als diese Frist gilt ein Wunsch nicht mehr.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan MaxFuture = TimeSpan.FromSeconds(5);
    private const int MaxKeyChars = 1024;

    private sealed record Dto(string? Key, string? Url, string? Title, DateTimeOffset At);

    /// <summary>Legt den Wunsch ab (ersetzt einen früheren); false bei ungültigem Schlüssel oder Link, Übergröße oder Dateifehler.</summary>
    public static bool Save(string folder, CentralArtifactRequestData request)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(request);
        if (!IsValidKey(request.Key) || !ArtifactLinks.TryNormalize(request.Url, out var url)) return false;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Dto(request.Key, url, request.Title, request.At), Json.Web);
        if (bytes.Length > CockpitStatusStore.MaxBytes) return false;
        return CockpitStatusStore.TryWriteAtomic(Path.Combine(folder, FileName), bytes);
    }

    /// <summary>Nimmt den eigenen Wunsch zurück, wenn die Zentrale ihn nicht bekommen hat (Sprung gescheitert, Zentrale nicht
    /// gestartet): sonst öffnete eine später gestartete Zentrale ihn innerhalb von <see cref="MaxAge"/> noch. Löscht die Datei,
    /// falls es sie gibt; wirft nie.</summary>
    public static void Discard(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        try
        {
            File.Delete(Path.Combine(folder, FileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // gesperrt: der Wunsch verfällt nach MaxAge von selbst
        }
    }
    /// <summary>Holt den Wunsch, löscht die Datei immer; null, wenn es keinen gültigen und frischen gibt.</summary>
    public static CentralArtifactRequestData? TryTake(string folder, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var path = Path.Combine(folder, FileName);
        var mine = path + "." + Guid.NewGuid().ToString("N") + ".taken.tmp";
        try
        {
            File.Move(path, mine);   // atomar: ein neuer Wunsch danach landet wieder unter dem Namen der Datei
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;   // fehlt oder gesperrt
        }
        try
        {
            if (CockpitStatusStore.ReadSmallFile(mine) is not { } raw) return null;
            var dto = JsonSerializer.Deserialize<Dto>(CockpitStatusStore.WithoutBom(raw), Json.Web);
            if (dto is null || !IsValidKey(dto.Key) || !ArtifactLinks.TryNormalize(dto.Url, out var url)) return null;
            var age = now - dto.At;
            if (age > MaxAge || -age > MaxFuture) return null;
            return new CentralArtifactRequestData(dto.Key!, url, string.IsNullOrWhiteSpace(dto.Title) ? null : dto.Title, dto.At);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException
                                      or NotSupportedException)
        {
            return null;
        }
        finally
        {
            try { File.Delete(mine); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsValidKey(string? key) => !string.IsNullOrEmpty(key) && key.Length <= MaxKeyChars;
}
