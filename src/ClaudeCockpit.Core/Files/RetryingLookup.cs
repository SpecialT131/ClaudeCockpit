// RetryingLookup.cs – ein Wert, der beim ersten Bedarf geholt und gemerkt wird; ein Fehlschlag (null) wird nicht
//                     gemerkt, sondern beim nächsten Bedarf erneut versucht, höchstens alle RetryInterval (10 s)
// Zweck: Endpfad des Arbeitsordners für Vorschau und Ordnersuche. Die App (Hosting/PreviewService.cs,
//        Hosting/FolderSearch.cs) gibt den Abruf (FinalPath.OfDirectory) und die Uhr; je Dienst ein Objekt.
// Stand: 2026-10-25
namespace ClaudeCockpit.Core.Files;

public sealed class RetryingLookup
{
    /// <summary>Frühestens so lange nach einem gescheiterten Versuch wird erneut abgerufen.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    private readonly Func<string?> _resolve;
    private readonly Func<TimeSpan> _clock;
    private readonly Action<int>? _failed;
    private readonly Action? _recovered;
    private readonly Lock _gate = new();
    private string? _value;          // unter _gate geschrieben; einmal gesetzt, bleibt er
    private TimeSpan? _lastAttempt;  // unter _gate
    private int _failures;           // unter _gate

    /// <param name="resolve">Abruf (läuft auf dem Thread des Aufrufers, in der App nur im Hintergrund); null = gescheitert.</param>
    /// <param name="clock">Monotone Uhr (App: Environment.TickCount64).</param>
    /// <param name="failed">Nach dem n-ten Fehlschlag (n ab 1).</param>
    /// <param name="recovered">Nach dem ersten Erfolg, dem Fehlschläge vorausgingen.</param>
    public RetryingLookup(Func<string?> resolve, Func<TimeSpan> clock, Action<int>? failed = null, Action? recovered = null)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(clock);
        _resolve = resolve;
        _clock = clock;
        _failed = failed;
        _recovered = recovered;
    }

    /// <summary>Der gemerkte Wert, sonst ein fälliger neuer Versuch (Kopf); null = nicht bestimmbar (jetzt).</summary>
    public string? Value
    {
        get
        {
            if (Volatile.Read(ref _value) is { } done) return done;
            lock (_gate)
            {
                if (_value is { } value) return value;
                var now = _clock();
                if (_lastAttempt is { } last && now - last < RetryInterval) return null;
                _lastAttempt = now;
                var result = _resolve();
                if (result is null)
                {
                    _failed?.Invoke(++_failures);
                    return null;
                }
                Volatile.Write(ref _value, result);
                if (_failures > 0) _recovered?.Invoke();
                return result;
            }
        }
    }
}
