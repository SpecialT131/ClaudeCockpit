// OutputCoalescer.cs – dekodiert die Terminal-Ausgabe (UTF-8) und bündelt sie für den UI-Thread
// Stand: 2026-10-20
using System.Text;

namespace ClaudeCockpit.Core.Terminal;

public sealed class OutputCoalescer
{
    /// <summary>Höchstens so viele UTF-16-Zeichen liefert ein Flush (eine <c>output</c>-Nachricht).</summary>
    public const int DefaultMaxChars = 65536;

    private const int MinCapacity = 256;

    private readonly Lock _gate = new();
    private readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    private readonly int _maxChars;
    private char[] _buffer = [];
    private int _start; // Index des ersten wartenden Zeichens in _buffer
    private int _count; // Zahl der wartenden Zeichen

    /// <param name="maxChars">Höchstzahl der UTF-16-Zeichen je Flush, mindestens 2 (ein Surrogatpaar).</param>
    public OutputCoalescer(int maxChars = DefaultMaxChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChars, 2);
        _maxChars = maxChars;
    }

    /// <summary>
    /// <c>true</c>, solange dekodierter Text wartet (auch nach einem Flush, der nur einen Teil
    /// geliefert hat); ein unvollständiges Zeichen im Dekoder zählt nicht.
    /// </summary>
    public bool HasPending
    {
        get
        {
            lock (_gate) return _count > 0;
        }
    }

    /// <summary>
    /// Dekodiert <paramref name="utf8"/> und hängt den Text an. Thread-sicher.
    /// </summary>
    /// <returns>
    /// <c>true</c> genau dann, wenn vorher kein Text wartete und jetzt welcher wartet; ein Block,
    /// der nur den Anfang eines Zeichens enthält, liefert also <c>false</c>.
    /// </returns>
    public bool Append(ReadOnlySpan<byte> utf8)
    {
        lock (_gate)
        {
            var wasEmpty = _count == 0;
            // GetCharCount zählt die Bytes mit, die der Dekoder vom vorigen Block noch hält, und
            // ändert seinen Zustand nicht; GetChars merkt sich ein unvollständiges Zeichen am Ende.
            var needed = _decoder.GetCharCount(utf8, flush: false);
            EnsureSpace(needed);
            _count += _decoder.GetChars(utf8, _buffer.AsSpan(_start + _count, needed), flush: false);
            return wasEmpty && _count > 0;
        }
    }

    /// <summary>
    /// Entnimmt höchstens <c>maxChars</c> UTF-16-Zeichen vom Anfang des wartenden Texts, ohne ein
    /// Surrogatpaar zu trennen. Thread-sicher. Bleibt Text übrig, gilt der Zustand weiter als
    /// „nicht leer“ (das nächste <see cref="Append"/> liefert <c>false</c>).
    /// </summary>
    /// <returns>Das Stück, oder <c>null</c>, wenn nichts wartet.</returns>
    public string? Flush()
    {
        lock (_gate)
        {
            if (_count == 0) return null;

            var take = Math.Min(_count, _maxChars);
            if (take < _count && char.IsSurrogatePair(_buffer[_start + take - 1], _buffer[_start + take]))
                take--; // wegen maxChars ≥ 2 behält das Stück mindestens ein Zeichen

            var piece = new string(_buffer, _start, take);
            _count -= take;
            _start = _count == 0 ? 0 : _start + take;
            return piece;
        }
    }

    /// <summary>Sorgt für <paramref name="needed"/> freie Zeichen hinter dem wartenden Text.</summary>
    private void EnsureSpace(int needed)
    {
        if (_buffer.Length - (_start + _count) >= needed) return;

        if ((long)_count + needed <= _buffer.Length / 2)
        {
            // Rest an den Anfang rücken (Span.CopyTo verträgt überlappende Bereiche).
            _buffer.AsSpan(_start, _count).CopyTo(_buffer);
        }
        else
        {
            var capacity = Math.Max((long)_buffer.Length * 2, (long)_count + needed);
            var bigger = new char[(int)Math.Min(Math.Max(capacity, MinCapacity), Array.MaxLength)];
            _buffer.AsSpan(_start, _count).CopyTo(bigger);
            _buffer = bigger;
        }
        _start = 0;
    }
}
