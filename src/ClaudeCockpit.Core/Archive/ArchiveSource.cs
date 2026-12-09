// ArchiveSource.cs – Quelle der Rohkopien für Katalog, Strang und Index (Agenten-Archiv, Tasks 5 und 7)
// Zweck: Eine Schnittstelle für „Dateien relativ zu einer Wurzel“, damit Katalog und Index gleich über den Ordner
//        <ort>\sessions (DirectorySource) und über eine gepackte Zip-Datei lesen.
//        Pfade relativ mit „\“ wie files.rel der Übernahme (= Claudes relative Pfade unter projects\).
//        DirectorySource liest nur: Dateien mit FileAccess.Read und FileShare.ReadWrite | FileShare.Delete (die
//        Übernahme kann gleichzeitig anhängen oder umbenennen, Digest 11), legt nichts an und schreibt nichts. Halbe
//        Kopien (ArchiveSync.PartSuffix) zählt sie nie; Verknüpfungen (Reparse-Points) folgt sie nicht; ein relativer
//        Pfad, der aus der Wurzel hinausführt, gilt als ungültig.
//        ZipSource liest das Zip nur. Jeder Eintrag wird höchstens einmal entpackt, solange er in den Zwischenspeicher
//        passt: bis 64 MiB zusammen im Speicher, größere als temporäre Dateien bis 2 GiB zusammen. Beschädigte oder nicht lesbare
//        Einträge melden eine IOException: Leser lassen dann nur diese Datei aus.
// Stand: 2026-12-07
using System.IO.Compression;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Dateien einer Ablage relativ zu ihrer Wurzel (Pfade mit „\“).</summary>
public interface IArchiveSource
{
    /// <summary>Name für Protokoll und Anzeige (Ordner bzw. Zip-Datei).</summary>
    string Name { get; }

    /// <summary>Alle Dateien, deren relativer Pfad mit <paramref name="prefix"/> beginnt (Groß-/Kleinschreibung egal,
    /// „/“ gilt wie „\“), geordnet; leer = alle.</summary>
    IEnumerable<string> Files(string prefix);

    /// <summary>true, wenn die Datei existiert; ein ungültiger Pfad ergibt false.</summary>
    bool Exists(string rel);

    /// <summary>Länge der Datei, ohne sie zu öffnen oder zu entpacken; fehlend, ungültig oder nicht lesbar → -1.</summary>
    long Length(string rel);

    /// <summary>Öffnet die Datei lesend und suchbar. Ungültiger Pfad → <see cref="ArgumentException"/>; fehlende,
    /// gesperrte oder beschädigte Datei → eine <see cref="IOException"/> (bzw. <see cref="UnauthorizedAccessException"/>).</summary>
    Stream Open(string rel);
}

/// <summary>Rohkopien in einem Ordner (<c>&lt;ort&gt;\sessions</c>).</summary>
public sealed class DirectorySource(string root) : IArchiveSource
{
    private static readonly EnumerationOptions Below = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static readonly EnumerationOptions Here = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public string Name => _root;

    public IEnumerable<string> Files(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var p = prefix.Replace('/', '\\').TrimStart('\\');
        var cut = p.LastIndexOf('\\');
        var dirRel = cut < 0 ? string.Empty : p[..cut];
        var namePrefix = p[(cut + 1)..];
        if (dirRel.Length > 0 && Full(dirRel) is null) return [];
        var dir = dirRel.Length == 0 ? _root : Path.Combine(_root, dirRel);
        var found = new List<string>();
        try
        {
            if (!Directory.Exists(dir)) return [];
            foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Here))
            {
                if (!entry.Name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (entry is DirectoryInfo sub)
                {
                    foreach (var file in sub.EnumerateFiles("*", Below)) Add(found, file.FullName);
                }
                else Add(found, entry.FullName);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ordner verschwand oder ist gesperrt: was bis dahin gefunden wurde
        }
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    public bool Exists(string rel) => Full(rel) is { } path && File.Exists(path);

    public long Length(string rel)
    {
        if (Full(rel) is not { } path) return -1;
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : -1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return -1;
        }
    }

    public Stream Open(string rel)
    {
        var path = Full(rel) ?? throw new ArgumentException("Ungültiger Pfad in der Ablage.", nameof(rel));
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
    }

    private void Add(List<string> found, string fullPath)
    {
        if (fullPath.EndsWith(ArchiveSync.PartSuffix, StringComparison.OrdinalIgnoreCase)) return;
        found.Add(fullPath[(_root.Length + 1)..]);
    }

    /// <summary>Voller Pfad zu <paramref name="rel"/>, nur innerhalb der Wurzel; sonst null.</summary>
    private string? Full(string? rel)
    {
        if (string.IsNullOrEmpty(rel) || rel.Contains('\0') || rel.Contains(':') || Path.IsPathRooted(rel)) return null;
        try
        {
            var path = Path.GetFullPath(Path.Combine(_root, rel.Replace('/', '\\')));
            return path.StartsWith(_root + "\\", StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

/// <summary>Ein Eintrag eines gepackten Archivs ließ sich nicht entpacken (beschädigt, unbekanntes Verfahren, länger
/// als angegeben). Eine <see cref="IOException"/>, damit Katalog, Strang und Index ihn wie jeden Lesefehler auslassen.</summary>
public sealed class ArchiveEntryDamagedException(Exception inner)
    : IOException("Ein Eintrag des gepackten Archivs ist beschädigt oder nicht lesbar.", inner); // de: Protokoll

/// <summary>Rohkopien in einer gepackten Zip-Datei, nur lesend. Einträge mit „/“ gelten als Pfade mit „\“;
/// Ordner-Einträge und ungültige Namen (absolut, „..“, „:“) zählen nicht. <see cref="Open"/> liefert eine suchbare
/// Kopie; jeder Aufruf bekommt eine eigene Sicht darauf. Zwischenspeicher (zuletzt benutzte zuerst behalten): Einträge bis
/// <see cref="MaxMemoryBytes"/> im Speicher, zusammen höchstens <see cref="MaxMemoryBytes"/>; größere
/// als temporäre Dateien (FileOptions.DeleteOnClose) zusammen bis <see cref="MaxTempBytes"/> (2 GiB; ein einzelner
/// größerer Eintrag allein). Vor jeder temporären Datei muss am Ordner Länge + Pause-Reserve frei sein, sonst
/// <see cref="IOException"/>. Verdrängte temporäre Dateien verschwinden, sobald ihre letzte Sicht zu ist; alle bei
/// <see cref="Dispose"/>. Sicher für mehrere Threads (Entpacken unter einer Sperre).</summary>
public sealed class ZipSource : IArchiveSource, IDisposable
{
    private const int CopyBufferBytes = 81920;

    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _sorted = [];
    private readonly Lock _gate = new();
    private readonly LinkedList<Cached> _cache = new();   // vorn = zuletzt benutzt
    private long _memoryBytes;
    private long _tempBytes;
    private bool _disposed;

    public ZipSource(string zipPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        Name = Path.GetFullPath(zipPath);
        // Delete-Freigabe: Verschieben eines Ablageorts (ArchiveMover) darf das Zip am alten Ort löschen.
        var file = new FileStream(Name, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            _zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);
        }
        catch
        {
            file.Dispose();
            throw;
        }
        foreach (var entry in _zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
            if (Valid(entry.FullName) is not { } rel || rel.EndsWith(ArchiveSync.PartSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            if (_entries.TryAdd(rel, entry)) _sorted.Add(rel);
        }
        _sorted.Sort(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Größte Kopie im Speicher und Summe aller Kopien im Speicher; in Tests kleiner.</summary>
    internal long MaxMemoryBytes { get; init; } = 64L << 20;

    /// <summary>Summe der behaltenen temporären Dateien (2 GiB); in Tests kleiner.</summary>
    internal long MaxTempBytes { get; init; } = 2L << 30;

    /// <summary>Ordner der temporären Kopien großer Einträge (Standard: Temp-Ordner des Nutzers).</summary>
    internal string TempFolder { get; init; } = Path.GetTempPath();

    /// <summary>Freier Platz am Laufwerk eines Ordners, null = unbekannt (kein Halt); in Tests ersetzt.</summary>
    internal Func<string, long?> FreeBytes { get; init; } = ArchiveSpace.FreeBytesOf;

    /// <summary>Wie oft ein Eintrag entpackt wurde.</summary>
    internal int Loads { get; private set; }

    public string Name { get; }

    public IEnumerable<string> Files(string prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        var p = prefix.Replace('/', '\\').TrimStart('\\');
        return _sorted.Where(rel => rel.StartsWith(p, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public bool Exists(string rel) => Valid(rel) is { } key && _entries.ContainsKey(key);

    public long Length(string rel) => Valid(rel) is { } key && _entries.TryGetValue(key, out var e) ? e.Length : -1;

    public Stream Open(string rel)
    {
        var key = Valid(rel) ?? throw new ArgumentException("Ungültiger Pfad in der Ablage.", nameof(rel));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_entries.TryGetValue(key, out var entry))
                throw new FileNotFoundException("Die Datei fehlt im gepackten Archiv.", key); // de: Protokoll
            var node = Find(key);
            if (node is null) node = Load(key, entry);
            else
            {
                _cache.Remove(node);
                _cache.AddFirst(node);
            }
            var c = node.Value;
            return c.Bytes is { } bytes
                ? new MemoryStream(bytes, writable: false)
                : new FileStream(c.Path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            while (_cache.First is { } node) Evict(node);
            _zip.Dispose();
        }
    }

    private sealed record Cached(string Key, byte[]? Bytes, string? Path, FileStream? Holder, long Size);

    private LinkedListNode<Cached>? Find(string key)
    {
        for (var n = _cache.First; n is not null; n = n.Next)
            if (string.Equals(n.Value.Key, key, StringComparison.OrdinalIgnoreCase)) return n;
        return null;
    }

    // Entpackt einen Eintrag in den Zwischenspeicher; Fehler des Entpackens → ArchiveEntryDamagedException.
    private LinkedListNode<Cached> Load(string key, ZipArchiveEntry entry)
    {
        var declared = entry.Length;
        var inMemory = declared <= MaxMemoryBytes;
        if (inMemory) MakeRoom(memory: declared, temp: 0);
        else
        {
            MakeRoom(memory: 0, temp: declared);
            if (FreeBytes(TempFolder) is { } free && free - declared < ArchiveSpace.PauseBytes)
                throw new IOException("Zu wenig Platz für eine temporäre Kopie aus dem gepackten Archiv."); // de: Protokoll
        }
        Loads++;
        Cached cached;
        try
        {
            using var input = entry.Open();
            cached = inMemory ? ToMemory(key, input, declared) : ToTempFile(key, input, declared);
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException)
        {
            throw new ArchiveEntryDamagedException(e);
        }
        if (inMemory) _memoryBytes += cached.Size;
        else _tempBytes += cached.Size;
        return _cache.AddFirst(cached);
    }

    // Verdrängt die am längsten nicht benutzten Kopien derselben Art, bis die neue passt.
    private void MakeRoom(long memory, long temp)
    {
        for (var n = _cache.Last; n is not null;)
        {
            var prev = n.Previous;
            var isMemory = n.Value.Bytes is not null;
            if ((isMemory && memory > 0 && _memoryBytes + memory > MaxMemoryBytes)
                || (!isMemory && temp > 0 && _tempBytes + temp > MaxTempBytes))
                Evict(n);
            n = prev;
        }
    }

    private void Evict(LinkedListNode<Cached> node)
    {
        _cache.Remove(node);
        if (node.Value.Bytes is not null) _memoryBytes -= node.Value.Size;
        else _tempBytes -= node.Value.Size;
        node.Value.Holder?.Dispose();   // offene Sichten lesen weiter; die Datei verschwindet mit der letzten
    }

    private static Cached ToMemory(string key, Stream input, long declared)
    {
        var buffer = new byte[declared];
        var read = 0;
        int n;
        while (read < buffer.Length && (n = input.Read(buffer, read, buffer.Length - read)) > 0) read += n;
        if (read != declared || input.ReadByte() != -1) throw TooLong();
        return new Cached(key, buffer, null, null, declared);
    }

    private Cached ToTempFile(string key, Stream input, long declared)
    {
        var path = Path.Combine(TempFolder, "cockpit-zip-" + Guid.NewGuid().ToString("N") + ".tmp");
        var holder = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete,
            CopyBufferBytes, FileOptions.DeleteOnClose);
        try
        {
            var chunk = new byte[CopyBufferBytes];
            long total = 0;
            int n;
            while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                total += n;
                if (total > declared) throw TooLong();
                holder.Write(chunk, 0, n);
            }
            if (total != declared) throw TooLong();
            holder.Flush();
            return new Cached(key, null, path, holder, declared);
        }
        catch
        {
            holder.Dispose();
            throw;
        }
    }

    private static InvalidDataException TooLong() => new("Die Länge des Eintrags stimmt nicht."); // de: Protokoll

    /// <summary>Name eines Eintrags als relativer Pfad mit „\“; absolut, mit „..“, „.“, leeren Teilen, „:“ oder NUL → null.</summary>
    private static string? Valid(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\0') || name.Contains(':')) return null;
        var rel = name.Replace('/', '\\');
        if (Path.IsPathRooted(rel)) return null;
        foreach (var part in rel.Split('\\'))
            if (part.Length == 0 || part is "." or "..") return null;
        return rel;
    }
}
