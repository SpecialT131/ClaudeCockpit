// AgentTickMeter.cs – Phasen eines Agenten-Takts messen, die Protokollzeile eines langsamen Takts und ihre Drossel
// Stand: 2026-12-11
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ClaudeCockpit.Core.Diagnostics;

/// <summary>Teile des Agenten-Takts in der Reihenfolge der Protokollzeile; bis <see cref="PollRest"/> gehören sie zu
/// <c>AgentTracker.Poll</c>.</summary>
public enum AgentTickPart
{
    /// <summary>Warten auf die Sperre des Trackers.</summary>
    Lock,

    /// <summary>Workflow-Läufe durchsuchen (Journal, Ordner, Skript).</summary>
    Runs,

    /// <summary>Protokolle und .meta.json der Agenten.</summary>
    Agents,

    /// <summary>Hauptprotokoll.</summary>
    MainTranscript,

    /// <summary>Team- und Aufgabendateien.</summary>
    Teams,

    /// <summary>Alles Übrige in Poll.</summary>
    PollRest,

    /// <summary>Gesehen, Nachlesen der Artefakte und Artefakt-Verzeichnis.</summary>
    Artifacts,

    Git,

    /// <summary>Publisher und Senden an die Hauptseite.</summary>
    Send,

    /// <summary>Ereignisse der Sitzung und Benachrichtigungen.</summary>
    Events,

    /// <summary>Zustand, Taskleiste, Titel, Statusdatei.</summary>
    State,

    /// <summary>Automatik des Agentenfensters.</summary>
    Automation,

    /// <summary>Wechsel-Automatik des Hauptfensters (Unendlich-Sitzung: Eingaben bauen, Automat, Wirkungen).</summary>
    SessionSwitch,

    /// <summary>editor.openOnEdit.</summary>
    Editor,

    /// <summary>Agenten-, Vorschau- und Nutzungsfenster.</summary>
    Windows,
}

/// <summary>Messung eines Agenten-Takts (Regeln im Kopf der Datei).</summary>
public sealed class AgentTickMeter
{
    private const long MinPartMs = 5;

    private static readonly int s_count = Enum.GetValues<AgentTickPart>().Length;

    private readonly Action<string>? _onSection;
    private readonly Func<long> _timestamp;
    private readonly long _frequency;
    private readonly Func<TimeSpan> _gcPauses;
    private readonly long[] _ticks = new long[s_count];   // je Teil, in Einheiten der Uhr
    private bool _running;
    private int _part = -1;          // offener Teil; −1 = keiner
    private long _start;
    private long _partStart;
    private long _elapsedMs;
    private TimeSpan _gcAtStart;
    private TimeSpan _gc;

    /// <param name="onSection">Bekommt den Namen des Abschnitts bei jedem <see cref="Enter"/>; null = niemand.</param>
    /// <param name="timestamp">Uhr; Standard <see cref="Stopwatch.GetTimestamp"/>.</param>
    /// <param name="frequency">Einheiten der Uhr je Sekunde; Standard <see cref="Stopwatch.Frequency"/>.</param>
    /// <param name="gcPauses">Summe der GC-Pausen des Prozesses; Standard <see cref="GC.GetTotalPauseDuration"/>.</param>
    public AgentTickMeter(Action<string>? onSection = null, Func<long>? timestamp = null, long? frequency = null,
                          Func<TimeSpan>? gcPauses = null)
    {
        _onSection = onSection;
        _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        _frequency = frequency ?? Stopwatch.Frequency;
        _gcPauses = gcPauses ?? GC.GetTotalPauseDuration;
    }

    /// <summary>Name des Teils in der Protokollzeile.</summary>
    public static string Name(AgentTickPart part) => part switch
    {
        AgentTickPart.Lock => "Sperre",
        AgentTickPart.Runs => "Läufe",
        AgentTickPart.Agents => "Agenten",
        AgentTickPart.MainTranscript => "Hauptprotokoll",
        AgentTickPart.Teams => "Teams",
        AgentTickPart.PollRest => "Rest",
        AgentTickPart.Artifacts => "Artefakte",
        AgentTickPart.Git => "Git",
        AgentTickPart.Send => "Senden",
        AgentTickPart.Events => "Ereignisse",
        AgentTickPart.State => "Zustand",
        AgentTickPart.Automation => "Automatik",
        AgentTickPart.SessionSwitch => "Sitzungswechsel",
        AgentTickPart.Editor => "Editor",
        AgentTickPart.Windows => "Fenster",
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    /// <summary>Ein Takt beginnt.</summary>
    public void Begin()
    {
        Array.Clear(_ticks);
        _part = -1;
        _running = true;
        _gcAtStart = _gcPauses();
        _start = _timestamp();
    }

    /// <summary>Der vorige Teil endet, <paramref name="part"/> beginnt; außerhalb eines Takts ohne Wirkung auf die Messung.</summary>
    public void Enter(AgentTickPart part)
    {
        if (!_running) return;
        var now = _timestamp();
        ClosePart(now);
        _part = (int)part;
        _partStart = now;
        _onSection?.Invoke(UiSections.TickPart(part));
    }

    /// <summary>Der Takt ist zu Ende; seine Dauer in ms.</summary>
    public long End()
    {
        if (!_running) return _elapsedMs;
        var now = _timestamp();
        ClosePart(now);
        _running = false;
        _gc = _gcPauses() - _gcAtStart;
        _elapsedMs = ToMs(now - _start);
        return _elapsedMs;
    }

    /// <summary>Protokollzeile des zuletzt beendeten Takts (Kopf).</summary>
    public string Describe()
    {
        var line = new StringBuilder();
        line.Append(CultureInfo.InvariantCulture, $"Agenten-Takt dauerte {_elapsedMs} ms (");
        long poll = 0;
        for (var i = 0; i <= (int)AgentTickPart.PollRest; i++) poll += _ticks[i];
        if (ToMs(poll) >= MinPartMs)
        {
            line.Append(CultureInfo.InvariantCulture, $"Poll {ToMs(poll)}");
            var separator = ": ";
            for (var i = 0; i <= (int)AgentTickPart.PollRest; i++)
            {
                if (!Append(i, separator)) continue;
                separator = ", ";
            }
            line.Append("; ");
        }
        for (var i = (int)AgentTickPart.PollRest + 1; i < s_count; i++)
            if (Append(i, "")) line.Append("; ");
        line.Append(CultureInfo.InvariantCulture, $"GC-Pausen {(long)_gc.TotalMilliseconds}).");
        return line.ToString();

        bool Append(int index, string before)
        {
            var ms = ToMs(_ticks[index]);
            if (ms < MinPartMs) return false;
            line.Append(CultureInfo.InvariantCulture, $"{before}{Name((AgentTickPart)index)} {ms}");
            return true;
        }
    }

    private void ClosePart(long now)
    {
        if (_part < 0) return;
        _ticks[_part] += now - _partStart;
        _part = -1;
    }

    private long ToMs(long ticks) => (long)(ticks * 1000.0 / _frequency);
}

/// <summary>Wann ein langsamer Agenten-Takt eine Protokollzeile bekommt (Regeln im Kopf der Datei).</summary>
public sealed class SlowTickGate
{
    /// <summary>Über dieser Dauer ist ein Takt langsam.</summary>
    public const long SlowMs = 100;

    /// <summary>Ab dieser Dauer bekommt jeder Takt seine Zeile.</summary>
    public const long AlwaysMs = 1_000;

    /// <summary>Sonst höchstens eine Zeile je dieser Zeit.</summary>
    public const long IntervalMs = 60_000;

    private long? _last;

    public bool ShouldLog(long elapsedMs, long nowMs)
    {
        if (elapsedMs <= SlowMs) return false;
        if (elapsedMs < AlwaysMs && _last is { } last && nowMs - last < IntervalMs) return false;
        _last = nowMs;
        return true;
    }
}
