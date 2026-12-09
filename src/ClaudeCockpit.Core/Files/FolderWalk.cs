// FolderWalk.cs – Dateiliste der Ordnersuche aus dem Dateisystem: eigener Durchlauf ohne git, die git-Liste ohne
//                 Einträge unter Links und Platzhaltern, Grenze der Liste, Attribute aus der Auflistung und das Öffnen
//                 einer Datei für die Inhaltssuche
// Stand: 2026-10-25
using System.Security;
using ClaudeCockpit.Core.Bridge;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Core.Files;

/// <summary>Dateiliste der Ordnersuche: geprüfte absolute Pfade; <c>Truncated</c> = es gab mehr als die Grenze.</summary>
public sealed record FolderFiles(IReadOnlyList<string> Files, bool Truncated);

public static class FolderWalk
{
    /// <summary>Höchstens so viele Dateien je Suche, aus git wie aus dem eigenen Durchlauf (Aufgabentabelle 6C).</summary>
    public const int MaxFiles = 200_000;

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_OPEN (0x40000): virtuell, Öffnen holt Inhalt aus dem Netz; fehlt in
    /// <see cref="FileAttributes"/>.</summary>
    public const FileAttributes RecallOnOpen = (FileAttributes)0x40000;

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS (0x400000): nicht ganz lokal, Lesen holt Inhalt aus dem Netz.</summary>
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    internal const FileAttributes Placeholder = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;
    private const FileShare ShareAll = FileShare.ReadWrite | FileShare.Delete;   // Dateien des Nutzers nur lesen
    private const int BufferSize = 4096;

    // Der Arbeitsordner selbst ohne IgnoreInaccessible: nicht auflistbar → null statt einer leeren Liste.
    private static readonly EnumerationOptions RootOptions = new()
    {
        AttributesToSkip = FileAttributes.System,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    private static readonly EnumerationOptions SubOptions = new()
    {
        AttributesToSkip = FileAttributes.System,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    /// <summary>
    /// Liste aus git (geprüfte Pfade, <c>FolderFileList.ParseLsFiles</c>) für die Suche: ohne Einträge unter einem Link
    /// oder Platzhalter (Kopf, „git-Liste“; <see cref="FileAttributeCache.InPlainFolders"/>), dann höchstens
    /// <paramref name="maxFiles"/> (mehr → Truncated). Listet Ordner auf (Hintergrund); Abbruch über
    /// <paramref name="ct"/> (OperationCanceledException).
    /// </summary>
    public static FolderFiles FromGit(IReadOnlyList<string> files, string checkedRoot, FileAttributeCache attributes,
                                      CancellationToken ct, int maxFiles = MaxFiles)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(checkedRoot);
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxFiles);
        var kept = new List<string>();
        foreach (var file in files)
        {
            if (!attributes.InPlainFolders(file, checkedRoot, ct)) continue;
            if (kept.Count >= maxFiles) return new FolderFiles(kept, true);
            kept.Add(file);
        }
        return new FolderFiles(kept, false);
    }

    /// <summary>
    /// Eigener Durchlauf ohne git (Kopf); merkt die Attribute jeder Datei in <paramref name="attributes"/>. null = der
    /// Arbeitsordner ist nicht auflistbar oder besteht die Pfadregel nicht.
    /// </summary>
    public static FolderFiles? List(string checkedRoot, FileAttributeCache attributes, CancellationToken ct, int maxFiles = MaxFiles)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxFiles);
        if (UrlPolicy.CheckLocalPath(checkedRoot) is not { } root) return null;

        var files = new List<string>();
        var directories = new Stack<string>();
        directories.Push(root);
        var isRoot = true;
        while (directories.Count > 0)
        {
            var directory = directories.Pop();
            var subdirectories = new List<string>();
            try
            {
                foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", isRoot ? RootOptions : SubOptions))
                {
                    ct.ThrowIfCancellationRequested();
                    var flags = entry.Attributes;
                    if (Unchanged(entry.FullName, root) is not { } path) continue;
                    if ((flags & FileAttributes.Directory) != 0)
                    {
                        if (!FolderFileList.SkippedFolders.Contains(entry.Name) && (flags & Placeholder) == 0 && !IsLink(entry, flags))
                            subdirectories.Add(path);
                        continue;
                    }
                    if (files.Count >= maxFiles) return new FolderFiles(files, true);
                    files.Add(path);
                    attributes.Remember(path, flags);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                if (isRoot) return null;   // Arbeitsordner nicht lesbar; ein Unterordner wird nur übergangen
            }
            isRoot = false;
            for (var i = subdirectories.Count - 1; i >= 0; i--)
                directories.Push(subdirectories[i]);   // in der Reihenfolge der Auflistung weiter
        }
        return new FolderFiles(files, false);
    }

    /// <summary>Nie öffnen: Ordner (etwa ein Gitlink aus der git-Liste) und Platzhalter (Offline, RecallOnOpen,
    /// RecallOnDataAccess).</summary>
    public static bool NeverOpen(FileAttributes attributes) => (attributes & (FileAttributes.Directory | Placeholder)) != 0;

    /// <summary>
    /// Datei für die Inhaltssuche öffnen (Reihenfolge im Kopf); null = übergehen. <paramref name="finalPathOf"/> liefert
    /// den Endpfad eines Handles (App: FinalPath.Of), <paramref name="finalRoot"/> den des Arbeitsordners (null → nur
    /// Workfiles). Der Strom gehört dem Aufrufer.
    /// </summary>
    public static Stream? OpenContent(string checkedFile, FileAttributes? attributes, Func<SafeFileHandle, string?> finalPathOf,
                                      string? finalRoot, Func<string, bool> isWorkfile)
    {
        ArgumentNullException.ThrowIfNull(checkedFile);
        ArgumentNullException.ThrowIfNull(finalPathOf);
        ArgumentNullException.ThrowIfNull(isWorkfile);
        if (attributes is not { } flags || NeverOpen(flags)) return null;

        SafeFileHandle? handle = null;
        try
        {
            if ((flags & FileAttributes.ReparsePoint) != 0 && new FileInfo(checkedFile).LinkTarget is not null) return null;
            handle = File.OpenHandle(checkedFile, FileMode.Open, FileAccess.Read, ShareAll, FileOptions.SequentialScan);
            if (SessionPaths.CheckFinalPath(checkedFile, finalPathOf(handle), finalRoot, isWorkfile).Path is null) return null;
            var stream = new FileStream(handle, FileAccess.Read, BufferSize);
            handle = null;   // gehört jetzt dem Strom
            return stream;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                         or SecurityException)
        {
            return null;
        }
        finally
        {
            handle?.Dispose();
        }
    }

    /// <summary>Geprüfter Pfad eines aufgelisteten Eintrags, nur wenn die Pfadregel ihn unverändert lässt und er unter
    /// dem Arbeitsordner liegt.</summary>
    private static string? Unchanged(string fullName, string root) =>
        SessionPaths.CheckFilePath(fullName) is { } path && string.Equals(path, fullName, StringComparison.Ordinal)
        && SessionPaths.IsUnder(path, root) ? path : null;

    /// <summary>Ordner, der ein Link ist (Junction, symbolischer Link); im Zweifel (Fehler beim Lesen) ja.</summary>
    private static bool IsLink(FileSystemInfo entry, FileAttributes flags)
    {
        if ((flags & FileAttributes.ReparsePoint) == 0) return false;
        try
        {
            return entry.LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return true;
        }
    }
}

/// <summary>Attribute von Dateien aus Auflistungen (Kopf, „Attribute“); nicht thread-sicher.</summary>
public sealed class FileAttributeCache
{
    private static readonly EnumerationOptions ListOptions = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    private readonly Dictionary<string, FileAttributes> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _listed = new(StringComparer.OrdinalIgnoreCase);
    // Aus Auflistungen: Ist der Eintrag ein einfacher Ordner (Directory, kein Reparse-Punkt, kein Platzhalter)? Bei
    // Namen, die erst OrdinalIgnoreCase gleich macht, nur wenn alle es sind (Kopf, „Attribute“).
    private readonly Dictionary<string, bool> _plainEntries = new(StringComparer.OrdinalIgnoreCase);
    // Geprüfte Ordner: true = er und alle Ordner über ihm bis zum Arbeitsordner sind einfach (nur diese listet Of auf).
    private readonly Dictionary<string, bool> _plainFolders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Attribute einer Datei aus einer Auflistung merken (eigener Durchlauf).</summary>
    public void Remember(string checkedPath, FileAttributes attributes)
    {
        ArgumentNullException.ThrowIfNull(checkedPath);
        _known[checkedPath] = attributes;
    }

    /// <summary>
    /// Liegt die geprüfte Datei unter <paramref name="checkedRoot"/> und ist jeder Ordner zwischen beiden (der
    /// Arbeitsordner selbst nicht) ein einfacher Ordner – kein Reparse-Punkt (Junction, symbolischer Link, jeder andere),
    /// kein Platzhalter (Offline, RecallOnOpen, RecallOnDataAccess), vorhanden (Kopf, „git-Liste“)? Von oben nach unten
    /// über die Auflistung des jeweiligen Elternordners; aufgelistet werden nur der Arbeitsordner und Ordner, die schon
    /// als einfach gelten, je einmal; das Ergebnis je Ordner bleibt gemerkt. Abbruch über <paramref name="ct"/>.
    /// </summary>
    public bool InPlainFolders(string checkedFile, string checkedRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(checkedFile);
        ArgumentNullException.ThrowIfNull(checkedRoot);
        ct.ThrowIfCancellationRequested();
        if (!SessionPaths.IsUnder(checkedFile, checkedRoot)) return false;

        // Aufwärts sammeln bis zum ersten schon geprüften Ordner oder bis zum Arbeitsordner (Schleife statt Rekursion).
        var pending = new Stack<string>();
        var plain = true;
        var directory = Path.GetDirectoryName(checkedFile);
        while (directory is not null && SessionPaths.IsUnder(directory, checkedRoot))
        {
            if (_plainFolders.TryGetValue(directory, out var known))
            {
                plain = known;
                break;
            }
            pending.Push(directory);
            directory = Path.GetDirectoryName(directory);
        }
        if (directory is null) return false;
        _plainFolders.TryAdd(directory, true);   // der Arbeitsordner in der Schreibweise der Pfade (bzw. schon geprüft)

        // Abwärts prüfen: Der Elternordner ist jeweils der Arbeitsordner oder schon als einfach geprüft.
        while (pending.TryPop(out var folder))
        {
            if (plain)
            {
                ListOnce(Path.GetDirectoryName(folder)!, ct);
                plain = _plainEntries.TryGetValue(folder, out var entry) && entry;
            }
            _plainFolders[folder] = plain;
        }
        return plain;
    }

    /// <summary>Attribute einer geprüften Datei; unbekannt → ihren Ordner einmal auflisten, nur wenn
    /// <see cref="InPlainFolders"/> ihn als einfach befunden hat. null = nicht gefunden oder Ordner nicht geprüft.</summary>
    public FileAttributes? Of(string checkedFile, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(checkedFile);
        ct.ThrowIfCancellationRequested();
        if (_known.TryGetValue(checkedFile, out var known)) return known;
        if (Path.GetDirectoryName(checkedFile) is not { Length: > 0 } directory
            || !_plainFolders.TryGetValue(directory, out var plain) || !plain)
            return null;   // nie einen ungeprüften Ordner, einen Link oder dessen Ziel auflisten
        ListOnce(directory, ct);
        return _known.TryGetValue(checkedFile, out var listed) ? listed : null;
    }

    /// <summary>Einen Ordner einmal auflisten und alle Einträge merken; fehlt er oder ist er nicht lesbar, gelten seine
    /// Einträge als fehlend.</summary>
    private void ListOnce(string directory, CancellationToken ct)
    {
        if (!_listed.Add(directory)) return;
        try
        {
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", ListOptions))
            {
                ct.ThrowIfCancellationRequested();
                var flags = entry.Attributes;
                _known.TryAdd(entry.FullName, flags);   // für Dateien gilt bei so gleichen Namen der erste
                var plain = (flags & FileAttributes.Directory) != 0
                            && (flags & (FileAttributes.ReparsePoint | FolderWalk.Placeholder)) == 0;
                _plainEntries[entry.FullName] = plain && (!_plainEntries.TryGetValue(entry.FullName, out var other) || other);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Ordner fehlt oder ist nicht lesbar: seine Einträge gelten als fehlend
        }
    }
}
