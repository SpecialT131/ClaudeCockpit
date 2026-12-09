// StatsHintSeen.cs – Liste der gesehenen Hinweise der Statistik
// Zweck: Datei hints-seen.json neben stats.db: { "version": 1, "entries": [ … ] } (Json.Web, ohne BOM). Ein Eintrag je Meldung
//        (Schlüssel) mit gesehener Stufe und Datum. Atomar geschrieben nach dem Muster von AutoTaskStore.WriteAtomic (Flush auf die Platte, File.Replace/File.Move
//        mit Wiederholungen). Grenzen: 8 MiB, 5000 Einträge (älteste nach At fallen weg, bei Gleichstand die vorderen).
//   - Load wirft nie und schreibt nichts außer dem Beiseitelegen einer defekten Datei (hints-seen.json.defekt, belegt → überschrieben;
//     misslingt es, gilt trotzdem Unreadable). Fehlt die Datei: Ok, leer. Leer (0 Byte), kein JSON, kein Objekt, version fehlt oder keine
//     Zahl, entries fehlt oder kein Feld, größer als 8 MiB: defekt. Nur gesperrt (Zugriffsfehler): nicht beiseitelegen, Unreadable und
//     Known = false; Refresh liest dann nach, und Mark/Restore speichern nicht, sondern lesen zuerst erneut (gelingt es nicht: false,
//     SaveFailed).
//   - Jede Lesung wartet bei gesperrter Datei bis 20 × 25 ms, bei fehlender bis 4 × 25 ms – liegt daneben eine ‹datei›.*.tmp (ein
//     Schreiber ersetzt sie gerade, oder ein Rest nach einem Absturz), ebenfalls bis 20 × 25 ms. Während File.Replace ist die Datei
//     gemessen je ≈ 1/7 der Zeit weg bzw. gesperrt, höchstens 7 ms am Stück (2026-12-01).
//   - version ungleich 1 (Zahl, vor allem anderen geprüft): Newer, nur lesen – verstandene Einträge gelten weiter –, Mark und Restore
//     liefern false, die Datei bleibt bytegleich.
//   - Mark und Restore lesen die Datei immer zuerst neu (eine Änderung von außen geht nie verloren, eine inzwischen neuere Fassung wird
//     nie überschrieben); ist sie inzwischen defekt (dann beiseite) oder weg, gilt die bekannte Liste weiter.
//   - Einzelne kaputte Einträge (ohne Schlüssel, Schlüssel über 4096 Zeichen, Stufe nicht warn/info, Datum unlesbar) werden übergangen.
//   - Mark: gezeigte Stufe gilt; eine gleiche oder niedrigere Stufe lässt Eintrag und Datum stehen, eine höhere ersetzt ihn
//     (steht dann am Ende). Schlüssel und Texte höchstens 4096 Zeichen, sonst wird der Eintrag nicht angenommen.
//   - Misslingt das Schreiben, bleibt der Stand im Speicher unverändert, State = SaveFailed. Nach gelungenem Speichern: Ok.
//   Keine Nebenläufigkeit im Baustein (nur das Relay des Hosts ruft ihn), keine statischen Zustände, keine Protokollzeile.
// Stand: 2026-12-01
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Eine gesehene Meldung: <paramref name="Level"/> warn | info, <paramref name="At"/> = Tag, an dem sie gesehen wurde.</summary>
public sealed record HintSeenEntry(string Key, string Dir, string? Cwd, string Topic, string Subject, string? Name, string Rule,
    string Level, DateOnly At);

public enum HintSeenState { Ok, Newer, Unreadable, SaveFailed }

public sealed class StatsHintSeen
{
    internal const long MaxFileBytes = 8L * 1024 * 1024;
    internal const int MaxEntries = 5000;
    internal const int MaxText = 4096;
    private const string DateFormat = "yyyy-MM-dd";
    private const int WaitMs = 25;
    private const int LockedWaits = 20;    // ≈ 0,5 s: ein Schreiber mit Flush unter Last, ein Virenscanner
    private const int MissingWaits = 4;

    private readonly string _path;
    private readonly Action<int> _wait;
    private List<HintSeenEntry> _entries = [];
    private bool _known;   // die Liste wurde gelesen (oder es gibt keine Datei); false = bisher nur gesperrt

    private StatsHintSeen(string path, Action<int> wait) => (_path, _wait) = (path, wait);

    public HintSeenState State { get; private set; }

    public IReadOnlyList<HintSeenEntry> Entries => _entries;

    /// <summary>Die Liste ist gelesen (oder es gibt keine Datei); false = die Datei war bisher nur gesperrt.</summary>
    public bool Known => _known;

    /// <summary>Liest die Datei; wirft nie.</summary>
    public static StatsHintSeen Load(string path) => Load(path, Thread.Sleep);

    /// <summary>Wie <see cref="Load(string)"/>; <paramref name="wait"/> wartet die angegebenen ms (Tests).</summary>
    internal static StatsHintSeen Load(string path, Action<int> wait)
    {
        var seen = new StatsHintSeen(path, wait) { State = HintSeenState.Unreadable };   // gilt, solange die Datei gesperrt ist
        seen.Refresh();
        return seen;
    }

    /// <summary>Liest erneut, solange die Datei bisher nur gesperrt war (<see cref="Known"/>); wirft nie.</summary>
    public void Refresh()
    {
        if (_known) return;
        var read = ReadFile(out var list);
        if (read == ReadResult.Locked) return;
        _entries = list;
        _known = true;
        State = read switch
        {
            ReadResult.Newer => HintSeenState.Newer,
            ReadResult.Defective => HintSeenState.Unreadable,
            _ => HintSeenState.Ok,
        };
    }

    /// <summary>Stufe der Meldung nicht höher als die gesehene.</summary>
    public static bool Hides(HintSeenEntry? entry, string level) => entry is not null && Rank(level) <= Rank(entry.Level);

    private static int Rank(string? level) => level switch { "info" => 1, "warn" => 2, _ => 3 };   // Unbekanntes wird nie versteckt

    /// <summary>Trägt die gezeigten Meldungen ein; false = nicht gespeichert (neuere Fassung, gesperrt oder Schreibfehler).</summary>
    public bool Mark(IReadOnlyList<(HintItem Item, string ShownLevel)> items, Func<HintItem, string?> cwdOf, DateOnly today)
    {
        if (!Prepare()) return false;
        var best = new Dictionary<string, (HintItem Item, string Level)>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var (item, level) in items)
        {
            if (level is not ("warn" or "info") || string.IsNullOrEmpty(item.Key)) continue;
            if (TooLong(item.Key) || TooLong(item.Dir) || TooLong(item.Topic) || TooLong(item.Subject) || TooLong(item.Name) || TooLong(item.Rule)) continue;
            if (!best.TryGetValue(item.Key, out var old)) order.Add(item.Key);
            if (old.Item is null || Rank(level) > Rank(old.Level)) best[item.Key] = (item, level);
        }

        var list = new List<HintSeenEntry>(_entries);
        var changed = false;
        foreach (var key in order)
        {
            var (item, level) = best[key];
            var index = list.FindIndex(e => e.Key == key);
            if (index >= 0)
            {
                if (Rank(level) <= Rank(list[index].Level)) continue;   // höhere Stufe und ihr Datum bleiben
                list.RemoveAt(index);
            }
            var cwd = cwdOf(item);
            if (TooLong(cwd)) cwd = null;
            list.Add(new HintSeenEntry(key, item.Dir, cwd, item.Topic, item.Subject, item.Name, item.Rule, level, today));
            changed = true;
        }
        return !changed || Save(list);
    }

    /// <summary>Löscht die Einträge zu den Schlüsseln („Wieder zeigen“); unbekannte Schlüssel schreiben nichts.</summary>
    public bool Restore(IReadOnlyCollection<string> keys)
    {
        if (!Prepare()) return false;
        var set = new HashSet<string>(keys, StringComparer.Ordinal);
        var list = _entries.Where(e => !set.Contains(e.Key)).ToList();
        return list.Count == _entries.Count || Save(list);
    }

    private static bool TooLong(string? text) => text is { Length: > MaxText };

    // vor jedem Speichern neu lesen; false = nicht speichern: neuere Fassung oder die Datei ist gesperrt
    private bool Prepare()
    {
        switch (ReadFile(out var list))
        {
            case ReadResult.Locked:
                State = HintSeenState.SaveFailed;
                return false;
            case ReadResult.Newer:
                _entries = list.Count > 0 || !_known ? list : _entries;
                _known = true;
                State = HintSeenState.Newer;
                return false;
            case ReadResult.Read:
                _entries = list;
                State = HintSeenState.Ok;
                break;
            case ReadResult.Defective:
                State = HintSeenState.Unreadable;   // die bekannte Liste gilt weiter
                break;
            case ReadResult.Missing when State == HintSeenState.Newer || !_known:
                State = HintSeenState.Ok;
                break;
        }
        _known = true;
        return true;
    }

    private bool Save(List<HintSeenEntry> list)
    {
        try
        {
            var trimmed = Trim(list);
            byte[] bytes;
            while ((bytes = Serialize(trimmed)).LongLength > MaxFileBytes && trimmed.Count > 0)
                trimmed = Trim(trimmed, Math.Max(1, trimmed.Count / 10));
            WriteAtomic(_path, bytes);
            _entries = trimmed;
            State = HintSeenState.Ok;
            return true;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            State = HintSeenState.SaveFailed;
            return false;
        }
    }

    // Muster von AutoTaskStore.WriteAtomic (‹datei›.‹Guid›.tmp, Flush auf die Platte, Wiederholungen); eine vorhandene Datei ersetzt
    // File.Replace, das auch gelingt, wenn ein Leser sie mit FileShare.Delete offen hält (File.Move tut das unter Windows nicht).
    private static void WriteAtomic(string path, byte[] bytes)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                    return;
                }
                catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 3)
                {
                    Thread.Sleep(100);
                }
            }
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            try { File.Delete(tmp); } catch (Exception d) when (AutoTaskStore.IsFileError(d)) { }
            throw;
        }
    }

    // wirft die ältesten nach At weg (Gleichstand: die vorderen), die Reihenfolge der übrigen bleibt
    private static List<HintSeenEntry> Trim(List<HintSeenEntry> list, int extraDrop = 0)
    {
        var drop = Math.Max(list.Count - MaxEntries, 0) + extraDrop;
        if (drop <= 0) return list;
        var gone = Enumerable.Range(0, list.Count).OrderBy(i => list[i].At).ThenBy(i => i).Take(drop).ToHashSet();
        return list.Where((_, i) => !gone.Contains(i)).ToList();
    }

    private static byte[] Serialize(List<HintSeenEntry> list) =>
        JsonSerializer.SerializeToUtf8Bytes(new FileDto(1, list.Select(e => new EntryDto(e.Key, e.Dir, e.Cwd, e.Topic, e.Subject, e.Name,
            e.Rule, e.Level, e.At.ToString(DateFormat, CultureInfo.InvariantCulture))).ToList()), Json.Web);

    private sealed record FileDto(int Version, List<EntryDto> Entries);

    private sealed record EntryDto(string Key, string Dir, string? Cwd, string Topic, string Subject, string? Name, string Rule, string Level, string At);

    private enum ReadResult { Read, Missing, Defective, Newer, Locked }

    /// <summary>Neben der Datei liegt eine <c>.tmp</c>: ein Schreiber ersetzt sie gerade (oder ein Rest nach einem Absturz).</summary>
    private bool Replacing()
    {
        try
        {
            var full = Path.GetFullPath(_path);
            return Directory.EnumerateFiles(Path.GetDirectoryName(full)!, Path.GetFileName(full) + ".*.tmp").Any();
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return false;
        }
    }

    /// <summary>Liest die Datei in eine Liste, ändert den Stand nicht; legt nur eine defekte Datei beiseite.</summary>
    private ReadResult ReadFile(out List<HintSeenEntry> list)
    {
        list = [];
        byte[]? bytes = null;
        // ein Schreiber ersetzt die Datei vielleicht gerade: kurz wiederholen, bevor „fehlt“ oder „gesperrt“ gilt
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > MaxFileBytes)
                {
                    SetAside();
                    return ReadResult.Defective;
                }
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                break;
            }
            catch (Exception e) when (AutoTaskStore.IsFileError(e))
            {
                // erst nach der .tmp, dann nach der Datei sehen: wurde sie seit dem Öffnen fertig ersetzt, ist sie wieder da
                var missing = e is FileNotFoundException or DirectoryNotFoundException;
                if (attempt >= LockedWaits || (missing && attempt >= MissingWaits && !Replacing() && !File.Exists(_path)))
                    return missing ? ReadResult.Missing : ReadResult.Locked;
                _wait(WaitMs);
            }
        }

        try
        {
            if (bytes.Length == 0) throw new JsonException("leer");
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number)
                throw new JsonException("Form");
            var newer = !(version.TryGetDouble(out var v) && v == 1);
            if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in entries.EnumerateArray())
                    if (ReadEntry(element) is { } entry) list.Add(entry);
            }
            else if (!newer)
            {
                throw new JsonException("Form");
            }
            return newer ? ReadResult.Newer : ReadResult.Read;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            list = [];
            SetAside();
            return ReadResult.Defective;
        }
    }

    private static HintSeenEntry? ReadEntry(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        var key = Text(e, "key");
        var level = Text(e, "level");
        if (string.IsNullOrEmpty(key) || TooLong(key) || level is not ("warn" or "info")) return null;   // die Seite könnte ihn nie wieder zeigen
        if (Text(e, "at") is not { } at
            || !DateOnly.TryParseExact(at, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return null;
        return new HintSeenEntry(key, Text(e, "dir") ?? "", Text(e, "cwd"), Text(e, "topic") ?? "", Text(e, "subject") ?? "",
            Text(e, "name"), Text(e, "rule") ?? "", level, day);
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    // legt die defekte Datei beiseite; misslingt es, bleibt sie liegen und wird beim nächsten gelungenen Speichern ersetzt
    private void SetAside()
    {
        try
        {
            File.Move(_path, _path + ".defekt", overwrite: true);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            // bleibt Unreadable
        }
    }
}
