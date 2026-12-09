// CentralPrefs.cs – Ansicht der Zentrale: central.listMode, central.period, central.onlyActive als eine Wahl
// Stand: 2026-11-23
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Central;

/// <summary>Eine Wahl der Ansicht der Zentrale (Kopf).</summary>
public sealed record CentralPrefs
{
    private const char Separator = '|';

    public CentralPrefs(string listMode, string period, bool onlyActive, string? artifactsSort = null)
    {
        ArgumentNullException.ThrowIfNull(listMode);
        ArgumentNullException.ThrowIfNull(period);
        if (!CockpitConfig.CentralListModeValues.Contains(listMode, StringComparer.Ordinal))
            throw new ArgumentException("Unbekannte Ordnung der Liste.", nameof(listMode));
        if (!CockpitConfig.CentralPeriodValues.Contains(period, StringComparer.Ordinal))
            throw new ArgumentException("Unbekannter Zeitraum.", nameof(period));
        if (artifactsSort is not null && !CockpitConfig.CentralArtifactsSortValues.Contains(artifactsSort, StringComparer.Ordinal))
            throw new ArgumentException("Unbekannte Sortierung der Artefakte.", nameof(artifactsSort));
        ListMode = listMode;
        Period = period;
        OnlyActive = onlyActive;
        ArtifactsSort = artifactsSort;
    }

    /// <summary><c>central.listMode</c>: <c>project</c> oder <c>time</c>.</summary>
    public string ListMode { get; }

    public string Period { get; }

    /// <summary><c>central.onlyActive</c>.</summary>
    public bool OnlyActive { get; }

    /// <summary><c>central.artifactsSort</c> (<see cref="CockpitConfig.CentralArtifactsSortValues"/>) oder null = unverändert lassen.</summary>
    public string? ArtifactsSort { get; }

    /// <summary>Die Wahl der Konfiguration (mit der Sortierung der Artefakte).</summary>
    public static CentralPrefs Of(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new CentralPrefs(config.CentralListMode, config.CentralPeriod, config.CentralOnlyActive, config.CentralArtifactsSort);
    }

    /// <summary>Wert für die ConfigSaveQueue.</summary>
    public string Encode() => $"{ListMode}{Separator}{Period}{Separator}{(OnlyActive ? "true" : "false")}"
        + (ArtifactsSort is null ? "" : $"{Separator}{ArtifactsSort}");

    /// <summary>Gegenstück zu <see cref="Encode"/>; ein anderer Wert wirft <see cref="ArgumentException"/>.</summary>
    public static CentralPrefs Decode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var parts = value.Split(Separator);
        if (parts.Length is not (3 or 4) || parts[2] is not ("true" or "false"))
            throw new ArgumentException("Kein Wert der Ansicht der Zentrale.", nameof(value));
        return new CentralPrefs(parts[0], parts[1], parts[2] == "true", parts.Length == 4 ? parts[3] : null);
    }

    /// <summary>Die Schlüssel für <see cref="ConfigStore.SaveJsonValues"/> (ein Schreiben): die drei der Ansicht und, nur mit
    /// Wert, <c>central.artifactsSort</c>.</summary>
    public IReadOnlyList<KeyValuePair<string, JsonNode?>> ConfigValues()
    {
        List<KeyValuePair<string, JsonNode?>> values =
        [
            new("central.listMode", JsonValue.Create(ListMode)),
            new("central.period", JsonValue.Create(Period)),
            new("central.onlyActive", JsonValue.Create(OnlyActive)),
        ];
        if (ArtifactsSort is not null) values.Add(new("central.artifactsSort", JsonValue.Create(ArtifactsSort)));
        return values;
    }

    /// <summary>Die Konfiguration mit dieser Wahl; alle übrigen Felder bleiben.</summary>
    public CockpitConfig ApplyTo(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var next = config with { CentralListMode = ListMode, CentralPeriod = Period, CentralOnlyActive = OnlyActive };
        return ArtifactsSort is null ? next : next with { CentralArtifactsSort = ArtifactsSort };
    }
}
