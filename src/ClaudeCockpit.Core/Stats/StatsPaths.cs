// StatsPaths.cs – Ort der Datei der Statistik
// Zweck: Default = ‹%LOCALAPPDATA%›\ClaudeCockpit\stats\stats.db (eine Datei für alle Projekte); ForTesting = ‹ordner›\stats.db
//        für die Prüf-Option --cockpit-stats-data. Rein, ohne Dateizugriff; wirft nur bei leerem Ordner (ArgumentException).
//        SeenPath = hints-seen.json neben stats.db.
//        StandPath/ReportPath/RequestsFolder = stats-stand.json, hints-report.json, requests neben stats.db.
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Stats;

public static class StatsPaths
{
    public const string FileName = "stats.db";

    /// <summary><c>‹localAppData›\ClaudeCockpit\stats\stats.db</c>.</summary>
    public static string Default(string localAppData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppData);
        return Path.Combine(localAppData, "ClaudeCockpit", "stats", FileName);
    }

    public const string SeenFileName = "hints-seen.json";

    /// <summary><c>hints-seen.json</c> neben der Datenbank (folgt der Prüf-Option).</summary>
    public static string SeenPath(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        return Path.Combine(Path.GetDirectoryName(databasePath) ?? "", SeenFileName);
    }

    public const string StandFileName = "stats-stand.json", ReportFileName = "hints-report.json", RequestsFolderName = "requests";

    /// <summary><c>stats-stand.json</c> neben der Datenbank.</summary>
    public static string StandPath(string databasePath) => Sibling(databasePath, StandFileName);

    /// <summary><c>hints-report.json</c> neben der Datenbank.</summary>
    public static string ReportPath(string databasePath) => Sibling(databasePath, ReportFileName);

    /// <summary>Ordner <c>requests</c> neben der Datenbank (Bitten um Nachzählen).</summary>
    public static string RequestsFolder(string databasePath) => Sibling(databasePath, RequestsFolderName);

    private static string Sibling(string databasePath, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        return Path.Combine(Path.GetDirectoryName(databasePath) ?? "", name);
    }

    /// <summary><c>‹folder›\stats.db</c> (Prüf-Option).</summary>
    public static string ForTesting(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return Path.Combine(folder, FileName);
    }
}
