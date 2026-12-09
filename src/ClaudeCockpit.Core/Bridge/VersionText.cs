// VersionText.cs – Version des Cockpits als „Major.Minor.Build“ für Startseite, Protokoll und Sitzungsdaten
// Stand: 2026-11-09

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Formatiert die Version des Cockpits mit drei Stellen.</summary>
public static class VersionText
{
    /// <summary>„1.0.0“ aus 1.0.0.0; fehlende Stellen gelten als 0, ohne Version „0.0.0“.</summary>
    public static string Format(Version? version) =>
        version is null
            ? "0.0.0"
            : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
}
