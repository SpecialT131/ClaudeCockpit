// TerminalLinkCheck.cs – Pfade aus dem Terminal auflösen, auf der Platte prüfen und kurz zwischenspeichern
// Stand: 2026-11-25
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Files;

/// <summary>Ein aufgelöster Link: absoluter Pfad (Pfadregel bestanden) und optionale Zeile und Spalte.</summary>
public sealed record ResolvedTerminalLink(string Path, int? Line, int? Column);

public static class TerminalLinkResolver
{
    /// <summary>Löst <paramref name="text"/> auf: eine <c>file:</c>-Adresse über <see cref="UrlPolicy.Classify"/> (ohne Zeile),
    /// sonst als Pfadtext über <see cref="TerminalPathRef"/>. Web-Links, UNC und alles Unzulässige → null.</summary>
    public static ResolvedTerminalLink? Resolve(string? text, string? workDir)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.TrimStart().StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return UrlPolicy.Classify(text.Trim()) is { Kind: LinkKind.File, Target: { } target } && SessionPaths.CheckFilePath(target) is { } checkedTarget
                ? new ResolvedTerminalLink(checkedTarget, null, null) : null;   // wie open-link: zusätzlich ohne Datenstrom
        if (TerminalPathRef.Parse(text) is not { } reference || TerminalPathRef.Resolve(reference, workDir) is not { } path) return null;
        return new ResolvedTerminalLink(path, reference.Line, reference.Column);
    }
}

public static class TerminalLinkProbe
{
    /// <summary>Ob ein Laufwerk angefasst werden darf: nur bereite Festplatten, Wechsellaufwerke und RAM-Disks (nicht Netz,
    /// nicht CD/DVD, nicht fehlend).</summary>
    public static bool DriveAllowed(DriveType type, bool isReady) =>
        isReady && type is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

    /// <summary>Art des Pfades (<c>markdown</c>, <c>file</c>, <c>folder</c>) oder null. <paramref name="absolutePath"/> hat die
    /// Pfadregel bestanden. Blockierend (Dateisystem): nur im Thread-Pool.</summary>
    public static string? Kind(string absolutePath) =>
        Kind(absolutePath, letter => new DriveInfo(letter.ToString()).DriveType, letter => new DriveInfo(letter.ToString()).IsReady,
             Directory.Exists, File.Exists);

    /// <summary>Wie <see cref="Kind(string)"/> mit austauschbaren Zugriffen (Test der Laufwerksregel). <paramref name="driveType"/>
    /// fragt den Typ des Laufwerks, <paramref name="isReady"/> nur bei einem erlaubten Typ; <paramref name="dirExists"/> und
    /// <paramref name="fileExists"/> erst danach. UNC und alles ohne Laufwerksbuchstaben: null ohne jeden Aufruf.</summary>
    public static string? Kind(string absolutePath, Func<char, DriveType> driveType, Func<char, bool> isReady,
                               Func<string, bool> dirExists, Func<string, bool> fileExists)
    {
        try
        {
            if (!DriveReady(absolutePath, driveType, isReady)) return null;
            if (dirExists(absolutePath)) return TerminalLinkRouting.CheckKind(true, true, null);
            return fileExists(absolutePath)
                ? TerminalLinkRouting.CheckKind(true, false, System.IO.Path.GetExtension(absolutePath))
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool DriveReady(string path, Func<char, DriveType> driveType, Func<char, bool> isReady)
    {
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':') return false;
        // Annahme (nicht gemessen): DriveType eines Netzlaufwerks ist bekannt, ohne es anzusprechen (Typ aus der Gerätezuordnung
        // des Prozesses); IsReady fragen wir deshalb erst, wenn der Typ Platte, Wechsel oder RAM ist (sonst weckte es Netz oder Medium).
        var letter = path[0];
        var type = driveType(letter);
        if (type is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)) return false;
        return DriveAllowed(type, isReady(letter));
    }
}

public sealed class TerminalLinkCache
{
    private readonly Func<long> _nowMs;
    private readonly int _ttlMs;
    private readonly int _maxEntries;
    private readonly ConcurrentDictionary<string, (long At, string? Kind)> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="nowMs">Uhr in Millisekunden (Standard: <see cref="Environment.TickCount64"/>).</param>
    public TerminalLinkCache(Func<long>? nowMs = null, int ttlMs = 3000, int maxEntries = 512)
    {
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _ttlMs = ttlMs;
        _maxEntries = maxEntries;
    }

    public int Count => _entries.Count;

    /// <summary>Ein noch gültiger Eintrag (auch ein Fehlschlag: <paramref name="kind"/> null).</summary>
    public bool TryGet(string path, out string? kind)
    {
        kind = null;
        if (!_entries.TryGetValue(path, out var e)) return false;
        if (_nowMs() - e.At > _ttlMs)
        {
            _entries.TryRemove(path, out _);
            return false;
        }
        kind = e.Kind;
        return true;
    }

    public void Set(string path, string? kind)
    {
        var now = _nowMs();
        if (_entries.Count >= _maxEntries)
        {
            foreach (var old in _entries.Where(p => now - p.Value.At > _ttlMs).Select(p => p.Key).ToList())
                _entries.TryRemove(old, out _);
            if (_entries.Count >= _maxEntries) _entries.Clear();   // nur Wochen-Spitzen; die nächste Prüfung füllt neu
        }
        _entries[path] = (now, kind);
    }
}
