// ArtifactCatalogPaths.cs – Ort der Datei des Artefakt-Verzeichnisses
// Zweck: Default = ‹%LOCALAPPDATA%›\ClaudeCockpit\artifacts\catalog.db (eine Datei für alle Projekte); ForTesting =
//        ‹ordner›\catalog.db für die Prüf-Option --cockpit-artifact-catalog. Rein, ohne Dateizugriff; wirft nur bei leerem
//        Ordner (ArgumentException).
// Stand: 2026-11-19
namespace ClaudeCockpit.Core.Artifacts;

public static class ArtifactCatalogPaths
{
    public const string FileName = "catalog.db";

    /// <summary><c>‹localAppData›\ClaudeCockpit\artifacts\catalog.db</c>.</summary>
    public static string Default(string localAppData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);
        return Path.Combine(localAppData, "ClaudeCockpit", "artifacts", FileName);
    }

    /// <summary><c>‹folder›\catalog.db</c> (Prüf-Option).</summary>
    public static string ForTesting(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return Path.Combine(folder, FileName);
    }
}
