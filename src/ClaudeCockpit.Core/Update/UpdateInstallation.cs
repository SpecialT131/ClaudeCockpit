// UpdateInstallation.cs – Kennungen der Installation und „läuft dieser Prozess aus dem Installationsordner?“
// Zweck: AppId (Setup) und TestAppId (Prüfinstallation) wie in installer/ClaudeCockpit.iss
//        (ein Test hält beide gleich); UninstallKey = Schlüssel unter HKCU, in dem Inno „InstallLocation“ ablegt;
//        IsInstalledCopy vergleicht den Ordner von processPath mit den Installationsorten – ohne Rücksicht auf Groß-/Kleinschreibung
//        und auf einen Schrägstrich am Ende (Inno schreibt „…\Claude Cockpit\“, Environment.ProcessPath liefert andere Schreibweisen).
//        Ein ungültiger oder nicht vollständiger Pfad passt nie. Rein: kein Registryzugriff, keine Datei (der Aufrufer liest die Orte).
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public static class UpdateInstallation
{
    public const string AppId = "{1F0F5F4F-6DB1-4D24-83D0-84379138F1C0}";
    public const string TestAppId = "{F101D062-2525-4BBF-9537-7FFC9ACFA497}";

    public static string UninstallKey(string appId) =>
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + appId + "_is1";

    public static bool IsInstalledCopy(string? processPath, IEnumerable<string?> installLocations)
    {
        ArgumentNullException.ThrowIfNull(installLocations);
        var processFolder = Normalize(processPath is null ? null : Path.GetDirectoryName(NormalizeFile(processPath)));
        if (processFolder is null) return false;
        foreach (var location in installLocations)
            if (Normalize(location) is { } folder && string.Equals(folder, processFolder, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static string? NormalizeFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>Voll qualifizierter Ordner ohne Trenner am Ende; null bei leer, relativ, ungültig oder nur einer Wurzel.</summary>
    private static string? Normalize(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return null;
        try
        {
            var full = Path.GetFullPath(folder);
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmed.Length == 0 || trimmed.EndsWith(':') ? null : trimmed;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
