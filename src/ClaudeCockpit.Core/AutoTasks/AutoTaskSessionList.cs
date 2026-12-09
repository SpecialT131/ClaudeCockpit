// AutoTaskSessionList.cs – dauerhafte Liste der Aufgabensitzungen (task-sessions.json neben den Laufordnern)
// Stand: 2026-11-28
using System.Buffers;
using System.Text.Json;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ein Lauf einer automatischen Aufgabe als Sitzung (Regeln im Kopf von <c>AutoTaskSessionList.cs</c>).</summary>
public sealed record AutoTaskSessionEntry(
    string SessionId,
    string TaskId,
    string RunId,
    string Name,
    string Folder,
    DateTimeOffset Started,
    DateTimeOffset? Ended,
    AutoTaskRunState State,
    decimal? CostUsd,
    bool Seen);

/// <summary>Inhalt von <c>task-sessions.json</c>. <paramref name="Backfilled"/> = der Nachtrag aus den Laufordnern ist
/// gelaufen; <paramref name="Unreadable"/> = die Datei war nicht lesbar (Runs dann leer).</summary>
public sealed record AutoTaskSessionDocument(IReadOnlyList<AutoTaskSessionEntry> Runs, bool Backfilled, bool Unreadable)
{
    /// <summary>Keine Einträge, nicht nachgetragen, lesbar.</summary>
    public static readonly AutoTaskSessionDocument Empty = new([], false, false);
}

/// <summary>Liste der Aufgabensitzungen; Regeln im Kopf der Datei.</summary>
public static class AutoTaskSessionList
{
    /// <summary>Dateiname neben den Laufordnern (<see cref="AutoTaskPaths.SessionsFile"/>).</summary>
    public const string FileName = "task-sessions.json";

    /// <summary>Benannter Mutex, unter dem jedes Cockpit die Liste liest, ändert und schreibt.</summary>
    public const string MutexName = @"Local\ClaudeCockpit.AutoTaskSessions";

    /// <summary>Höchstzahl der Einträge; darüber fallen die ältesten weg.</summary>
    public const int MaxEntries = 50_000;

    /// <summary>Größte Datei, die gelesen wird (32 MiB).</summary>
    public const long MaxBytes = 32L * 1024 * 1024;

    /// <summary>Endung der beiseitegelegten defekten Liste (<c>task-sessions.json.defekt</c>).</summary>
    public const string DefectSuffix = ".defekt";

    private const int FormatVersion = 1;

    /// <summary>Liest die Liste aus <paramref name="path"/> ohne Mutex; wirft nie (außer bei null).</summary>
    public static AutoTaskSessionDocument Read(string path) => Read(path, MaxBytes);

    internal static AutoTaskSessionDocument Read(string path, long maxBytes) => Read(path, maxBytes, out _);

    /// <summary><paramref name="fileError"/> = die Datei ließ sich nicht öffnen oder lesen (Sperre, Zugriff); dann ist es kein
    /// Fehler des Inhalts, und <see cref="Update"/> legt sie nie beiseite.</summary>
    internal static AutoTaskSessionDocument Read(string path, long maxBytes, out bool fileError)
    {
        fileError = false;
        ArgumentNullException.ThrowIfNull(path);
        byte[] raw;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes) return Unreadable();
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
        }
        catch (FileNotFoundException)
        {
            return AutoTaskSessionDocument.Empty;
        }
        catch (DirectoryNotFoundException)
        {
            return AutoTaskSessionDocument.Empty;
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            fileError = true;
            return Unreadable();
        }

        using var doc = AutoTaskStore.ParseDocument(raw);
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return Unreadable();
        var root = doc.RootElement;
        if (!root.TryGetProperty("runs", out var list) || list.ValueKind != JsonValueKind.Array) return Unreadable();
        var backfilled = root.TryGetProperty("backfilled", out var flag) && flag.ValueKind == JsonValueKind.True;
        var runs = new List<AutoTaskSessionEntry>();
        foreach (var item in list.EnumerateArray())
        {
            if (runs.Count >= MaxEntries) break;
            if (ReadEntry(item) is { } entry) runs.Add(entry);
        }
        return new AutoTaskSessionDocument(runs, backfilled, Unreadable: false);
    }

    /// <summary>Liest die Liste unter dem Mutex <see cref="MutexName"/>, wendet <paramref name="change"/> an und schreibt sie
    /// atomar. false bei Zeitlimit des Mutex oder Dateifehler; wirft nie.</summary>
    public static bool Update(string path, Func<AutoTaskSessionDocument, AutoTaskSessionDocument> change, TimeSpan mutexWait) =>
        Update(path, change, mutexWait, MutexName);

    internal static bool Update(string path, Func<AutoTaskSessionDocument, AutoTaskSessionDocument> change, TimeSpan mutexWait,
        string mutexName, long maxBytes = MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(change);
        var done = false;
        AutoTaskStore.WithMutex(mutexName, mutexWait, () =>
        {
            try
            {
                var current = Read(path, maxBytes, out var fileError);
                if (fileError) return;   // vorübergehend gesperrt: nichts verschieben, nichts schreiben, der Aufrufer wiederholt
                if (current.Unreadable)
                {
                    File.Move(path, path + DefectSuffix, overwrite: true);
                    current = AutoTaskSessionDocument.Empty;
                }
                AutoTaskStore.WriteAtomic(path, SerializeCapped(change(current), maxBytes / 2));
                done = true;
            }
            catch (Exception e) when (AutoTaskStore.IsFileError(e))
            {
                done = false;
            }
        });
        return done;
    }

    /// <summary>Setzt oder ersetzt den Eintrag (Schlüssel Aufgabe + Lauf), „gesehen“ bleibt; rein.</summary>
    public static AutoTaskSessionDocument Upsert(AutoTaskSessionDocument doc, AutoTaskSessionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(entry);
        if (!HandoffArguments.IsSessionId(entry.SessionId)) return doc;
        var runs = doc.Runs.ToList();
        var index = runs.FindIndex(r => Same(r, entry.TaskId, entry.RunId));
        if (index >= 0) runs[index] = entry with { Seen = entry.Seen || runs[index].Seen };
        else runs.Add(entry);
        return Cap(doc with { Runs = runs }, MaxEntries);
    }

    /// <summary>Nachtrag: jeder Eintrag wie <see cref="Upsert"/> nacheinander („gesehen“ bleibt, Kennungen nicht in
    /// GUID-Form fallen weg), danach <c>Backfilled</c> = true und einmal <see cref="Cap"/>. Über ein Verzeichnis der Schlüssel,
    /// damit viele Einträge nicht quadratisch kosten; rein.</summary>
    public static AutoTaskSessionDocument MergeBackfill(AutoTaskSessionDocument doc, IReadOnlyList<AutoTaskSessionEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(entries);
        var runs = doc.Runs.ToList();
        var index = new Dictionary<(string TaskId, string RunId), int>();
        for (var i = 0; i < runs.Count; i++)
            index.TryAdd((runs[i].TaskId, runs[i].RunId), i);   // wie Upsert: der erste gleiche Schlüssel zählt
        foreach (var entry in entries)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (!HandoffArguments.IsSessionId(entry.SessionId)) continue;
            var key = (entry.TaskId, entry.RunId);
            if (index.TryGetValue(key, out var at))
            {
                runs[at] = entry with { Seen = entry.Seen || runs[at].Seen };
            }
            else
            {
                index[key] = runs.Count;
                runs.Add(entry);
            }
        }
        return Cap(doc with { Runs = runs, Backfilled = true }, MaxEntries);
    }

    /// <summary>Setzt „gesehen“ am Lauf; ein unbekannter Lauf ändert nichts; rein.</summary>
    public static AutoTaskSessionDocument MarkSeen(AutoTaskSessionDocument doc, string taskId, string runId)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (!doc.Runs.Any(r => Same(r, taskId, runId) && !r.Seen)) return doc;
        return doc with { Runs = doc.Runs.Select(r => Same(r, taskId, runId) ? r with { Seen = true } : r).ToList() };
    }

    /// <summary>Höchstens <paramref name="max"/> Einträge: die mit dem jüngsten Start bleiben, die Reihenfolge auch; rein.</summary>
    internal static AutoTaskSessionDocument Cap(AutoTaskSessionDocument doc, int max)
    {
        if (doc.Runs.Count <= max) return doc;
        var keep = doc.Runs.Select((r, i) => (r, i)).OrderByDescending(x => x.r.Started).ThenByDescending(x => x.i)
            .Take(max).Select(x => x.i).ToHashSet();
        return doc with { Runs = doc.Runs.Where((_, i) => keep.Contains(i)).ToList() };
    }

    private static bool Same(AutoTaskSessionEntry r, string taskId, string runId) =>
        string.Equals(r.TaskId, taskId, StringComparison.Ordinal) && string.Equals(r.RunId, runId, StringComparison.Ordinal);

    private static AutoTaskSessionDocument Unreadable() => new([], false, Unreadable: true);

    private static AutoTaskSessionEntry? ReadEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        try
        {
            var sessionId = Text(item, "sessionId");
            var taskId = Text(item, "taskId");
            var runId = Text(item, "runId");
            var name = Text(item, "name");
            var folder = Text(item, "folder");
            var started = Text(item, "started");
            var stateText = Text(item, "state");
            if (sessionId is null || taskId is null || runId is null || name is null || folder is null || started is null
                || stateText is null) return null;
            if (!HandoffArguments.IsSessionId(sessionId)) return null;
            if (!AutoTaskRunRecord.TryStateFromName(stateText, out var state)) return null;
            if (!AutoTaskStore.TryParseTime(started, out var start)) return null;
            DateTimeOffset? ended = null;
            if (Text(item, "ended") is { } endedText)
            {
                if (!AutoTaskStore.TryParseTime(endedText, out var end)) return null;
                ended = end;
            }
            decimal? cost = null;
            if (item.TryGetProperty("costUsd", out var c) && c.ValueKind != JsonValueKind.Null)
            {
                if (c.ValueKind != JsonValueKind.Number || !c.TryGetDecimal(out var d)) return null;
                cost = d;
            }
            var seen = item.TryGetProperty("seen", out var s) && s.ValueKind == JsonValueKind.True;
            return new AutoTaskSessionEntry(sessionId, taskId, runId, name, folder, start, ended, state, cost, seen);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new FormatException();
        return value.GetString();
    }

    /// <summary>Serialisiert <paramref name="doc"/>; ist das Ergebnis größer als <paramref name="limit"/>, fallen die ältesten
    /// Einträge (nach Start) weg, bis es hineinpasst – so entsteht nie eine Datei, die <c>Read</c> als zu groß verwirft.</summary>
    internal static byte[] SerializeCapped(AutoTaskSessionDocument doc, long limit)
    {
        var bytes = Serialize(doc);
        while (bytes.Length > limit && doc.Runs.Count > 0)
        {
            // Anteil nach Bytes, mit Luft; mindestens ein Eintrag weniger, damit es endet.
            var keep = (int)Math.Min(doc.Runs.Count - 1, (long)((double)doc.Runs.Count * limit / bytes.Length * 0.9));
            doc = Cap(doc, Math.Max(0, keep));
            bytes = Serialize(doc);
        }
        return bytes;
    }

    private static byte[] Serialize(AutoTaskSessionDocument doc)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, AutoTaskStore.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteBoolean("backfilled", doc.Backfilled);
            writer.WriteStartArray("runs");
            foreach (var r in doc.Runs)
            {
                writer.WriteStartObject();
                writer.WriteString("sessionId", r.SessionId);
                writer.WriteString("taskId", r.TaskId);
                writer.WriteString("runId", r.RunId);
                writer.WriteString("name", r.Name);
                writer.WriteString("folder", r.Folder);
                writer.WriteString("started", AutoTaskStore.FormatTime(r.Started));
                if (r.Ended is { } ended) writer.WriteString("ended", AutoTaskStore.FormatTime(ended));
                else writer.WriteNull("ended");
                writer.WriteString("state", AutoTaskRunRecord.StateName(r.State));
                if (r.CostUsd is { } cost) writer.WriteNumber("costUsd", cost);
                else writer.WriteNull("costUsd");
                writer.WriteBoolean("seen", r.Seen);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }
}
