// ClaudeWaitTracker.cs – Wartephase der Läufe automatischer Aufgaben, solange claude.exe kein Programm ist oder fehlt
// Zweck: Fix „Läufe warten beim Claude-Update“. Reine Entscheidung ohne Protokoll und ohne Dateizugriff: Der
//        Ausführer liest den Zustand (ClaudeProgramFile.TaskState) einmal, gibt ihn hierher und schreibt die zurückgegebene
//        Protokollzeile selbst. Gemessen wird monoton (TimeProvider.GetTimestamp), nicht mit der Wanduhr.
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.Launch;

/// <summary>Wartephase der Läufe bei fehlendem oder ersetztem claude.exe (Regeln im Kopf der Datei).</summary>
public sealed class ClaudeWaitTracker(TimeProvider time)
{
    /// <summary>Längster Abstand zweier Beobachtungen, über den „fehlt“ als dieselbe Zeit gilt (Takt des Ausführers: 2 s).</summary>
    public static readonly TimeSpan MissingGap = TimeSpan.FromMinutes(1);

    /// <summary>Schlusszeile einer Wartephase.</summary>
    public const string EndLine = "Aufgaben: claude.exe ist wieder da; wartende Läufe starten.";

    /// <summary>Zeile bei Erreichen der Grenze für „fehlt“.</summary>
    public const string LimitLine = "Aufgaben: claude.exe fehlt seit 10 min; fällige Läufe starten trotzdem.";

    /// <summary>Entscheidung: <paramref name="Wait"/> = warten (bei <see cref="ShouldRequeue"/>: zurückstellen);
    /// <paramref name="LogLine"/> = Protokollzeile (Stufe Info), die der Aufrufer schreibt, oder null.</summary>
    public readonly record struct Decision(bool Wait, string? LogLine);

    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));
    private bool _waiting;
    private long? _missingStart;   // Zeitstempel des ersten „fehlt“ der laufenden Zählung
    private long? _lastMissing;    // Zeitstempel der letzten Beobachtung in der Zählung

    /// <summary>Läuft gerade eine Wartephase?</summary>
    public bool Waiting => _waiting;

    /// <summary>Entscheidung für einen Takt mit fälligem Lauf (<paramref name="state"/> aus
    /// <see cref="ClaudeProgramFile.TaskState"/>, null = nicht geprüft).</summary>
    public Decision Observe(ClaudeProgramState? state)
    {
        switch (state)
        {
            case null or ClaudeProgramState.Program:
                return End();
            case ClaudeProgramState.NotAProgram:
                _missingStart = _lastMissing = null;
                return Enter(ClaudeProgramFile.LogText);
            case ClaudeProgramState.Missing:
                return CountMissing();
            default:   // Unknown
                if (!_waiting) return new Decision(false, null);
                return _missingStart is null ? new Decision(true, null) : CountMissing();
        }
    }

    /// <summary>Nach Windows-Fehler 2/3 beim Start: Lauf zurückstellen (<see cref="Decision.Wait"/>)? Beginnt dabei eine Phase,
    /// trägt die Entscheidung die Eintrittszeile.</summary>
    public Decision ShouldRequeue(ClaudeProgramState? state) => state switch
    {
        null or ClaudeProgramState.Program => End(),
        ClaudeProgramState.NotAProgram => Observe(state),
        _ => CountMissing(),   // Missing, Unknown
    };

    /// <summary>Setzt Phase und Zählung zurück (ohne Zeile).</summary>
    public void Reset()
    {
        _waiting = false;
        _missingStart = _lastMissing = null;
    }

    private Decision End()
    {
        _missingStart = _lastMissing = null;
        if (!_waiting) return new Decision(false, null);
        _waiting = false;
        return new Decision(false, EndLine);
    }

    private Decision Enter(string reason)
    {
        if (_waiting) return new Decision(true, null);
        _waiting = true;
        return new Decision(true, $"Aufgaben: {reason}; fällige Läufe warten.");
    }

    private Decision CountMissing()
    {
        var now = _time.GetTimestamp();
        if (_missingStart is null || (_lastMissing is { } last && _time.GetElapsedTime(last, now) > MissingGap))
            _missingStart = now;
        _lastMissing = now;
        if (_time.GetElapsedTime(_missingStart.Value, now) < ClaudeProgramFile.MissingWaitLimit)
            return Enter(ClaudeProgramFile.MissingLogText);
        if (!_waiting) return new Decision(false, null);
        _waiting = false;
        return new Decision(false, LimitLine);
    }
}
