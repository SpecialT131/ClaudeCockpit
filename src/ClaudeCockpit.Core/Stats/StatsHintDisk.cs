// StatsHintDisk.cs – Gegenprobe an der Platte für die Hinweise der Statistik
// Zweck: Liest Claudes Anweisungsdateien und Skill-Dateien nur lesend und misst sie als UNTERE GRENZE: ohne BOM, Zeilenenden
//        vereinheitlicht (ein einzelnes CR ist keine Zeile), ohne Frontmatter (nur wenn die allererste Zeile --- ist und eine
//        spätere Zeile --- sie schließt, Leerraum dahinter erlaubt), ohne HTML-Kommentare samt dem Leerraum dahinter (auch
//        mehrzeilig, offener bis Ende; auch in Codeblöcken), dann Trim; Zeilen und UTF-16-Zeichen. Im Zweifel weniger, nie mehr
//        als ohne Abzug. Gespeichert wird nur das Maß, nie der Inhalt.
//        Jeder Pfad geht zuerst durch UrlPolicy.CheckLocalPath (Netz-, Geräte- und relative Pfade: null); Netzlaufwerke mit
//        Buchstaben ebenso (ein hängendes Netz hielte den Thread auf). Geöffnet wird erst nach
//        Länge und Attributen (höchstens 4 MiB, keine Reparse-Punkte), mit FileShare.ReadWrite | Delete; nie eine Ausnahme nach
//        außen. Cache je Pfad nach Länge und Änderungszeit. pause() läuft genau einmal nach jeder gelesenen Datei; liefert sie
//        false, steht Stopped, und weitere Anfragen lesen nichts mehr (ein Teilergebnis benutzt der Aufrufer nie).
//        Files zählt die geprüften Dateien der Runde (Protokollzeile), Folders nennt die Ordner unter Claudes projects.
//        Eine Datei mit UTF-16- oder UTF-32-BOM (FF FE, FE FF, 00 00 FE FF) gilt als nicht messbar.
//        Eine Instanz je Dienst, nur vom Thread „Statistik“ benutzt.
// Stand: 2026-12-02
using System.Text;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Stats;

public sealed record HintMeasure(int Lines, int Chars);

public sealed record HintSkill(string Name, string Path, int Lines);

public sealed class StatsHintDisk(Func<bool> pause, Func<string, bool>? isNetworkRoot = null)
{
    public const int MaxBytes = 4 * 1024 * 1024;
    public const int MaxSkills = 500;

    private sealed record Entry(long Length, long Ticks, HintMeasure Measure);

    private readonly Dictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);

    public bool Stopped { get; private set; }

    /// <summary>Verschiedene vorhandene Dateien, nach denen seit <see cref="Begin"/> gefragt wurde (auch aus dem Cache).</summary>
    public int Files => _files.Count;

    /// <summary>Erlaubter lokaler Pfad, sonst null (UrlPolicy; nie ein Netzlaufwerk). Fragt die Platte nicht.</summary>
    private string? Allowed(string? path)
    {
        if (UrlPolicy.CheckLocalPath(path) is not { } p || Path.GetPathRoot(p) is not { Length: > 0 } root) return null;
        return (isNetworkRoot ?? IsNetworkRoot)(root) ? null : p;
    }

    private static bool IsNetworkRoot(string root)
    {
        try { return new DriveInfo(root).DriveType == DriveType.Network; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
    }

    /// <summary>Vor jeder Gegenprobe: Stopped zurück; was die vorige Runde nicht gefragt hat, fällt aus dem Cache.</summary>
    public void Begin()
    {
        Stopped = false;
        _files.Clear();
        foreach (var k in _cache.Keys.Where(k => !_asked.Contains(k)).ToList()) _cache.Remove(k);
        _asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public bool FolderExists(string? path)
    {
        if (Stopped || Allowed(path) is not { } p) return false;
        try { return Directory.Exists(p); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Namen der Ordner in <paramref name="path"/> (ohne Groß/Klein vergleichbar; fehlt er: leer); null = nicht erlaubt, nicht
    /// lesbar oder angehalten. Liest keine Datei und pausiert nicht.</summary>
    public IReadOnlySet<string>? Folders(string? path)
    {
        if (Stopped || Allowed(path) is not { } p) return null;
        try
        {
            return new DirectoryInfo(p).EnumerateDirectories().Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (DirectoryNotFoundException) { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Letzte Änderung (UTC) einer Datei; null = fehlt, nicht erlaubt, Reparse-Punkt oder nicht lesbar.</summary>
    public DateTime? ChangedUtc(string path)
    {
        if (Stopped || Allowed(path) is not { } p) return null;
        try
        {
            var fi = new FileInfo(p);
            if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            _files.Add(p);
            return fi.LastWriteTimeUtc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Untere Grenze der Zeilen und Zeichen; null = &gt; 4 MiB, fehlt, nicht erlaubt oder nicht lesbar.</summary>
    public HintMeasure? Measure(string path)
    {
        if (Allowed(path) is not { } p) return null;
        _asked.Add(p);
        if (Stopped) return null;
        var opened = false;
        try
        {
            var fi = new FileInfo(p);
            if (!fi.Exists || fi.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            _files.Add(p);
            if (fi.Length > MaxBytes) return null;
            var length = fi.Length;
            var ticks = fi.LastWriteTimeUtc.Ticks;
            if (_cache.TryGetValue(p, out var hit) && hit.Length == length && hit.Ticks == ticks) return hit.Measure;

            byte[] bytes;
            int n;
            using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
            {
                opened = true;
                bytes = new byte[(int)length + 1];   // ein Byte mehr: ist die Datei seither gewachsen, gilt sie als nicht lesbar
                n = 0;
                int r;
                while (n < bytes.Length && (r = fs.Read(bytes, n, bytes.Length - n)) > 0) n += r;
            }
            if (n > length) return null;
            // UTF-16- oder UTF-32-BOM (FF FE, FE FF, 00 00 FE FF): als UTF-8 gelesen wäre das Maß falsch, also nicht messbar.
            if (n >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) return null;
            if (n >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0xFE && bytes[3] == 0xFF) return null;
            var measure = Count(new UTF8Encoding(false, false).GetString(bytes, 0, n));
            _cache[p] = new Entry(length, ticks, measure);
            return measure;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        finally
        {
            if (opened && !pause()) Stopped = true;
        }
    }

    /// <summary>‹ordner›\‹skill›\SKILL.md nach Namen, höchstens 500; Zeilen ohne Frontmatter (wie <see cref="Measure"/>).</summary>
    public IReadOnlyList<HintSkill> Skills(string skillsFolder)
    {
        var result = new List<HintSkill>();
        if (Stopped || Allowed(skillsFolder) is not { } root) return result;
        try
        {
            var names = new List<string>();
            foreach (var d in new DirectoryInfo(root).EnumerateDirectories())
                if (!d.Attributes.HasFlag(FileAttributes.ReparsePoint)) names.Add(d.Name);
            names.Sort(static (a, b) =>
            {
                var c = StringComparer.OrdinalIgnoreCase.Compare(a, b);
                return c != 0 ? c : string.CompareOrdinal(a, b);
            });
            foreach (var name in names)
            {
                if (Stopped || result.Count >= MaxSkills) break;
                var file = System.IO.Path.Combine(root, name, "SKILL.md");
                if (Measure(file) is { } m) result.Add(new HintSkill(name, file, m.Lines));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return result;
    }

    private static HintMeasure Count(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        text = text.Replace("\r\n", "\n");
        text = StripFrontmatter(text);
        text = StripComments(text).Trim();
        if (text.Length == 0) return new HintMeasure(0, 0);
        var lines = 1;
        foreach (var c in text) if (c == '\n') lines++;
        return new HintMeasure(lines, text.Length);
    }

    private static string StripFrontmatter(string text)
    {
        var first = text.IndexOf('\n');
        if (first < 0 || !IsFence(text.AsSpan(0, first))) return text;
        var pos = first + 1;
        while (pos <= text.Length)
        {
            var end = text.IndexOf('\n', pos);
            if (IsFence(text.AsSpan(pos, (end < 0 ? text.Length : end) - pos))) return end < 0 ? "" : text[(end + 1)..];
            if (end < 0) break;
            pos = end + 1;
        }
        return text;   // offen: nichts abziehen
    }

    private static bool IsFence(ReadOnlySpan<char> line) => line.TrimEnd().SequenceEqual("---");

    private static string StripComments(string text)
    {
        var start = text.IndexOf("<!--", StringComparison.Ordinal);
        if (start < 0) return text;
        var sb = new StringBuilder(text.Length);
        var pos = 0;
        while (start >= 0)
        {
            sb.Append(text, pos, start - pos);
            var close = text.IndexOf("-->", start + 4, StringComparison.Ordinal);
            if (close < 0) return sb.ToString();
            pos = close + 3;
            while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
            start = text.IndexOf("<!--", pos, StringComparison.Ordinal);
        }
        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }
}
