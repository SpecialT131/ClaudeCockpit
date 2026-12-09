// AutoTaskQueueFile.cs – Warteschlange des Ausführers als Datei (task-runs\queue.json): „wartet“ für die Fenster aller
//                        Cockpits
// Stand: 2026-11-17
using System.Buffers;
using System.Text.Json;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Warteschlange des Ausführers als Datei <c>task-runs\queue.json</c>. Regeln im Kopf der Datei.</summary>
public static class AutoTaskQueueFile
{
    /// <summary>Größte Datei, die geschrieben und gelesen wird (64 KiB).</summary>
    public const int MaxBytes = 64 * 1024;

    private const int FormatVersion = 1;

    /// <summary>Schreibt <paramref name="runs"/> in dieser Reihenfolge atomar nach <paramref name="path"/>; wirft bei einem
    /// Datei-Fehler.</summary>
    public static void Write(string path, IReadOnlyList<PlannedRun> runs)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(runs);
        foreach (var run in runs)
        {
            if (run is null)
                throw new ArgumentException("Die Warteschlange enthält null.", nameof(runs));
            if (!AutoTask.IsValidId(run.TaskId))
                throw new ArgumentException("Ungültige Kennung einer Aufgabe in der Warteschlange.", nameof(runs));
            if (!run.Manual && run.Scheduled is null)
                throw new ArgumentException("Ein zeitlicher Lauf braucht einen Termin.", nameof(runs));
        }

        var count = runs.Count;
        var bytes = Serialize(runs, count);
        while (bytes.Length > MaxBytes && count > 0)
        {
            // nur die vorderen Läufe (die nächsten); Schätzung nach Größe, mindestens einer weniger je Runde
            count = (int)Math.Min(count - 1L, (long)count * MaxBytes / bytes.Length);
            bytes = Serialize(runs, count);
        }
        AutoTaskStore.WriteAtomic(path, bytes);
    }

    /// <summary>Die wartenden Läufe aus <paramref name="path"/> in ihrer Reihenfolge; fehlt oder unlesbar → leer (wirft
    /// nie).</summary>
    public static IReadOnlyList<PlannedRun> Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] raw;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxBytes) return [];
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            return [];
        }

        using var doc = AutoTaskStore.ParseDocument(raw);   // UTF-8, BOM, keine Kommentare, keine doppelten Schlüssel
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return [];
        var root = doc.RootElement;
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number) || number != FormatVersion)
            return [];
        if (!root.TryGetProperty("runs", out var list) || list.ValueKind != JsonValueKind.Array) return [];

        var runs = new List<PlannedRun>();
        foreach (var entry in list.EnumerateArray())
        {
            if (Entry(entry) is { } run) runs.Add(run);
        }
        return runs;
    }

    /// <summary>Löscht die Datei; wirft nie.</summary>
    public static void Delete(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (AutoTaskStore.IsFileError(e))
        {
            // gesperrt oder ein Ordner: bleibt; der nächste Ausführer überschreibt die Datei beim Übernehmen
        }
    }

    private static byte[] Serialize(IReadOnlyList<PlannedRun> runs, int count)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, AutoTaskStore.WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", FormatVersion);
            writer.WriteStartArray("runs");
            for (var i = 0; i < count; i++)
            {
                var run = runs[i];
                writer.WriteStartObject();
                writer.WriteString("taskId", run.TaskId);
                if (run.Scheduled is { } scheduled) writer.WriteString("scheduled", AutoTaskStore.FormatTime(scheduled));
                else writer.WriteNull("scheduled");
                writer.WriteBoolean("manual", run.Manual);
                writer.WriteBoolean("catchUp", run.CatchUp);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Ein Eintrag oder null (übergehen).</summary>
    private static PlannedRun? Entry(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object) return null;
        try
        {
            if (!entry.TryGetProperty("taskId", out var id) || id.ValueKind != JsonValueKind.String) return null;
            var taskId = id.GetString();
            if (!AutoTask.IsValidId(taskId)) return null;

            DateTimeOffset? scheduled = null;
            if (entry.TryGetProperty("scheduled", out var at) && at.ValueKind != JsonValueKind.Null)
            {
                if (at.ValueKind != JsonValueKind.String || !AutoTaskStore.TryParseTime(at.GetString()!, out var time)) return null;
                scheduled = time;
            }
            if (!Flag(entry, "manual", out var manual) || !Flag(entry, "catchUp", out var catchUp)) return null;
            if (!manual && scheduled is null) return null;
            return new PlannedRun(taskId!, scheduled, catchUp, manual);
        }
        catch (InvalidOperationException)
        {
            return null;   // ein Text mit einzelnem Ersatzzeichen (\ud800)
        }
    }

    private static bool Flag(JsonElement entry, string key, out bool value)
    {
        value = false;
        if (!entry.TryGetProperty(key, out var element)) return false;
        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                value = true;
                return true;
            case JsonValueKind.False:
                return true;
            default:
                return false;
        }
    }
}
