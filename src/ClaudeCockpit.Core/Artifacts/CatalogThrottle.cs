// CatalogThrottle.cs – Drossel des Artefakt-Verzeichnisses auf ≈ einen halben Kern im Mittel
// Zweck: Eimer auf CPU-Zeit des lesenden Threads. Jeder Aufruf von NextPause (nach jeder Datei, Rückruf progress des Scanners,
//        und nach jedem Projekt außer dem letzten) bucht den Abschnitt seit dem letzten Aufruf: Guthaben + maxCores × Wanduhr −
//        verbrauchte CPU-Zeit, gedeckelt bei MaxCredit (1 s). Der Deckel gilt nach dem Abzug: Ein
//        Abschnitt ist gleichmäßige Arbeit (eine Datei), also zählt seine ganze Wanduhr – eine lange kalte Datei (40 s Wand, 4 s
//        CPU) kostet keine Pause, eine lange warme (4 s Wand, 4 s CPU) genau ihre Schuld (2 s → 4 s Pause). Ist das Guthaben
//        negativ, soll der Thread −Guthaben / maxCores pausieren, höchstens MaxPause (2 s) je Pause; unter MinPause (20 ms) keine
//        (die Schuld bleibt und wächst bis zur nächsten Pause). Die Pause selbst kostet nur Wanduhr und füllt das Guthaben beim
//        nächsten Aufruf wieder auf: Über längere Zeit verbraucht der Thread so höchstens maxCores Kerne im Mittel; nach einer
//        Ruhe höchstens MaxCredit / (1 − maxCores) CPU am Stück (2 s bei ½ Kern), weil die Ruhe in einen eigenen Abschnitt fällt
//        (der Scanner meldet sich nach der Planung, vor der ersten Datei; der Durchgang nach jedem Projekt). Kalt (die Platte
//        bremst, ≈ 0,1 Kern) entsteht kaum eine Pause; warm (≈ 1 Kern) verdoppelt sich die Dauer etwa.
// Stand: 2026-11-23
namespace ClaudeCockpit.Core.Artifacts;

public sealed class CatalogThrottle
{
    /// <summary>Kerne im Mittel für jeden Lauf des Verzeichnisses in der Zentrale.</summary>
    public const double DefaultMaxCores = 0.5;

    /// <summary>Höchstes Guthaben an CPU-Zeit.</summary>
    public static readonly TimeSpan MaxCredit = TimeSpan.FromSeconds(1);

    /// <summary>Längste Pause je Aufruf.</summary>
    public static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(2);

    /// <summary>Kürzere Pausen entfallen; die Schuld bleibt.</summary>
    public static readonly TimeSpan MinPause = TimeSpan.FromMilliseconds(20);

    private readonly double _maxCores;
    private readonly Func<TimeSpan> _threadCpu;
    private readonly Func<TimeSpan> _wall;
    private TimeSpan _lastCpu;
    private TimeSpan _lastWall;
    private double _creditTicks;

    /// <summary>Eine Drossel je lesendem Thread, über alle Läufe; auf diesem Thread anlegen.</summary>
    /// <param name="maxCores">Kerne im Mittel, größer 0 und endlich.</param>
    /// <param name="threadCpu">CPU-Zeit des lesenden Threads.</param>
    /// <param name="wall">Monotone Wanduhr.</param>
    public CatalogThrottle(double maxCores, Func<TimeSpan> threadCpu, Func<TimeSpan> wall)
    {
        if (!double.IsFinite(maxCores) || maxCores <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCores), maxCores, "Kerne im Mittel müssen größer 0 und endlich sein.");
        _maxCores = maxCores;
        _threadCpu = threadCpu ?? throw new ArgumentNullException(nameof(threadCpu));
        _wall = wall ?? throw new ArgumentNullException(nameof(wall));
        _lastCpu = _threadCpu();
        _lastWall = _wall();
    }

    /// <summary>Guthaben nach dem letzten Aufruf (negativ = Schuld); nur für Tests.</summary>
    internal TimeSpan Credit => TimeSpan.FromTicks((long)_creditTicks);

    /// <summary>Pause nach der Arbeit seit dem letzten Aufruf (Kopf); <see cref="TimeSpan.Zero"/> = weiterlesen.</summary>
    public TimeSpan NextPause()
    {
        var cpu = _threadCpu();
        var wall = _wall();
        var used = Math.Max(0, (cpu - _lastCpu).Ticks);
        var passed = Math.Max(0, (wall - _lastWall).Ticks);
        _lastCpu = cpu;
        _lastWall = wall;
        _creditTicks = Math.Min(MaxCredit.Ticks, _creditTicks + _maxCores * passed - used);   // Deckel nach dem Abzug (Kopf)
        if (_creditTicks >= 0) return TimeSpan.Zero;
        var pause = -_creditTicks / _maxCores;
        if (pause < MinPause.Ticks) return TimeSpan.Zero;
        return pause >= MaxPause.Ticks ? MaxPause : TimeSpan.FromTicks((long)Math.Round(pause));
    }
}
