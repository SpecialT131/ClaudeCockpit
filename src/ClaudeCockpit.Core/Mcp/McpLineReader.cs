// McpLineReader.cs – Zeilen von stdin des MCP-Servers „cockpit-aufgaben“ lesen
// Zweck: MCP über stdio = je Nachricht eine Zeile JSON in UTF-8. Der Leser sammelt Bytes bis zum \n und dekodiert erst
//        die ganze Zeile – so zerreißt kein Zeichen an einer Puffergrenze.
// Stand: 2026-11-18
using System.Text;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Problem einer gelesenen Zeile.</summary>
public enum McpLineProblem
{
    None,
    TooLong,
    NotUtf8,
}

/// <summary>Eine Zeile: <see cref="Text"/> nur ohne Problem, sonst null.</summary>
public sealed record McpLine(string? Text, McpLineProblem Problem);

public sealed class McpLineReader
{
    /// <summary>Größte Zeile in Bytes (4 MiB).</summary>
    public const int MaxLineBytes = 4 * 1024 * 1024;

    private const int ChunkSize = 16 * 1024;
    private const int InitialLineCapacity = 1024;
    private const int KeptLineCapacity = 64 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Stream _input;
    private readonly int _maxBytes;
    private readonly byte[] _chunk = new byte[ChunkSize];
    private int _chunkStart;
    private int _chunkEnd;
    private byte[] _line = new byte[InitialLineCapacity];
    private int _lineLength;
    private bool _discarding;
    private bool _ended;

    public McpLineReader(Stream input, int maxBytes = MaxLineBytes)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxBytes, Array.MaxLength - 1);
        _input = input;
        _maxBytes = maxBytes;
    }

    /// <summary>Größe des Puffers der laufenden Zeile (für Tests: eine zu lange Zeile wird nicht gehalten).</summary>
    internal int LineCapacity => _line.Length;

    /// <summary>Nächste nicht leere Zeile oder null am Ende der Eingabe.</summary>
    public async Task<McpLine?> ReadAsync(CancellationToken ct)
    {
        while (true)
        {
            if (_chunkStart == _chunkEnd)
            {
                if (_ended)
                    return null;
                var read = await _input.ReadAsync(_chunk.AsMemory(), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    _ended = true;
                    return TakeLine();   // letzte Zeile ohne \n; null, wenn nichts mehr da ist
                }
                _chunkStart = 0;
                _chunkEnd = read;
            }

            var available = _chunk.AsSpan(_chunkStart, _chunkEnd - _chunkStart);
            var newline = available.IndexOf((byte)'\n');
            Append(newline >= 0 ? available[..newline] : available);
            _chunkStart += newline >= 0 ? newline + 1 : available.Length;
            if (newline >= 0 && TakeLine() is { } line)
                return line;
        }
    }

    /// <summary>Hängt Bytes an die laufende Zeile; über der Grenze (plus ein mögliches \r) wird sie verworfen.</summary>
    private void Append(ReadOnlySpan<byte> part)
    {
        if (_discarding || part.IsEmpty)
            return;
        var needed = (long)_lineLength + part.Length;
        if (needed > (long)_maxBytes + 1)
        {
            _discarding = true;
            _lineLength = 0;
            ReleaseLine();
            return;
        }
        if (needed > _line.Length)
        {
            var capacity = (int)Math.Min(Math.Max(needed, (long)_line.Length * 2), (long)_maxBytes + 1);
            Array.Resize(ref _line, capacity);
        }
        part.CopyTo(_line.AsSpan(_lineLength));
        _lineLength += part.Length;
    }

    /// <summary>Schließt die laufende Zeile ab; null bei einer leeren Zeile (übergehen).</summary>
    private McpLine? TakeLine()
    {
        if (_discarding)
        {
            _discarding = false;
            return new McpLine(null, McpLineProblem.TooLong);
        }
        var length = _lineLength;
        _lineLength = 0;
        if (length > 0 && _line[length - 1] == (byte)'\r')
            length--;
        McpLine? line;
        if (length == 0)
            line = null;
        else if (length > _maxBytes)
            line = new McpLine(null, McpLineProblem.TooLong);
        else
        {
            try
            {
                line = new McpLine(StrictUtf8.GetString(_line, 0, length), McpLineProblem.None);
            }
            catch (DecoderFallbackException)
            {
                line = new McpLine(null, McpLineProblem.NotUtf8);
            }
        }
        ReleaseLine();
        return line;
    }

    /// <summary>Gibt einen groß gewordenen Puffer frei, damit eine lange Zeile nicht dauerhaft Speicher hält.</summary>
    private void ReleaseLine()
    {
        if (_line.Length > KeptLineCapacity)
            _line = new byte[InitialLineCapacity];
    }
}
