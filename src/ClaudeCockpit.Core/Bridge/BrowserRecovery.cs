// BrowserRecovery.cs – entscheidet, ob die Anzeige nach einem Absturz des WebView2-Browserprozesses neu aufgebaut wird
// Zweck: Stirbt der Browserprozess, baut das Cockpit
//        Umgebung und WebView2 beider Fenster neu auf – höchstens 3 Versuche in 5 Minuten; danach bleibt im Fenster
//        die Meldung mit „Erneut versuchen“ (HostTexts.RecoveryFailedText), statt in einer Schleife neu aufzubauen.
//        Der Knopf versucht es ohne diese Zählung erneut (das entscheidet der Host, nicht diese Klasse).
// Stand: 2026-11-03
namespace ClaudeCockpit.Core.Bridge;

/// <param name="maxAttempts">Höchstzahl der Versuche im Fenster (mindestens 1; Standard <see cref="DefaultMaxAttempts"/>).</param>
/// <param name="window">Länge des gleitenden Fensters (größer als null; Standard <see cref="DefaultWindow"/>).</param>
public sealed class BrowserRecovery(int maxAttempts = BrowserRecovery.DefaultMaxAttempts, TimeSpan? window = null)
{
    /// <summary>Standard: höchstens 3 Versuche im Fenster.</summary>
    public const int DefaultMaxAttempts = 3;

    /// <summary>Standard-Länge des gleitenden Fensters: 5 Minuten.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(5);

    private readonly int _maxAttempts = ValidMaxAttempts(maxAttempts);
    private readonly TimeSpan _window = ValidWindow(window ?? DefaultWindow);

    // Zeitpunkte der begonnenen Versuche im Fenster, ältester vorn (aufsteigend, solange die Uhr monoton ist).
    private readonly Queue<TimeSpan> _attempts = new();

    /// <summary>Höchstzahl der Versuche im Fenster.</summary>
    public int MaxAttempts => _maxAttempts;

    /// <summary>Nummer des zuletzt begonnenen Versuchs im Fenster (1 … <see cref="MaxAttempts"/>), wie sie
    /// <see cref="TryBegin"/> beim Beginnen sah; 0 vor dem ersten. Für die Protokollzeile „Versuch n/3“.</summary>
    public int LastAttempt { get; private set; }

    /// <summary>true, wenn jetzt neu aufgebaut werden soll (weniger als <see cref="MaxAttempts"/> Versuche jünger als
    /// das Fenster); merkt sich dann <paramref name="now"/>. Abgelehnt ändert nichts.</summary>
    public bool TryBegin(TimeSpan now)
    {
        while (_attempts.Count > 0 && now - _attempts.Peek() >= _window)
            _attempts.Dequeue();
        if (_attempts.Count >= _maxAttempts)
            return false;
        _attempts.Enqueue(now);
        LastAttempt = _attempts.Count;
        return true;
    }

    private static int ValidMaxAttempts(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1, "maxAttempts");
        return value;
    }

    private static TimeSpan ValidWindow(TimeSpan value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, "window");
        return value;
    }
}
