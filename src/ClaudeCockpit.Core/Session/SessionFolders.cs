// SessionFolders.cs – Ort der Sitzungsdateien für Claudes Hooks und Regel für ihr Aufräumen
// Stand: 2026-11-18
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Session;

/// <summary>
/// Plan für einen Sitzungsordner: <see cref="Expired"/> = abgelaufen (sonst alles andere leer bzw. false);
/// <see cref="DeleteEntries"/> = Namen der Einträge (Dateien und Unterordner), die weg sollen – nie die Sitzungsdatei;
/// <see cref="CheckSettings"/> = die Sitzungsdatei ist da und soll auf Cockpit-Hooks geprüft werden;
/// <see cref="DeleteFolder"/> = keine Sitzungsdatei, der Ordner ist nach dem Löschen leer und soll weg.
/// </summary>
public sealed record SessionFolderCleanup(bool Expired, IReadOnlyList<string> DeleteEntries, bool CheckSettings, bool DeleteFolder);

public static partial class SessionFolders
{
    /// <summary>So viele Tage bleiben Sitzungsordner unberührt; ältere räumt die App beim Start auf.</summary>
    public const int RetentionDays = 2;

    /// <summary>Name der Sitzungsdatei im Ordner der Sitzung.</summary>
    public const string SettingsFileName = "hooks.json";

    private static readonly SessionFolderCleanup Nothing = new(false, [], false, false);

    /// <summary><c>&lt;localAppData&gt;\ClaudeCockpit\sessions</c>.</summary>
    public static string Root(string localAppData) => Path.Combine(localAppData, "ClaudeCockpit", "sessions");

    /// <summary><c>&lt;localAppData&gt;\ClaudeCockpit\sessions\&lt;id im Format D&gt;\hooks.json</c>.</summary>
    public static string SettingsPath(string localAppData, Guid id) =>
        Path.Combine(Root(localAppData), id.ToString("D"), SettingsFileName);

    /// <summary>Name der Konfiguration des Weiterleiters der Statuszeile neben der Sitzungsdatei.</summary>
    public const string StatusLineFileName = Usage.StatusLineForwarding.ConfigFileName;

    /// <summary><c>&lt;localAppData&gt;\ClaudeCockpit\sessions\&lt;id im Format D&gt;\statusline.json</c> (neben
    /// <see cref="SettingsPath"/>).</summary>
    public static string StatusLinePath(string localAppData, Guid id) =>
        Path.Combine(Root(localAppData), id.ToString("D"), StatusLineFileName);

    /// <summary>Name der Datei mit dem Server <c>cockpit-aufgaben</c> für <c>--mcp-config</c> neben der Sitzungsdatei.</summary>
    public const string McpConfigFileName = Mcp.McpConfigFile.FileName;

    /// <summary><c>&lt;localAppData&gt;\ClaudeCockpit\sessions\&lt;id im Format D&gt;\mcp.json</c>.</summary>
    public static string McpConfigPath(string localAppData, Guid id) =>
        Path.Combine(Root(localAppData), id.ToString("D"), McpConfigFileName);

    /// <summary>
    /// Ob der Ordner <paramref name="folderName"/> (nur der Name, ohne Pfad) ein Sitzungsordner ist, dessen letzte
    /// Änderung (<paramref name="lastWriteUtc"/>) mehr als <see cref="RetentionDays"/> Tage vor <paramref name="nowUtc"/>
    /// liegt. Genau zwei Tage alt bleibt er.
    /// </summary>
    public static bool IsExpired(string? folderName, DateTime lastWriteUtc, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(folderName) || !GuidName().IsMatch(folderName)) return false;
        return nowUtc - lastWriteUtc > TimeSpan.FromDays(RetentionDays);
    }

    /// <summary>
    /// Was das Aufräumen mit dem Ordner <paramref name="folderName"/> tut (Regeln im Kopf der Datei).
    /// <paramref name="entryNames"/> = Namen der Einträge darin (ohne Pfad); die Sitzungsdatei erkennt der Vergleich
    /// ohne Groß-/Kleinschreibung wie unter Windows; Schreibweisen mit Punkten oder Leerzeichen am Ende bleiben liegen. Nicht abgelaufen (<see cref="IsExpired"/>) oder <paramref name="folderIsLink"/> → nichts.
    /// </summary>
    public static SessionFolderCleanup PlanCleanup(string? folderName, DateTime lastWriteUtc, DateTime nowUtc,
                                                   IReadOnlyList<string> entryNames, bool folderIsLink)
    {
        ArgumentNullException.ThrowIfNull(entryNames);
        // Ein Verweis (Junction, symbolischer Link) als Ordner wird nie angefasst: Einträge zu löschen träfe sein Ziel.
        if (folderIsLink || !IsExpired(folderName, lastWriteUtc, nowUtc)) return Nothing;

        var hasSettings = false;
        var keepsEntry = false;
        var delete = new List<string>();
        foreach (var name in entryNames)
        {
            if (string.Equals(name, SettingsFileName, StringComparison.OrdinalIgnoreCase)) hasSettings = true;
            // bleibt liegen, der Ordner ist dann nicht leer; ebenso statusline.json
            else if (IsKeptName(name)) keepsEntry = true;
            else delete.Add(name);
        }
        return new SessionFolderCleanup(true, delete, hasSettings, !hasSettings && !keepsEntry);
    }

    // Windows ignoriert Punkte und Leerzeichen am Ende eines Namens (über \?\-Pfade entstehen „hooks.json.“ oder
    // „hooks.json “ als eigene Einträge); File.Delete löste sie über GetFullPath zur echten hooks.json auf. Dieselbe Regel
    // für statusline.json und mcp.json, die in jeder Schreibweise bleiben.
    private static bool IsKeptName(string name)
    {
        var trimmed = name.TrimEnd('.', ' ');
        return string.Equals(trimmed, SettingsFileName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, StatusLineFileName, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, McpConfigFileName, StringComparison.OrdinalIgnoreCase);
    }

    // [0-9a-fA-F] statt \d bzw. Guid.TryParseExact: keine Ziffern anderer Schriften, kein Leerraum am Rand.
    [GeneratedRegex(@"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex GuidName();
}
