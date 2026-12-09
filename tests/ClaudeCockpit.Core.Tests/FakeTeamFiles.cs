// FakeTeamFiles.cs
// Zweck: Tracker-Tests legen Team-Config, Aufgabendateien und .session-list im Speicher an, machen Dateien
//        unlesbar (Text null = vorhanden, aber gesperrt oder halb geschrieben), löschen sie, lassen das Auflisten eines
//        Ordners scheitern und zählen die Zugriffe (Takt ≤ 1 s) samt der gelesenen Pfade. Wie TeamFiles: ohne Unterordner, höchstens MaxListed Namen; dazu
//        ordinal sortiert, Pfade ohne Groß-/Kleinschreibung, ein abschließendes „\“ eines Ordners zählt nicht.
//        ListEntries liefert die Länge in UTF-8-Bytes und als Schreibzeit einen Zähler je Put (Sekunden ab 1970, UTC).
// Stand: 2026-10-27
using System.Text;
using ClaudeCockpit.Core.Teams;

namespace ClaudeCockpit.Core.Tests;

internal sealed class FakeTeamFiles : ITeamFiles
{
    private readonly Dictionary<string, (string? Text, long Stamp)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _readPaths = [];
    private long _stamp;

    /// <summary>Ordner, deren Auflisten scheitert (<see cref="ListFiles"/> und <see cref="ListEntries"/> null wie ein
    /// Fehler bei <see cref="TeamFiles"/>; ein fehlender Ordner liefert dagegen leer); Lesen geht weiter. Vergleich ohne
    /// Groß-/Kleinschreibung und ohne abschließendes „\“.</summary>
    public HashSet<string> FailList { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Zahl der <see cref="ReadSmall"/>-Aufrufe.</summary>
    public int Reads { get; private set; }

    /// <summary>Zahl der Aufrufe von <see cref="ListFiles"/> und <see cref="ListEntries"/> zusammen.</summary>
    public int Lists { get; private set; }

    /// <summary>Pfade der <see cref="ReadSmall"/>-Aufrufe in Aufrufreihenfolge, wie übergeben.</summary>
    public IReadOnlyList<string> ReadPaths => _readPaths;

    /// <summary>Legt die Datei an oder ersetzt sie; <paramref name="text"/> null = vorhanden, aber nicht lesbar.</summary>
    public void Put(string path, string? text) => _files[path] = (text, ++_stamp);

    /// <summary>Ersetzt den Text einer vorhandenen Datei, ohne ihre Schreibzeit zu ändern; fehlt die Datei, wie <see cref="Put"/>.</summary>
    public void Replace(string path, string? text) =>
        _files[path] = (text, _files.TryGetValue(path, out var old) ? old.Stamp : ++_stamp);

    public void Remove(string path) => _files.Remove(path);

    /// <summary>Entfernt alle Dateien unter <paramref name="directory"/>, auch in Unterordnern (Team-Ordner bei
    /// <c>SessionEnd</c>).</summary>
    public void RemoveDirectory(string directory)
    {
        var prefix = TrimDirectory(directory) + "\\";
        foreach (var path in _files.Keys.Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            _files.Remove(path);
    }

    public string? ReadSmall(string checkedPath)
    {
        ArgumentNullException.ThrowIfNull(checkedPath);
        Reads++;
        _readPaths.Add(checkedPath);
        return _files.TryGetValue(checkedPath, out var file) ? file.Text : null;
    }

    public IReadOnlyList<string>? ListFiles(string checkedDirectory) =>
        Entries(checkedDirectory) is { } entries ? [.. entries.Select(e => e.Name)] : null;

    public IReadOnlyList<TeamFileInfo>? ListEntries(string checkedDirectory) => Entries(checkedDirectory);

    /// <summary>Dateien direkt im Ordner; leer, wenn er fehlt oder leer ist; null, wenn er in <see cref="FailList"/>
    /// steht.</summary>
    private List<TeamFileInfo>? Entries(string checkedDirectory)
    {
        ArgumentNullException.ThrowIfNull(checkedDirectory);
        Lists++;
        var dir = TrimDirectory(checkedDirectory);
        if (FailList.Any(f => string.Equals(TrimDirectory(f), dir, StringComparison.OrdinalIgnoreCase))) return null;
        return
        [
            .. _files.Where(f => string.Equals(Path.GetDirectoryName(f.Key), dir, StringComparison.OrdinalIgnoreCase))
                     .Select(f => new TeamFileInfo(Path.GetFileName(f.Key),
                                                   f.Value.Text is null ? 0 : Encoding.UTF8.GetByteCount(f.Value.Text),
                                                   DateTime.UnixEpoch.AddSeconds(f.Value.Stamp)))
                     .OrderBy(e => e.Name, StringComparer.Ordinal)
                     .Take(TeamFiles.MaxListed),
        ];
    }

    private static string TrimDirectory(string directory) => directory.TrimEnd('\\');
}
