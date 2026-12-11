// SessionSwitchMachine.cs – Zustandsautomat der Wechsel-Automatik
// Zweck: Entscheidet allein aus Einstellungen und Eingaben (SessionSwitchInputs, nur dort die Uhr), wann das Cockpit nach einer
//        gültigen Fertig-Marke /clear und den Folge-Prompt sendet. Ergebnis jedes Aufrufs sind Effekte: Läufe an die Seite
//        (precheck | clear | prompt | stop), Protokollzeilen, ein Hinweis. Nicht thread-sicher (nur UI-Thread), keine Uhr, kein
//        Dateizugriff.
// Stand: 2026-12-10
namespace ClaudeCockpit.Core.SessionSwitch;

/// <summary>Zustände; Codes an der Bridge: off, unavailable, waiting-report, waiting, countdown, switching, paused.</summary>
public enum SessionSwitchState { Off, Unavailable, WaitingReport, Waiting, Countdown, Switching, Paused }

public enum SessionSwitchAction { Now, Cancel, Resume }

/// <param name="Kind"><c>precheck</c> | <c>clear</c> | <c>prompt</c> | <c>stop</c>.</param>
public sealed record SessionSwitchRun(long Id, string Kind, string? Text, int? SettleMs);

/// <param name="Kind"><c>switched</c> | <c>paused</c>.</param>
public sealed record SessionSwitchNotice(string Kind, string? Code, int? Count, int? Max, int? Percent, int? Step, bool Toast);

public sealed record SessionSwitchEffects(IReadOnlyList<SessionSwitchRun> Runs, IReadOnlyList<string> Log, SessionSwitchNotice? Notice)
{
    public static SessionSwitchEffects None { get; } = new([], [], null);
}

public sealed record SessionSwitchView(long Version, SessionSwitchState State, IReadOnlyList<SessionSwitchReason> Reasons, int? Step,
    long? RunId, int Count, int MaxInRow, DateTimeOffset? CountdownEndsAt, IReadOnlyList<SessionSwitchReason> NowReasons, string Report,
    double? Percent, string? PauseCode, int? PauseStep);

public sealed class SessionSwitchMachine
{
    public const int SettleMs = 1000;
    public static readonly TimeSpan ClearEchoLimit = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SessionStartLimit = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan PromptLineLimit = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan PromptEchoLimit = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SubmitLimit = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan PageGrace = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PrecheckInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan OwnPromptWindow = TimeSpan.FromSeconds(60);

    /// <summary>Meldecodes der Seite ohne Taste (Vorprüfung): der Automat wartet mit diesem Grund.</summary>
    private static readonly HashSet<string> PageCodes = new(StringComparer.Ordinal)
    {
        "no-prompt-line", "prompt-not-empty", "menu-open", "user-typing", "other-sequence", "page-hidden", "page-slow",
    };

    private sealed class Fx
    {
        public List<SessionSwitchRun> Runs { get; } = [];
        public List<string> Log { get; } = [];
        public SessionSwitchNotice? Notice { get; set; }
        public SessionSwitchEffects ToEffects() => new(Runs, Log, Notice);
    }

    private SessionSwitchSettings _s;
    private bool _configured;
    private long _nextId = 1;
    private long _version;
    private string _viewKey = "";

    // Ansicht
    private SessionSwitchState _state;
    private IReadOnlyList<SessionSwitchReason> _reasons = [];
    private IReadOnlyList<SessionSwitchReason> _nowReasons = [];
    private string _report = "none";
    private double? _percent;
    private DateTimeOffset? _countdownEnds;
    private string? _pauseCode;
    private int? _pauseStep;
    private int _count;                          // Zähler automatischer Wechsel in Folge

    // Vorprüfung
    private long _precheckId;                 // 0 = keine offen
    private DateTimeOffset _precheckSentAt;
    private DateTimeOffset? _lastPrecheckAt;
    private string? _pageReason;

    // Protokoll nur bei Änderung
    private string? _markLoggedKey;
    private string _reasonsLoggedKey = "";

    // Scan
    private DateTimeOffset? _lastScanAt;
    private DateTimeOffset? _lastScanStop;

    // Hinweis: Eine Marke gilt erst, wenn sie nach dieser Zeit geändert wurde.
    private DateTimeOffset? _markFloor;

    // Wechsel (switching)
    private DateTimeOffset? _lastAutoSwitchAt;   // Zeit des letzten automatischen Wechsels
    private long _runId;                         // laufender Lauf clear/prompt in switching, sonst 0
    private string? _runKind;                    // clear | prompt
    private int _step;                           // Schritt 1–5 in switching
    private DateTimeOffset _switchStartAt;       // Senden des Laufs clear
    private DateTimeOffset _runSentAt;           // Senden des laufenden Laufs
    private DateTimeOffset _stepAt;
    private bool _runReported;                   // der laufende Lauf hat sent gemeldet
    private string? _oldSession;                 // Hauptsitzung vor /clear
    private string? _newSession;                 // Hauptsitzung nach /clear
    private double? _percentBefore;              // Kontext vor dem Wechsel (nur Protokoll)
    private DateTimeOffset? _promptRunSentAt;    // Senden des Laufs prompt dieses Wechsels
    private string? _ownPromptHash;              // Prüfsumme des gesendeten Folge-Prompts
    private DateTimeOffset? _ownPromptSentAt;    // Zeit, zu der er gesendet wurde
    private string? _autoSessionId;              // automatisch begonnene Sitzung
    private DateTimeOffset _autoSubmitAt;        // Zeit des Folge-Prompts dieser Sitzung
    private bool _manualRun;                     // laufender Wechsel kam von „Jetzt wechseln“

    // Beobachtung der Hauptsitzung
    private bool _knownInit;
    private string? _knownMain;
    private DateTimeOffset _seenPromptAt = DateTimeOffset.MinValue;
    private DateTimeOffset? _knownCompactAt;

    public SessionSwitchMachine(SessionSwitchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _s = settings;
        _state = settings.Auto ? SessionSwitchState.WaitingReport : SessionSwitchState.Off;
    }

    public SessionSwitchView View { get; private set; } =
        new(0, SessionSwitchState.Off, [], null, null, 0, 0, null, [], "none", null, null, null);

    // ---------- Eingänge ----------

    public SessionSwitchEffects Configure(SessionSwitchSettings settings, SessionSwitchInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(inputs);
        var fx = new Fx();
        var changed = !_configured || settings.Auto != _s.Auto || settings.OwnRoutine != _s.OwnRoutine;
        _s = settings;
        _configured = true;
        if (changed) fx.Log.Add(SessionSwitchLog.Configured(settings.Auto, settings.OwnRoutine));
        // läuft switching und fällt „auto“ oder der Lader, endet der Lauf mit stop (SwitchingTick); nie ein neuer Lauf (allowRun false)
        Evaluate(inputs, fx, allowRun: false);
        return Finish(fx);
    }

    public SessionSwitchEffects Tick(SessionSwitchInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var fx = new Fx();
        Evaluate(inputs, fx, allowRun: true);
        return Finish(fx);
    }

    public SessionSwitchEffects OnReport(long runId, string result, SessionSwitchInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var fx = new Fx();
        if (_precheckId != 0 && runId == _precheckId)
        {
            _precheckId = 0;
            OnPrecheckResult(result ?? "", inputs, fx);
        }
        else if (_runId != 0 && runId == _runId && _state == SessionSwitchState.Switching)
        {
            OnSwitchingReport(result ?? "", inputs, fx);
        }
        else
        {
            fx.Log.Add(SessionSwitchLog.StaleReport(runId));
        }
        return Finish(fx);
    }

    public SessionSwitchEffects OnAction(SessionSwitchAction action, SessionSwitchInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var fx = new Fx();
        switch (action)
        {
            case SessionSwitchAction.Cancel:
                if (_state == SessionSwitchState.Countdown)
                {
                    fx.Log.Add(SessionSwitchLog.Cancelled("cancelled"));
                    EnterPause("cancelled", null, toast: false, fx);
                }
                break;
            case SessionSwitchAction.Resume:
                if (_state == SessionSwitchState.Paused)
                {
                    _count = 0;
                    _pauseCode = null;
                    _pauseStep = null;
                    _manualRun = false;
                    _autoSessionId = null;
                    _markFloor = inputs.Now;
                    _state = _s.Auto ? SessionSwitchState.WaitingReport : SessionSwitchState.Off;
                    Evaluate(inputs, fx, allowRun: false);
                }
                break;
            case SessionSwitchAction.Now:
                OnActionNow(inputs, fx);
                break;
        }
        return Finish(fx);
    }

    /// <summary>Ob der Host jetzt den Ordner prüfen soll: neuer Stop der Hauptsitzung seit der letzten Prüfung (nie bei
    /// „aus“ ohne Popup), sonst alle <see cref="ScanInterval"/> in waiting und countdown oder bei offenem Popup.</summary>
    public bool ScanDue(DateTimeOffset now, bool popupOpen, DateTimeOffset? lastStopAt)
    {
        if (_state == SessionSwitchState.Off && !popupOpen) return false;
        var due = false;
        if (lastStopAt is { } stop && stop != _lastScanStop)
        {
            _lastScanStop = stop;
            due = true;
        }
        if (!due && (popupOpen || _state is SessionSwitchState.Waiting or SessionSwitchState.Countdown))
            due = _lastScanAt is not { } last || now - last >= ScanInterval;
        if (due) _lastScanAt = now;
        return due;
    }

    // ---------- Kern ----------

    private SessionSwitchEffects Finish(Fx fx)
    {
        PublishView();
        return fx.ToEffects();
    }

    /// <summary>Die Marke, wie sie für den Automaten gilt: eine Marke, die nicht neuer ist als das letzte Rücksetzen, zählt nicht.</summary>
    private MarkState EffectiveMark(MarkState raw) =>
        _markFloor is { } floor && raw.Report == "marked" && raw.Modified is { } m && m <= floor ? new MarkState("none", raw.Modified) : raw;

    private void Evaluate(SessionSwitchInputs i, Fx fx, bool allowRun)
    {
        if (_state != SessionSwitchState.Switching) Observe(i, fx);

        var rawMark = SessionSwitchLocks.Mark(i);
        var avail = SessionSwitchLocks.Availability(i, _s);
        var mark = EffectiveMark(rawMark);
        var core = SessionSwitchLocks.Core(i, _s, mark);
        _report = mark.Report;
        _percent = i.UsedPercent;
        // „Jetzt wechseln“ (Knopf): Gründe unabhängig von Automatik, Zähler, Abstand und Fortsetzen
        _nowReasons = [.. avail, .. SessionSwitchLocks.Core(i, _s, rawMark)];

        if (_state == SessionSwitchState.Switching)
        {
            if (SwitchingTick(i, fx)) return;
            Evaluate(i, fx, allowRun: false);   // der Wechsel ist beendet (Erfolg, Pause, Abbruch): neuer Zustand ohne neuen Lauf
            return;
        }

        if (!_s.Auto && !(_state == SessionSwitchState.Paused && _manualRun))
        {
            GoTo(SessionSwitchState.Off, [], fx);
            _pauseCode = null;
            _pauseStep = null;
            _manualRun = false;
            return;
        }
        if (_state == SessionSwitchState.Paused)
        {
            _reasons = [];
            return;
        }
        if (avail.Count > 0)
        {
            GoTo(SessionSwitchState.Unavailable, avail, fx);
            return;
        }

        LoopCheck(i, fx);   // Kreislauf: erster Stop der automatisch begonnenen Sitzung, unabhängig von der Marke
        if (_state == SessionSwitchState.Paused) return;

        if (mark.Report != "marked")
        {
            _markLoggedKey = null;
            GoTo(SessionSwitchState.WaitingReport, core, fx);
            return;
        }
        var markKey = i.MainSessionId + "|" + mark.Modified?.UtcTicks;
        if (_markLoggedKey != markKey)
        {
            _markLoggedKey = markKey;
            fx.Log.Add(SessionSwitchLog.MarkValid(i.MainSessionId ?? ""));
        }

        // der Zähler gilt vor allen Gründen
        if (_count >= _s.MaxInRow)
        {
            EnterPause("max-in-row", null, toast: true, fx, count: _count, max: _s.MaxInRow);
            return;
        }

        var reasons = new List<SessionSwitchReason>(core);
        if (_lastAutoSwitchAt is { } last && i.Now < last.AddMinutes(_s.MinMinutes))
            reasons.Add(new SessionSwitchReason("interval", null, last.AddMinutes(_s.MinMinutes)));
        if (reasons.Count > 0)
        {
            _pageReason = null;
            GoTo(SessionSwitchState.Waiting, reasons, fx);
            return;
        }

        if (_state == SessionSwitchState.Countdown)
        {
            if (allowRun && _countdownEnds is { } ends && i.Now >= ends) BeginClear(i, fx, manual: false);
            return;
        }

        GoTo(SessionSwitchState.Waiting, _pageReason is null ? [] : [new SessionSwitchReason(_pageReason)], fx);
        if (allowRun) SendPrecheckIfDue(i, fx);
    }

    /// <summary>Takt der Vorprüfung: höchstens eine je <see cref="PrecheckInterval"/>; eine offene gilt nach Intervall + Schonfrist als
    /// verloren, danach geht die nächste hinaus.</summary>
    private void SendPrecheckIfDue(SessionSwitchInputs i, Fx fx)
    {
        if (_precheckId != 0)
        {
            if (i.Now - _precheckSentAt < PrecheckInterval + PageGrace) return;
            fx.Log.Add("Sitzungswechsel: Vorprüfung ohne Antwort, nächste folgt"); // de: Protokoll
            _precheckId = 0;
        }
        if (_lastPrecheckAt is { } last && i.Now - last < PrecheckInterval) return;
        _precheckId = _nextId++;
        _precheckSentAt = i.Now;
        _lastPrecheckAt = i.Now;
        fx.Runs.Add(new SessionSwitchRun(_precheckId, "precheck", null, null));
    }

    private void OnPrecheckResult(string result, SessionSwitchInputs i, Fx fx)
    {
        if (result == "ok")
        {
            _pageReason = null;
            Evaluate(i, fx, allowRun: false);
            if (_state == SessionSwitchState.Waiting && _reasons.Count == 0) StartCountdown(i, fx);
            return;
        }
        if (PageCodes.Contains(result))
        {
            _pageReason = result;
        }
        else
        {
            _pageReason = null;
            var shown = result.Length is > 0 and <= 40 && result.All(c => char.IsAsciiLetterLower(c) || c == '-') ? result : "?";
            fx.Log.Add($"Sitzungswechsel: Vorprüfung mit unerwartetem Ergebnis ({shown})"); // de: Protokoll
        }
        Evaluate(i, fx, allowRun: false);
    }

    private void StartCountdown(SessionSwitchInputs i, Fx fx)
    {
        _countdownEnds = i.Now.AddSeconds(_s.CountdownSeconds);
        _state = SessionSwitchState.Countdown;
        _reasons = [];
        _reasonsLoggedKey = "";
        fx.Log.Add(SessionSwitchLog.Countdown(_s.CountdownSeconds));
        if (_s.CountdownSeconds <= 0) BeginClear(i, fx, manual: false);
    }

    private void GoTo(SessionSwitchState state, IReadOnlyList<SessionSwitchReason> reasons, Fx fx)
    {
        if (state != SessionSwitchState.Waiting && state != SessionSwitchState.Countdown) _pageReason = null;
        if (state != SessionSwitchState.Waiting) _precheckId = 0;
        if (state != SessionSwitchState.Countdown) _countdownEnds = null;
        _state = state;
        _reasons = reasons;
        var key = state == SessionSwitchState.Waiting && reasons.Count > 0 ? string.Join(",", reasons.Select(r => r.Code + r.Count + r.Until?.UtcTicks)) : "";
        if (key != _reasonsLoggedKey)
        {
            _reasonsLoggedKey = key;
            if (key.Length > 0) fx.Log.Add(SessionSwitchLog.Waiting(reasons));
        }
    }

    private void EnterPause(string code, int? step, bool toast, Fx fx, int? count = null, int? max = null, int? percent = null)
    {
        _state = SessionSwitchState.Paused;
        _pauseCode = code;
        _pauseStep = step;
        _reasons = [];
        _precheckId = 0;
        _countdownEnds = null;
        _pageReason = null;
        _reasonsLoggedKey = "";
        if (code != "cancelled") fx.Log.Add(SessionSwitchLog.Paused(code, step));
        fx.Notice = new SessionSwitchNotice("paused", code, count, max, percent, step, toast && _s.Notify);
    }

    private void PublishView()
    {
        var step = _state == SessionSwitchState.Switching ? _step : (int?)null;
        long? runId = _state == SessionSwitchState.Switching && _runId != 0 ? _runId : null;
        var key = string.Join("|", _state, string.Join(",", _reasons.Select(r => r.Code + ":" + r.Count + ":" + r.Until?.UtcTicks)), step,
            runId, _count, _s.MaxInRow, _countdownEnds?.UtcTicks,
            string.Join(",", _nowReasons.Select(r => r.Code + ":" + r.Count + ":" + r.Until?.UtcTicks)), _report, _percent, _pauseCode, _pauseStep);
        if (key == _viewKey) return;
        _viewKey = key;
        _version++;
        View = new SessionSwitchView(_version, _state, _reasons, step, runId, _count, _s.MaxInRow, _countdownEnds, _nowReasons, _report,
            _percent, _pauseCode, _pauseStep);
    }

    // ---------- Beobachtung der Hauptsitzung (außerhalb von switching) ----------

    /// <summary>Merkt die Hauptsitzung, den letzten Prompt und die letzte Verdichtung als Basis (kein Ereignis).</summary>
    private void Rebase(SessionSwitchInputs i)
    {
        _knownInit = true;
        if (i.MainSessionId is { } main) _knownMain = main;
        if (i.Facts.LastPrompt is { } p && p.At > _seenPromptAt) _seenPromptAt = p.At;
        _knownCompactAt = i.Facts.LastCompact?.At;
    }

    private void Observe(SessionSwitchInputs i, Fx fx)
    {
        if (i.MainSessionId is not { } main) return;
        if (!_knownInit || _knownMain is null)
        {
            Rebase(i);
            return;
        }
        if (main != _knownMain)
        {
            Rebase(i);
            _markFloor = i.Now;
            _autoSessionId = null;
            return;
        }
        if (i.Facts.LastCompact is { } c && c.SessionId == main && (_knownCompactAt is null || c.At > _knownCompactAt))
        {
            _knownCompactAt = c.At;
            _markFloor = i.Now;
        }
        if (i.Facts.LastPrompt is { } p && p.SessionId == main && p.At > _seenPromptAt)
        {
            _seenPromptAt = p.At;
            if (_markFloor is { } floor && p.At <= floor) return;  // älter als das letzte Rücksetzen: kann nichts Neues sein
            if (p.IsTaskNotification || p.IsCronPrompt) return;
            if (IsOwnLatePrompt(p)) return;                       // der eigene Folge-Prompt, später als erwartet
            OwnerInput(i, fx);
        }
    }

    private bool IsOwnLatePrompt(PromptFact p) =>
        _ownPromptHash is not null && p.TextHash == _ownPromptHash && _ownPromptSentAt is { } sent && p.At >= sent && p.At - sent <= OwnPromptWindow;

    /// <summary>Zähler 0, Pause aufgehoben, eine ältere Marke gilt nicht mehr.</summary>
    private void OwnerInput(SessionSwitchInputs i, Fx fx)
    {
        var hadState = _count > 0 || _state == SessionSwitchState.Paused;
        _count = 0;
        _markFloor = i.Now;
        _autoSessionId = null;
        if (_state == SessionSwitchState.Paused)
        {
            _pauseCode = null;
            _pauseStep = null;
            _manualRun = false;
            _state = _s.Auto ? SessionSwitchState.WaitingReport : SessionSwitchState.Off;
        }
        if (hadState) fx.Log.Add("Sitzungswechsel: Eingabe des Nutzers erkannt, Zähler zurückgesetzt"); // de: Protokoll
    }

    /// <summary>Kreislauf: Der erste Stop der automatisch begonnenen Sitzung mit einem Prozentwert ≥ <c>reportPercent</c>
    /// pausiert; ohne Wert keine Prüfung, spätestens bis zum nächsten Prompt dieser Sitzung.</summary>
    private void LoopCheck(SessionSwitchInputs i, Fx fx)
    {
        if (_autoSessionId is not { } sid || sid != i.MainSessionId) return;
        if (i.Facts.LastStop is { } stop && stop.SessionId == sid && stop.At > _autoSubmitAt && i.UsedPercent is { } percent)
        {
            _autoSessionId = null;
            if (percent >= _s.ReportPercent)
                EnterPause("loop", null, toast: true, fx, percent: (int)Math.Round(percent, MidpointRounding.AwayFromZero));
            return;
        }
        if (i.Facts.LastPrompt is { } prompt && prompt.SessionId == sid && prompt.At > _autoSubmitAt) _autoSessionId = null;
    }


    private void BeginClear(SessionSwitchInputs i, Fx fx, bool manual)
    {
        if (!manual && !_s.Auto) return;
        var raw = SessionSwitchLocks.Mark(i);
        var mark = manual ? raw : EffectiveMark(raw);
        if (SessionSwitchLocks.Availability(i, _s).Count > 0 || SessionSwitchLocks.Core(i, _s, mark).Count > 0) return;
        if (!_knownInit) Rebase(i);

        _manualRun = manual;
        _oldSession = i.MainSessionId;
        _newSession = null;
        _percentBefore = i.UsedPercent;
        _switchStartAt = i.Now;
        _promptRunSentAt = null;
        _runKind = "clear";
        _runId = _nextId++;
        _runSentAt = i.Now;
        _stepAt = i.Now;
        _runReported = false;
        _step = 1;
        _pauseCode = null;
        _pauseStep = null;
        GoTo(SessionSwitchState.Switching, [], fx);
        fx.Runs.Add(new SessionSwitchRun(_runId, "clear", null, null));
    }

    /// <summary>„Jetzt wechseln“: alle Sperren außer Zähler, Abstand und Ankündigung; auch bei ausgeschalteter Automatik.
    /// Während switching ohne Wirkung.</summary>
    private void OnActionNow(SessionSwitchInputs i, Fx fx)
    {
        if (_state == SessionSwitchState.Switching) return;
        var avail = SessionSwitchLocks.Availability(i, _s);
        var core = SessionSwitchLocks.Core(i, _s, SessionSwitchLocks.Mark(i));
        _nowReasons = [.. avail, .. core];
        if (_nowReasons.Count > 0) return;
        BeginClear(i, fx, manual: true);
    }

    /// <summary>Takt in switching. Liefert true, solange der Wechsel weiterläuft; sonst ist der Zustand neu gesetzt (stop ist gesendet).</summary>
    private bool SwitchingTick(SessionSwitchInputs i, Fx fx)
    {
        if (!i.HooksOk || !i.ClaudeRunning || i.MainSessionId is null || !_s.HasLoader || (!_s.Auto && !_manualRun))
        {
            AbortRun(i, fx);
            return false;
        }
        if (CheckPrompt(i, fx)) return false;
        switch (_step)
        {
            case 1:
                if (i.Now - _runSentAt >= ClearEchoLimit + PageGrace) FailRun("failed-internal", 1, fx, i);
                break;
            case 2:
                if (CheckSessionStart(i, fx)) break;
                if (i.Now - _stepAt >= SessionStartLimit) FailRun("failed-no-session-start", 2, fx, i);
                break;
            case 3:
                if (i.Now - _runSentAt >= PromptLineLimit + PromptEchoLimit + PageGrace) FailRun("failed-internal", 3, fx, i);
                break;
            case 5:
                if (i.Now - _stepAt >= SubmitLimit) FailRun("failed-no-submit", 5, fx, i);
                break;
        }
        return _state == SessionSwitchState.Switching;
    }

    /// <summary>Meldung der Seite zum laufenden Lauf. Nach <c>sent</c> gilt nur noch <c>input</c>.</summary>
    private void OnSwitchingReport(string result, SessionSwitchInputs i, Fx fx)
    {
        if (_runReported)
        {
            if (result == "input") FailRun("input", _step, fx, i, toast: false);
            else fx.Log.Add(SessionSwitchLog.StaleReport(_runId));
            return;
        }
        if (_runKind == "clear")
        {
            switch (result)
            {
                case "sent":
                    _runReported = true;
                    _step = 2;
                    fx.Log.Add(SessionSwitchLog.Step(1, i.Now - _runSentAt));
                    _stepAt = i.Now;
                    CheckSessionStart(i, fx);   // der SessionStart kann vor der Meldung eingetroffen sein
                    break;
                case "input":
                    FailRun("input", 1, fx, i, toast: false);
                    break;
                case "failed-clear-echo":
                case "failed-dialog":
                case "failed-keys":
                case "failed-internal":
                    FailRun(result, 1, fx, i);
                    break;
                default:
                    if (PageCodes.Contains(result)) BackToWaiting(result, i, fx);   // Vorprüfung der Seite gescheitert, keine Taste
                    else FailRun("failed-internal", 1, fx, i);
                    break;
            }
            return;
        }
        switch (result)   // Lauf prompt: keine Codes der Vorprüfung
        {
            case "sent":
                _runReported = true;
                _step = 5;
                fx.Log.Add(SessionSwitchLog.Step(4, i.Now - _runSentAt));
                _stepAt = i.Now;
                if (CheckPrompt(i, fx)) Evaluate(i, fx, allowRun: false);   // der Prompt kann vor der Meldung eingetroffen sein
                break;
            case "input":
                FailRun("input", 3, fx, i, toast: false);
                break;
            case "failed-no-prompt-line":
            case "failed-dialog":
            case "failed-keys":
            case "failed-internal":
                FailRun(result, 3, fx, i);
                break;
            case "failed-prompt-echo":
                FailRun(result, 4, fx, i);
                break;
            default:
                FailRun("failed-internal", 3, fx, i);
                break;
        }
    }

    /// <summary>neue Hauptsitzung nach <c>SessionStart</c> <c>clear</c>, seit dem Senden des Laufs clear. Dann der Lauf prompt.</summary>
    private bool CheckSessionStart(SessionSwitchInputs i, Fx fx)
    {
        if (!_runReported || _runKind != "clear") return false;
        if (i.Facts.LastSessionStart is not { } st || st.Source != "clear" || st.SessionId != i.MainSessionId || st.SessionId == _oldSession
            || st.At < _switchStartAt) return false;

        fx.Log.Add(SessionSwitchLog.Step(2, i.Now - _stepAt));
        var text = _s.Prompt;
        if (string.IsNullOrWhiteSpace(text))
        {
            FailRun("failed-internal", 2, fx, i);
            return true;
        }
        _newSession = st.SessionId;
        _runKind = "prompt";
        _runId = _nextId++;   // der Lauf clear ist mit sent beendet; der neue ersetzt ihn auf der Seite ohne Taste
        _runSentAt = i.Now;
        _promptRunSentAt = i.Now;
        _runReported = false;
        _step = 3;
        _ownPromptHash = SessionSwitchHookFacts.PromptHash(text);   // aus dem gesendeten Text, nicht aus späteren Einstellungen
        _ownPromptSentAt = i.Now;
        fx.Runs.Add(new SessionSwitchRun(_runId, "prompt", text, SettleMs));
        return true;
    }

    private bool CheckPrompt(SessionSwitchInputs i, Fx fx)
    {
        if (i.Facts.LastPrompt is not { } p || p.SessionId != i.MainSessionId || p.At < _switchStartAt) return false;
        if (p.IsTaskNotification || p.IsCronPrompt) return false;
        var own = _promptRunSentAt is { } sent && p.At >= sent && p.TextHash == _ownPromptHash;
        if (own)
        {
            if (_step != 5) return false;
            Succeed(i, fx, p);
            return true;
        }
        if (_runId != 0) fx.Runs.Add(new SessionSwitchRun(_runId, "stop", null, null));
        LeaveSwitching(i);
        _manualRun = false;
        _count = 0;
        _markFloor = i.Now;
        _autoSessionId = null;
        _seenPromptAt = p.At;
        _state = SessionSwitchState.WaitingReport;
        fx.Log.Add("Sitzungswechsel: Eingabe des Nutzers während des Wechsels, Lauf beendet"); // de: Protokoll
        return true;
    }

    /// <summary>Erfolg: der eigene Folge-Prompt wurde abgeschickt.</summary>
    private void Succeed(SessionSwitchInputs i, Fx fx, PromptFact p)
    {
        var manual = _manualRun;
        fx.Log.Add(SessionSwitchLog.Step(5, i.Now - _stepAt));
        var total = i.Now - _switchStartAt;
        if (manual)
        {
            _count = 0;
            _lastAutoSwitchAt = null;
            _autoSessionId = null;
            fx.Log.Add(SessionSwitchLog.Finished(total, 0, _s.MaxInRow, _percentBefore));
            fx.Notice = new SessionSwitchNotice("switched", null, null, null, null, null, false);
        }
        else
        {
            _count++;
            _lastAutoSwitchAt = i.Now;
            _autoSessionId = _newSession;
            _autoSubmitAt = p.At;
            fx.Log.Add(SessionSwitchLog.Finished(total, _count, _s.MaxInRow, _percentBefore));
            fx.Notice = new SessionSwitchNotice("switched", null, _count, _s.MaxInRow, null, null, false);
        }
        LeaveSwitching(i);
        _seenPromptAt = p.At;
        _manualRun = false;
        _state = SessionSwitchState.WaitingReport;
    }

    /// <summary>Der Lauf endet ohne Taste und ohne Pause: zurück nach waiting.</summary>
    private void BackToWaiting(string code, SessionSwitchInputs i, Fx fx)
    {
        LeaveSwitching(i);
        var manualOff = !_s.Auto;
        _manualRun = false;
        if (manualOff)
        {
            _state = SessionSwitchState.Off;
            _reasons = [];
            _nowReasons = [.. _nowReasons, new SessionSwitchReason(code)];
            return;
        }
        _state = SessionSwitchState.Waiting;
        _pageReason = code;
        Evaluate(i, fx, allowRun: false);
    }

    /// <summary>Fehlschlag oder Eingabe: <c>stop</c> an die Seite (keine Taste mehr), Pause mit Code und Schritt. Toast nur bei Fehlschlägen.</summary>
    private void FailRun(string code, int step, Fx fx, SessionSwitchInputs i, bool toast = true)
    {
        if (_runId != 0) fx.Runs.Add(new SessionSwitchRun(_runId, "stop", null, null));
        LeaveSwitching(i);
        EnterPause(code, step, toast, fx);
    }

    private void AbortRun(SessionSwitchInputs i, Fx fx)
    {
        if (_runId != 0) fx.Runs.Add(new SessionSwitchRun(_runId, "stop", null, null));
        LeaveSwitching(i);
        _manualRun = false;
        _markFloor = i.Now;
        _state = SessionSwitchState.WaitingReport;
        fx.Log.Add("Sitzungswechsel: Lauf beendet, eine Voraussetzung ist entfallen"); // de: Protokoll
    }

    private void LeaveSwitching(SessionSwitchInputs i)
    {
        _runId = 0;
        _runKind = null;
        _step = 0;
        _runReported = false;
        _reasons = [];
        Rebase(i);
    }
}
