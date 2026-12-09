// FailureBackoff.cs – wiederholte Fehler eines Arbeitsschritts: Protokoll gedrosselt, Abstand bis zum nächsten Versuch wachsend
// Zweck: Ein Dauerfehler im Nachlesen der Nutzung darf
//        weder das Protokoll fluten noch den Rechner beschäftigen. Fail(key) zählt einen Fehler: Derselbe Fehler (gleicher
//        Schlüssel, etwa Typ und Aufrufliste) kommt einmal mit Aufrufliste ins Protokoll, danach nur jeder 100. ohne
//        (FailureLogGate je Schlüssel, höchstens MaxKeys Schlüssel gemerkt, darüber beginnt die Liste neu). Der Abstand
//        bis zum nächsten Versuch verdoppelt sich ab first je Fehler in Folge bis max; Succeeded setzt ihn zurück, nicht
//        die Drossel eines Fehlers. Nicht threadsicher: eine Instanz je Thread.
// Stand: 2026-11-10
namespace ClaudeCockpit.Core.Logging;

/// <summary>Was mit einem Fehler geschieht: <paramref name="Log"/> = ins Protokoll, <paramref name="WithStack"/> = mit
/// Aufrufliste (nur beim ersten dieses Schlüssels), <paramref name="Count"/> = wievielter dieses Schlüssels,
/// <paramref name="Delay"/> = Abstand bis zum nächsten Versuch.</summary>
public readonly record struct FailureStep(bool Log, bool WithStack, long Count, TimeSpan Delay);

public sealed class FailureBackoff
{
    /// <summary>Höchstens so viele verschiedene Fehler merkt sich die Drossel.</summary>
    public const int MaxKeys = 32;

    private readonly TimeSpan _first;
    private readonly TimeSpan _max;
    private readonly Dictionary<string, FailureLogGate> _gates = new(StringComparer.Ordinal);
    private int _inRow;

    public FailureBackoff(TimeSpan first, TimeSpan max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(first, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, first);
        _first = first;
        _max = max;
    }

    /// <summary>Zahl der gemerkten Fehlerschlüssel (höchstens <see cref="MaxKeys"/>).</summary>
    public int KnownKeys => _gates.Count;

    public FailureStep Fail(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!_gates.TryGetValue(key, out var gate))
        {
            if (_gates.Count >= MaxKeys) _gates.Clear();
            _gates[key] = gate = new FailureLogGate(first: 1, everyNth: 100);
        }
        var log = gate.ShouldLog();
        _inRow++;
        var ticks = _first.Ticks;
        for (var i = 1; i < _inRow && ticks < _max.Ticks; i++) ticks *= 2;   // verdoppeln, bis die Grenze erreicht ist
        return new FailureStep(log, gate.Count == 1, gate.Count, TimeSpan.FromTicks(Math.Min(ticks, _max.Ticks)));
    }

    /// <summary>Ein Durchgang gelang: der nächste Fehler wartet wieder <c>first</c>.</summary>
    public void Succeeded() => _inRow = 0;
}
