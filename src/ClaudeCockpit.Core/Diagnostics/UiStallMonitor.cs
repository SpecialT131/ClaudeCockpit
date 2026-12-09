// UiStallMonitor.cs – Wächter des UI-Threads: wann antwortet er nicht, wie lange, und die Protokollzeilen dazu
// Stand: 2026-12-01
using System.Globalization;

namespace ClaudeCockpit.Core.Diagnostics;

/// <summary>Der UI-Thread antwortet seit <paramref name="Elapsed"/> nicht; <paramref name="Section"/> ist sein Abschnitt jetzt.</summary>
public readonly record struct UiStallBegin(TimeSpan Elapsed, string Section);

/// <summary>Er antwortet wieder: Dauer, zuletzt gemerkter Abschnitt, GC-Pausen in dieser Zeit.</summary>
public readonly record struct UiStallEnd(TimeSpan Elapsed, string Section, TimeSpan GcPauses);

/// <summary>Ergebnis eines Prüftakts: jetzt einen Herzschlag schicken, was zu melden ist (null = nichts) und um wie viel der
/// Prüftakt selbst zu spät kam (0 unter <see cref="UiStallMonitor.LateMs"/>).</summary>
public readonly record struct UiStallTick(bool SendBeat, UiStallBegin? Stall, TimeSpan Late = default);

/// <summary>Zustandsmaschine des Wächters (Regeln im Kopf der Datei).</summary>
public sealed class UiStallMonitor
{
    /// <summary>Abstand der Prüftakte.</summary>
    public const long IntervalMs = 1_000;

    /// <summary>Ab dieser Lücke zwischen zwei Prüftakten gilt die Uhr als gesprungen (Standby).</summary>
    public const long JumpMs = 10_000;

    /// <summary>Ab dieser Verspätung des Prüftakts selbst gibt es eine Auskunft (Kopf, „Late“).</summary>
    public const long LateMs = 5_000;

    private const long Tolerance = 100;

    /// <summary>Lohnt die Verspätung eine Zeile? Nur, wenn ohne den Standby (<paramref name="asleep"/>) noch
    /// <see cref="LateMs"/> bleiben.</summary>
    public static bool WorthReporting(TimeSpan late, TimeSpan asleep) => (late - asleep).TotalMilliseconds >= LateMs;

    private static ReadOnlySpan<long> Steps => [3_000, 10_000, 60_000];

    private readonly Lock _gate = new();
    private bool _open;             // ein Herzschlag ist unterwegs
    private long _sentAt;           // seine Zeit, um Standby verschoben
    private TimeSpan _gcAtSend;
    private int _reported;          // so viele Stufen sind gemeldet
    private string _section = UiActivity.None;
    private long? _lastTick;

    /// <summary>Prüftakt (Kopf).</summary>
    public UiStallTick Tick(long nowMs, string section, TimeSpan gcPauses)
    {
        lock (_gate)
        {
            var excess = Excess(nowMs);
            var gap = _lastTick is { } last ? nowMs - last - IntervalMs : 0;
            var late = gap >= LateMs ? TimeSpan.FromMilliseconds(gap) : TimeSpan.Zero;
            _lastTick = nowMs;
            if (!_open)
            {
                _open = true;
                _sentAt = nowMs;
                _gcAtSend = gcPauses;
                _reported = 0;
                _section = section;
                return new UiStallTick(true, null, late);
            }
            _sentAt += excess;
            _section = section;
            if (excess > 0) return new UiStallTick(false, null, late);   // nach einem Sprung der Uhr kein Hänger
            var elapsed = nowMs - _sentAt;
            var reached = _reported;
            while (reached < Steps.Length && elapsed + Tolerance >= Steps[reached]) reached++;
            if (reached == _reported) return new UiStallTick(false, null, late);
            _reported = reached;
            return new UiStallTick(false, new UiStallBegin(TimeSpan.FromMilliseconds(elapsed), section), late);
        }
    }

    /// <summary>Der Herzschlag lief auf dem UI-Thread; das Ende eines gemeldeten Hängers, sonst null.</summary>
    public UiStallEnd? Answered(long nowMs, TimeSpan gcPauses)
    {
        lock (_gate)
        {
            if (!_open) return null;
            _open = false;
            if (_reported == 0) return null;
            var elapsed = nowMs - _sentAt - Excess(nowMs);
            return new UiStallEnd(TimeSpan.FromMilliseconds(elapsed), _section, gcPauses - _gcAtSend);
        }
    }

    /// <summary>Was die Lücke seit dem letzten Prüftakt über einen Prüftakt hinaus lang ist, wenn die Uhr gesprungen ist; sonst 0.</summary>
    private long Excess(long nowMs) =>
        _lastTick is { } last && nowMs - last > JumpMs ? nowMs - last - IntervalMs : 0;
}

/// <summary>Protokollzeilen des Wächters (nur feste Wörter und Zahlen, deutsches Komma).</summary>
public static class UiStallLines
{
    /// <summary><paramref name="memoryLoadPercent"/> = belegter Arbeitsspeicher des PCs (null = unbekannt),
    /// <paramref name="workingSetBytes"/> = Arbeitsspeicher dieses Prozesses.</summary>
    public static string Begin(UiStallBegin stall, int? memoryLoadPercent, long workingSetBytes)
    {
        return $"UI-Thread antwortet seit {Seconds(stall.Elapsed)} s nicht (zuletzt: {stall.Section}; {Memory(memoryLoadPercent, workingSetBytes)}).";
    }

    /// <summary>Der Prüftakt selbst kam zu spät (UiStallMonitor, „Late“); <paramref name="asleep"/> = davon Standby des PCs.</summary>
    public static string Late(TimeSpan late, TimeSpan asleep, int? memoryLoadPercent, long workingSetBytes) =>
        $"UI-Wächter: Prüftakt kam {Seconds(late)} s zu spät (davon Standby {Seconds(asleep)} s; {Memory(memoryLoadPercent, workingSetBytes)}).";

    public static string End(UiStallEnd end) =>
        $"UI-Thread antwortet wieder nach {Seconds(end.Elapsed)} s (zuletzt: {end.Section}; GC-Pausen darin {Seconds(end.GcPauses)} s).";

    private static string Memory(int? loadPercent, long workingSetBytes)
    {
        var load = loadPercent is { } percent ? percent.ToString(CultureInfo.InvariantCulture) + " % belegt" : "unbekannt";
        var own = (workingSetBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture);
        return $"Speicher des PCs {load}, eigener {own} MiB";
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');
}
