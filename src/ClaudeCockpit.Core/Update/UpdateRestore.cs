// UpdateRestore.cs – restore.json: die Liste der Fenster, die nach einem Update wieder geöffnet werden
// Stand: 2026-12-17
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Update;

/// <summary>Art eines wieder zu öffnenden Fensters.</summary>
public enum UpdateRestoreKind
{
    /// <summary>Ein Cockpit mit einer Sitzung (<c>--resume ‹GUID›</c> oder neu).</summary>
    Session,

    /// <summary>Ein Cockpit, angehängt an eine Hintergrund-Sitzung (<c>attach ‹Kennung›</c>).</summary>
    Attach,

    /// <summary>Die Zentrale.</summary>
    Central,

    /// <summary>Ein Fenster mit festen Argumenten (<see cref="UpdateRestoreEntry.StartArgs"/>).</summary>
    Start,
}

/// <summary>Ein Fenster der Wiederöffnen-Liste. <c>Key</c> = Name der Statusdatei ohne <c>.json</c>
/// (<see cref="UpdateReopen.KeyOf"/>); <c>ClaudeArgs</c>: hatte der erste Start eigene Claude-Argumente (sie gehen nie mit);
/// <c>TestArgs</c> und <c>Completed</c> setzt das Fenster beim Schließen (<see cref="UpdateReopen.Complete"/>).</summary>
public sealed record UpdateRestoreEntry(string Key, UpdateRestoreKind Kind, string? Cwd, string? SessionId = null,
    string? AttachJob = null, bool Ended = false, bool ClaudeArgs = false, PixelRect? Frame = null,
    WindowPlacement? Placement = null, IReadOnlyList<string>? TestArgs = null, IReadOnlyList<string>? StartArgs = null,
    bool Completed = false);

/// <summary>Inhalt von <c>restore.json</c>: die Fenster in Reihenfolge der Datei und die Prüf-Optionen des Auslösers.</summary>
public sealed record UpdateRestoreFile(IReadOnlyList<UpdateRestoreEntry> Entries, IReadOnlyList<string> TriggerTestArgs);

public static class UpdateRestoreStore
{
    public const int Schema = 1;

    private static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    public static string Serialize(UpdateRestoreFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteNumber("schema", Schema);
            WriteStrings(w, "triggerTestArgs", file.TriggerTestArgs);
            w.WriteStartArray("entries");
            foreach (var e in file.Entries)
            {
                w.WriteStartObject();
                w.WriteString("key", e.Key);
                w.WriteString("kind", KindName(e.Kind));
                if (e.Cwd is not null) w.WriteString("cwd", e.Cwd);
                if (e.SessionId is not null) w.WriteString("sessionId", e.SessionId);
                if (e.AttachJob is not null) w.WriteString("attachJob", e.AttachJob);
                w.WriteBoolean("ended", e.Ended);
                w.WriteBoolean("claudeArgs", e.ClaudeArgs);
                if (e.Frame is { } f)
                {
                    w.WriteStartObject("frame");
                    w.WriteNumber("left", f.Left);
                    w.WriteNumber("top", f.Top);
                    w.WriteNumber("right", f.Right);
                    w.WriteNumber("bottom", f.Bottom);
                    w.WriteEndObject();
                }
                if (e.Placement is { } p)
                {
                    w.WriteStartObject("placement");
                    w.WriteNumber("left", p.Left);
                    w.WriteNumber("top", p.Top);
                    w.WriteNumber("width", p.Width);
                    w.WriteNumber("height", p.Height);
                    w.WriteBoolean("maximized", p.Maximized);
                    w.WriteEndObject();
                }
                if (e.TestArgs is not null) WriteStrings(w, "testArgs", e.TestArgs);
                if (e.StartArgs is not null) WriteStrings(w, "startArgs", e.StartArgs);
                w.WriteBoolean("completed", e.Completed);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static UpdateRestoreFile? Parse(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        if (json[0] == '\uFEFF') json = json[1..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("schema", out var sch) || sch.ValueKind != JsonValueKind.Number
                || !sch.TryGetInt32(out var schema) || schema != Schema) return null;

            IReadOnlyList<string> trigger = [];
            if (root.TryGetProperty("triggerTestArgs", out var t))
            {
                if (Strings(t) is not { } list) return null;
                trigger = list;
            }
            if (!root.TryGetProperty("entries", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var entries = new List<UpdateRestoreEntry>();
            foreach (var item in arr.EnumerateArray())
                if (ParseEntry(item) is { } entry) entries.Add(entry);
            return new UpdateRestoreFile(entries.AsReadOnly(), trigger);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static UpdateRestoreFile? Read(UpdatePaths paths) => Parse(ReadText(paths));

    /// <summary>Inhalt der Datei als Text (ohne BOM) oder null, wenn sie fehlt, nicht lesbar, zu groß oder kein UTF-8 ist.</summary>
    private static string? ReadText(UpdatePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        byte[] raw;
        try
        {
            using var stream = new FileStream(paths.RestoreFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > CockpitStatusStore.MaxBytes) return null;
            raw = new byte[stream.Length];
            stream.ReadExactly(raw);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                                      or System.Security.SecurityException)
        {
            return null;
        }
        try
        {
            return new UTF8Encoding(false, true).GetString(CockpitStatusStore.WithoutBom(raw));
        }
        catch (ArgumentException)
        {
            return null;   // ungültiges UTF-8
        }
    }

    public static bool TryChange(UpdatePaths paths, Func<UpdateRestoreFile?, UpdateRestoreFile> change)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(change);
        Mutex? mutex = null;
        var acquired = false;
        try
        {
            mutex = new Mutex(false, paths.RestoreMutexName);
            try
            {
                acquired = mutex.WaitOne(MutexWait);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            if (!acquired) return false;

            var text = ReadText(paths);
            if (HasForeignSchema(text)) return false;   // höhere oder fremde Fassung: nur lesen, nichts überschreiben
            var current = Parse(text);
            var next = change(current);
            var json = Serialize(next);
            if (current is not null && Serialize(current) == json) return true;
            var bytes = new UTF8Encoding(false).GetBytes(json);
            if (bytes.Length > CockpitStatusStore.MaxBytes) return false;
            return CockpitStatusStore.TryWriteAtomic(paths.RestoreFile, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException
                                      or ApplicationException)
        {
            return false;
        }
        finally
        {
            if (acquired) mutex!.ReleaseMutex();
            mutex?.Dispose();
        }
    }

    /// <summary>Ob <paramref name="json"/> ein Objekt mit einer Zahl <c>schema</c> ungleich <see cref="Schema"/> ist.</summary>
    private static bool HasForeignSchema(string? json)
    {
        if (string.IsNullOrEmpty(json)) return false;
        if (json[0] == '\uFEFF') json = json[1..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("schema", out var sch) && sch.ValueKind == JsonValueKind.Number
                   && !(sch.TryGetInt32(out var n) && n == Schema);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Liest <c>restore.json</c> und löscht sie unter dem Mutex <see cref="UpdatePaths.RestoreMutexName"/> in einem Zug. Null, wenn die Datei fehlt, kaputt ist, ein fremdes Schema trägt (dann
    /// bleibt sie liegen) oder der Mutex nicht in 2 s zu bekommen war (dann wird nichts gelöscht).</summary>
    public static UpdateRestoreFile? TakeAndDelete(UpdatePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Mutex? mutex = null;
        var acquired = false;
        try
        {
            mutex = new Mutex(false, paths.RestoreMutexName);
            try
            {
                acquired = mutex.WaitOne(MutexWait);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            if (!acquired) return null;
            var text = ReadText(paths);
            if (HasForeignSchema(text)) return null;
            var file = Parse(text);
            Delete(paths);
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException
                                      or ApplicationException)
        {
            return null;
        }
        finally
        {
            if (acquired) mutex!.ReleaseMutex();
            mutex?.Dispose();
        }
    }

    /// <summary>Löscht <c>restore.json</c>; fehlt sie oder ist sie gesperrt, bleibt es still.</summary>
    public static void Delete(UpdatePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        try
        {
            File.Delete(paths.RestoreFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static UpdateRestoreEntry? ParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) return null;
        if (Str(item, "key") is not { Length: > 0 } key) return null;
        if (KindOf(Str(item, "kind")) is not { } kind) return null;
        IReadOnlyList<string>? testArgs = null, startArgs = null;
        if (item.TryGetProperty("testArgs", out var ta) && ta.ValueKind != JsonValueKind.Null)
            if ((testArgs = Strings(ta)) is null) return null;
        if (item.TryGetProperty("startArgs", out var sa) && sa.ValueKind != JsonValueKind.Null)
            if ((startArgs = Strings(sa)) is null) return null;
        return new UpdateRestoreEntry(key, kind, Str(item, "cwd"), Str(item, "sessionId"), Str(item, "attachJob"),
            Bool(item, "ended"), Bool(item, "claudeArgs"), ParseFrame(item), ParsePlacement(item), testArgs, startArgs,
            Bool(item, "completed"));
    }

    private static PixelRect? ParseFrame(JsonElement item)
    {
        if (!item.TryGetProperty("frame", out var o) || o.ValueKind != JsonValueKind.Object) return null;
        if (Int(o, "left") is not { } l || Int(o, "top") is not { } t || Int(o, "right") is not { } r || Int(o, "bottom") is not { } b)
            return null;
        long width = (long)r - l, height = (long)b - t;
        if (width <= 0 || height <= 0 || !InRange(l) || !InRange(t) || width > 32767 || height > 32767) return null;
        return new PixelRect(l, t, r, b);
    }

    private static WindowPlacement? ParsePlacement(JsonElement item)
    {
        if (!item.TryGetProperty("placement", out var o) || o.ValueKind != JsonValueKind.Object) return null;
        if (Int(o, "left") is not { } l || Int(o, "top") is not { } t || Int(o, "width") is not { } w || Int(o, "height") is not { } h)
            return null;
        if (w <= 0 || h <= 0 || !InRange(l) || !InRange(t) || w > 32767 || h > 32767) return null;
        return new WindowPlacement(l, t, w, h, Bool(o, "maximized"));
    }

    private static bool InRange(int v) => v is >= -32767 and <= 32767;

    private static string? Str(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement o, string name)
        => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static IReadOnlyList<string>? Strings(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var x in e.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.String) return null;
            list.Add(x.GetString()!);
        }
        return list.AsReadOnly();
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        foreach (var v in values) w.WriteStringValue(v);
        w.WriteEndArray();
    }

    private static string KindName(UpdateRestoreKind kind) => kind switch
    {
        UpdateRestoreKind.Session => "session",
        UpdateRestoreKind.Attach => "attach",
        UpdateRestoreKind.Central => "central",
        _ => "start",
    };

    private static UpdateRestoreKind? KindOf(string? name) => name switch
    {
        "session" => UpdateRestoreKind.Session,
        "attach" => UpdateRestoreKind.Attach,
        "central" => UpdateRestoreKind.Central,
        "start" => UpdateRestoreKind.Start,
        _ => null,
    };
}
