// ArchivePathRules.cs – Prüfung eines gewählten Ablageordners bzw. einer gewählten Zip-Datei im Archivfenster
// Zweck: Die Ordnerwahl (Microsoft.Win32.OpenFolderDialog) und die Zip-Wahl („Andere Datei …“, OpenFileDialog) prüfen den
//        gewählten Pfad nicht nur als Zeichenkette: Netzlaufwerke (DriveType.Network, UNC) fallen weg – SQLite im WAL über
//        SMB ist unsicher –, und der Endpfad (Junctions und symbolische Verknüpfungen aufgelöst, 8.3-Kurznamen lang; im
//        Fenster über GetFinalPathNameByHandle) darf nicht in Claudes Ordner liegen, ebenso wenig der Pfad selbst. Claudes
//        Ordner vergleicht der Aufrufer in beiden Formen (wie angegeben und als Endpfad). Rein (ohne Dateisystem); die
//        Fakten (Endpfad, Netzlaufwerk) liefert das Fenster.
// Stand: 2026-12-07
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Archive;

public static class ArchivePathRules
{
    public static string NotLocalText => ArchiveTexts.Current.NotLocalText;
    public static string NetworkFolderText => ArchiveTexts.Current.NetworkFolderText;
    public static string NetworkZipText => ArchiveTexts.Current.NetworkZipText;
    public static string ZipNotLocalText => ArchiveTexts.Current.ZipNotLocalText;

    /// <summary>Gewählter Ablageordner: null = in Ordnung, sonst der Hinweis.</summary>
    /// <param name="finalPath">Endpfad (Rückgabe von GetFinalPathNameByHandle samt <c>\\?\</c>), null = nicht ermittelt.</param>
    /// <param name="networkDrive">Laufwerk des Pfads ist ein Netzlaufwerk (DriveType.Network).</param>
    /// <param name="claudeRoots">Claudes Ordner, wie angegeben und als Endpfad.</param>
    public static string? CheckFolder(string chosen, string? finalPath, bool networkDrive, IReadOnlyList<string> claudeRoots) =>
        Check(chosen, finalPath, networkDrive, claudeRoots, NotLocalText, NetworkFolderText, ArchiveMover.UnderClaudeError);

    /// <summary>Gewählte Zip-Datei: Regeln wie <see cref="CheckFolder"/>, Hinweise für gepackte Archive.</summary>
    public static string? CheckZip(string chosen, string? finalPath, bool networkDrive, IReadOnlyList<string> claudeRoots) =>
        Check(chosen, finalPath, networkDrive, claudeRoots, ZipNotLocalText, NetworkZipText, PackedArchive.UnderClaudeError);

    /// <summary>Endpfad von GetFinalPathNameByHandle in die übliche Form: <c>\\?\C:\x</c> → <c>C:\x</c>;
    /// <c>\\?\UNC\server\share</c> → null mit <paramref name="unc"/> = true (Netz).</summary>
    public static string? Normalize(string? finalPath, out bool unc)
    {
        unc = false;
        if (string.IsNullOrEmpty(finalPath)) return null;
        if (finalPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) || finalPath.StartsWith(@"\\", StringComparison.Ordinal)
            && !finalPath.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            unc = true;
            return null;
        }
        var plain = finalPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? finalPath[4..] : finalPath;
        return UrlPolicy.CheckLocalPath(plain);
    }

    /// <summary>Endpfad (Rohform wie GetFinalPathNameByHandle) auch für einen noch nicht vorhandenen Ordner: der
    /// Endpfad des nächsten vorhandenen Vorfahren (Junction, 8.3 aufgelöst) mit den übrigen Gliedern daran; null, wenn der
    /// Pfad ungültig ist oder kein Endpfad zu ermitteln war.</summary>
    /// <param name="directoryExists">Gibt es den Ordner? (Fenster: Directory.Exists.)</param>
    /// <param name="finalOfDirectory">Endpfad eines vorhandenen Ordners (Fenster: FinalPath.OfDirectory).</param>
    public static string? FinalPathOf(string path, Func<string, bool> directoryExists, Func<string, string?> finalOfDirectory)
    {
        ArgumentNullException.ThrowIfNull(directoryExists);
        ArgumentNullException.ThrowIfNull(finalOfDirectory);
        if (UrlPolicy.CheckLocalPath(path) is not { } full) return null;
        var rest = new Stack<string>();
        string? current = Path.TrimEndingDirectorySeparator(full);
        while (current is not null)
        {
            if (directoryExists(current))
            {
                if (finalOfDirectory(current) is not { } final) return null;
                return rest.Count == 0 ? final : final.TrimEnd('\\') + "\\" + string.Join('\\', rest);
            }
            var name = Path.GetFileName(current);
            current = Path.GetDirectoryName(current);
            if (name.Length > 0) rest.Push(name);
        }
        return null;
    }

    /// <summary>Gewählter Ablageordner mit Dateisystem (Fenster): Netzlaufwerk zuerst und ohne Zugriff auf den Pfad, dann der Endpfad über <see cref="FinalPathOf"/>, dann <see cref="CheckFolder"/>.</summary>
    public static string? CheckFolderOnDisk(string chosen, Func<string, bool> isNetworkDrive, Func<string, bool> directoryExists,
        Func<string, string?> finalOfDirectory, IReadOnlyList<string> claudeRoots)
    {
        ArgumentNullException.ThrowIfNull(isNetworkDrive);
        if (UrlPolicy.CheckLocalPath(chosen) is not { } path) return NotLocalText;
        if (isNetworkDrive(path)) return NetworkFolderText;
        return CheckFolder(path, FinalPathOf(path, directoryExists, finalOfDirectory), false, claudeRoots);
    }

    /// <summary>Gewählte Zip-Datei mit Dateisystem (Fenster): Netzlaufwerk zuerst, dann Endpfad der Datei.</summary>
    /// <param name="finalOfFile">Endpfad der Datei (Fenster: File.OpenHandle + FinalPath.Of; nicht zu öffnen → null).</param>
    public static string? CheckZipOnDisk(string chosen, Func<string, bool> isNetworkDrive, Func<string, string?> finalOfFile,
        IReadOnlyList<string> claudeRoots)
    {
        ArgumentNullException.ThrowIfNull(isNetworkDrive);
        ArgumentNullException.ThrowIfNull(finalOfFile);
        if (UrlPolicy.CheckLocalPath(chosen) is not { } path) return ZipNotLocalText;
        if (isNetworkDrive(path)) return NetworkZipText;
        return CheckZip(path, finalOfFile(path), false, claudeRoots);
    }

    private static string? Check(string chosen, string? finalPath, bool networkDrive, IReadOnlyList<string> claudeRoots,
        string notLocal, string network, string underClaude)
    {
        ArgumentNullException.ThrowIfNull(claudeRoots);
        if (UrlPolicy.CheckLocalPath(chosen) is not { } path) return notLocal;
        var final = Normalize(finalPath, out var unc);
        if (networkDrive || unc) return network;
        foreach (var root in claudeRoots)
        {
            if (UrlPolicy.CheckLocalPath(root) is not { } r) continue;
            if (ClaudeHome.Contains(r, path) || (final is not null && ClaudeHome.Contains(r, final))) return underClaude;
        }
        return null;
    }
}
