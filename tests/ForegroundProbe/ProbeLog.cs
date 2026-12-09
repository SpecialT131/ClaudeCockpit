// ProbeLog.cs – Protokolle des Prüfprogramms X1 (ForegroundProbe): JSON-Zeilen mit Zeitstempel, Lesen der Gegenseite
// Zweck: Jede Rolle schreibt ihr Protokoll als JSON-Zeilen (target.jsonl, sender.jsonl, Ergebnis ergebnis.jsonl) mit
//        „t“ (Ortszeit mit Millisekunden), „qpc“ (QueryPerformanceCounter über Stopwatch in ms – systemweit gleich, so lassen
//        sich die Zeiten beider Prozesse vergleichen) und „ev“ (Ereignis). Jede Zeile wird sofort geschrieben (AutoFlush),
//        die Datei ist für die Gegenseite und das Skript lesbar (FileShare.ReadWrite). JsonlTail liest neue, vollständige
//        Zeilen einer solchen Datei (der Sender liest so die Meldungen des Ziels je Fall).
// Stand: 2026-11-20
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ForegroundProbe;

internal static class ProbeClock
{
    /// <summary>Zeit in Millisekunden aus QueryPerformanceCounter (in allen Prozessen derselben Sitzung vergleichbar).</summary>
    public static double NowMs() => Math.Round(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, 1);
}

internal sealed class ProbeLog : IDisposable
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private bool _disposed;

    public ProbeLog(string path)
    {
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    public string Write(string ev, params (string Key, object? Value)[] fields)
    {
        var map = new Dictionary<string, object?>
        {
            ["t"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
            ["qpc"] = ProbeClock.NowMs(),
            ["ev"] = ev,
        };
        foreach (var (key, value) in fields) map[key] = value;
        return WriteMap(map);
    }

    public string WriteMap(IReadOnlyDictionary<string, object?> map)
    {
        var line = JsonSerializer.Serialize(map, Options);
        lock (_gate)
        {
            if (!_disposed) _writer.WriteLine(line);
        }
        return line;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Dispose();
        }
    }
}

/// <summary>Liest neue, vollständige JSON-Zeilen einer Datei, die ein anderer Prozess fortschreibt.</summary>
internal sealed class JsonlTail
{
    private readonly string _path;
    private readonly List<JsonElement> _items = [];
    private readonly List<byte> _partial = [];
    private long _offset;

    public JsonlTail(string path) => _path = path;

    public IReadOnlyList<JsonElement> Items => _items;

    /// <summary>Holt neue Zeilen; Rückgabe: Zahl der neu gelesenen. Unlesbare Zeilen werden übergangen.</summary>
    public int Poll()
    {
        if (!File.Exists(_path)) return 0;
        byte[] chunk;
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= _offset) return 0;
            stream.Seek(_offset, SeekOrigin.Begin);
            chunk = new byte[stream.Length - _offset];
            var read = 0;
            while (read < chunk.Length)
            {
                var n = stream.Read(chunk, read, chunk.Length - read);
                if (n == 0) break;
                read += n;
            }
            _offset += read;
            if (read < chunk.Length) Array.Resize(ref chunk, read);
        }
        catch (IOException)
        {
            return 0;
        }
        var added = 0;
        foreach (var b in chunk)
        {
            if (b != (byte)'\n')
            {
                _partial.Add(b);
                continue;
            }
            var text = Encoding.UTF8.GetString(_partial.ToArray()).TrimEnd('\r');
            _partial.Clear();
            if (text.Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(text);
                _items.Add(doc.RootElement.Clone());
                added++;
            }
            catch (JsonException)
            {
                // übergehen
            }
        }
        return added;
    }

    /// <summary>Wartet bis zu <paramref name="timeoutMs"/> auf eine Zeile, die <paramref name="match"/> erfüllt.</summary>
    public JsonElement? WaitFor(Func<JsonElement, bool> match, int timeoutMs, int fromIndex = 0)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            Poll();
            for (var i = fromIndex; i < _items.Count; i++)
            {
                if (match(_items[i])) return _items[i];
            }
            if (sw.ElapsedMilliseconds >= timeoutMs) return null;
            Thread.Sleep(20);
        }
    }

    public static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    public static double? Double(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
