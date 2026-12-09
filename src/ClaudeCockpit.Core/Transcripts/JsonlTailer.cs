// JsonlTailer.cs – liest eine wachsende JSONL-Datei zeilenweise nach (wie tail -f)
// Stand: 2026-11-10
using System.Text;

namespace ClaudeCockpit.Core.Transcripts;

public sealed class JsonlTailer : IDisposable
{
    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    private readonly StringBuilder _pending = new();
    private FileStream? _stream;
    private long _position;
    private int _scanned;   // so viele Zeichen am Anfang von _pending enthalten kein '\n'

    /// <param name="path">Datei (vom Aufrufer geprüft).</param>
    /// <param name="startOffset">Byte-Position, ab der gelesen wird (0 = Anfang). Ist die Datei beim Lesen kürzer,
    /// beginnt der Tailer wie beim Kürzen von vorn. Liegt die Position mitten in einer Zeile, ergibt deren Rest eine
    /// kaputte Zeile (der Aufrufer verwirft sie).</param>
    public JsonlTailer(string path, long startOffset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(startOffset);
        Path = path;
        _position = startOffset;
    }

    public string Path { get; }
    public bool Exists => File.Exists(Path);
    public DateTimeOffset? LastGrowth { get; private set; }

    /// <summary>true, wenn der letzte Aufruf an seiner Grenze (<c>maxBytes</c>) vor dem Ende der Datei aufhörte: Es
    /// liegen noch Bytes an (auch wenn er keine ganze Zeile lieferte, etwa mitten in einer langen Zeile).</summary>
    public bool HasMore { get; private set; }

    /// <summary>Zeichen, die der Tailer bisher aus seinem Puffer kopiert hat (fertige Zeilen und Rest); für Tests der
    /// linearen Laufzeit.</summary>
    internal long CharsMaterialized { get; private set; }

    /// <summary>Liefert alle seit dem letzten Aufruf vollständig geschriebenen Zeilen, aus höchstens
    /// <paramref name="maxBytes"/> neu gelesenen Bytes (ohne Angabe: bis zum Ende; den Rest meldet
    /// <see cref="HasMore"/>). Wirft bei Lesefehlern nicht
    /// (eine Ausnahme in <c>Poll</c> auf dem UI-Zeitgeber beendete das Cockpit, in <c>Apply</c>
    /// bräche sie das Ereignis mittendrin ab): Der Strom wird geschlossen, die Zeilen bis zum Fehler kommen zurück, und
    /// der nächste Aufruf liest an derselben Stelle weiter (Position, Puffer und Dekoder bleiben).</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> ≤ 0.</exception>
    public IReadOnlyList<string> ReadNewLines(DateTimeOffset now, long maxBytes = long.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        HasMore = false;
        var lines = new List<string>();
        if (_stream is null)
        {
            if (!File.Exists(Path)) return lines;
            try
            {
                _stream = new FileStream(Path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            }
            catch (IOException) { return lines; }
            catch (UnauthorizedAccessException) { return lines; }
        }

        long length;
        try { length = _stream.Length; }
        catch (IOException) { Reset(); return lines; }

        if (length < _position)
        {
            // Datei wurde gekürzt oder ersetzt → von vorn
            _position = 0;
            _pending.Clear();
            _scanned = 0;
            _decoder.Reset();
        }
        if (length == _position) return lines;

        var start = _position;
        try
        {
            _stream.Seek(_position, SeekOrigin.Begin);
            var buffer = new byte[64 * 1024];
            var chars = new char[buffer.Length + 16];
            int read;
            while (_position - start < maxBytes
                   && (read = _stream.Read(buffer, 0, (int)Math.Min(buffer.Length, maxBytes - (_position - start)))) > 0)
            {
                _position += read;   // nur gelesene Bytes zählen: der Puffer passt immer zur Position
                var n = _decoder.GetChars(buffer, 0, read, chars, 0, false);
                _pending.Append(chars, 0, n);
            }
            HasMore = _position - start >= maxBytes && _position < length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Reset();   // etwa eine Bereichssperre oder ein verschwundenes Netzlaufwerk; die Zeilen bis hier gelten
        }
        if (_position != start) LastGrowth = now;

        // Linear auch bei sehr langen Zeilen: nur der neu angehängte Teil wird nach '\n'
        // durchsucht, und der Puffer wird erst kopiert, wenn er eine fertige Zeile enthält.
        var lastNl = LastNewline();
        _scanned = _pending.Length;
        if (lastNl < 0) return lines;
        var complete = _pending.ToString(0, lastNl);
        var rest = _pending.ToString(lastNl + 1, _pending.Length - lastNl - 1);
        CharsMaterialized += complete.Length + rest.Length;
        foreach (var raw in complete.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length > 0) lines.Add(line);
        }
        _pending.Clear();
        _pending.Append(rest);
        _scanned = _pending.Length;   // der Rest steht hinter dem letzten '\n'
        return lines;
    }

    /// <summary>Stelle des letzten '\n' im Puffer oder −1; gesucht wird nur ab <see cref="_scanned"/> (davor steht keins).</summary>
    private int LastNewline()
    {
        var last = -1;
        var offset = 0;
        foreach (var chunk in _pending.GetChunks())
        {
            var span = chunk.Span;
            if (offset + span.Length > _scanned)
            {
                var from = Math.Max(0, _scanned - offset);
                var i = span[from..].LastIndexOf('\n');
                if (i >= 0) last = offset + from + i;
            }
            offset += span.Length;
        }
        return last;
    }

    private void Reset()
    {
        _stream?.Dispose();
        _stream = null;
    }

    public void Dispose() => Reset();
}
