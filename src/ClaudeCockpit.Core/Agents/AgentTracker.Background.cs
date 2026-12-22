// AgentTracker.Background.cs – Hintergrund-Sitzungen im AgentTracker (Claudes Agentenansicht, /bg)
// Stand: 2026-12-22
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>So lange nach einem eigenen <c>SessionEnd</c> <c>prompt_input_exit</c> gilt ein fremdes <c>SessionStart</c>
    /// <c>fork</c> als Verlagerung mit <c>/bg</c>.</summary>
    internal static readonly TimeSpan MoveWindow = TimeSpan.FromSeconds(10);

    /// <summary>Höchstzahl der gemerkten Hintergrund-Sitzungen (auch Reserven und beendete).</summary>
    internal const int MaxBackgroundSessions = 50;

    /// <summary>Präfix des Schlüssels einer Hintergrund-Sitzung ohne gültige Kurzkennung (vor der <c>session_id</c>).</summary>
    private const string BackgroundSessionKeyPrefix = "s:";

    /// <summary>Höchstlänge eines Ereignisnamens, einer <c>source</c> oder eines <c>reason</c> im Protokoll (mit „…“).</summary>
    private const int MaxBackgroundLogField = 40;

    /// <summary>Höchstlänge eines Schlüssels im Protokoll (Kurzkennung bis 64 Zeichen, „s:“ + <c>session_id</c>).</summary>
    private const int MaxBackgroundLogKey = 80;

    private readonly Dictionary<string, BackgroundSession> _background = new(StringComparer.Ordinal);
    /// <summary>Reihenfolge des Anlegens (stabile Sortierung bei gleicher Zeit).</summary>
    private long _backgroundOrder;
    /// <summary>Zeit des letzten eigenen <c>SessionEnd</c> der Hauptsitzung mit <c>prompt_input_exit</c>; null nach
    /// einem anderen Grund, nach einer erkannten Verlagerung und nach <see cref="ClaudeStarted"/>.</summary>
    private DateTimeOffset? _promptInputExitAt;
    /// <summary>Kurzkennung, unter der die Hauptsitzung nach <c>/bg</c> weiterläuft; null bis dahin, nach
    /// <see cref="ClaudeStarted"/> und nachdem diese Sitzung endete oder aus der Liste fiel.</summary>
    private string? _movedTo;

    // ------------------------------------------------------------------ Öffentlich

    /// <summary>Hintergrund-Sitzungen für den Dialog beim Schließen: sichtbar (keine
    /// Reserve), nicht beendet, nach <c>Since</c>.</summary>
    public IReadOnlyList<BackgroundCandidate> BackgroundCandidates()
    {
        lock (_gate)
        {
            return VisibleBackground()
                .Select(s => new BackgroundCandidate(s.Key, s.JobId, s.SessionId, s.ProcessId, s.State))
                .ToList();
        }
    }

    /// <summary>
    /// Claude startet im Cockpit (jeder Start, auch „Neu starten“; <c>HookSession.ClaudeStarted</c>): Die Verlagerung nach
    /// <c>/bg</c> (<see cref="BackgroundSnapshotDto.MovedTo"/>) und der Merker <c>prompt_input_exit</c> gelten nicht mehr.
    /// Ultracode gilt nur je Prozess und ist wieder unbekannt. <see cref="Version"/> steigt nur, wenn <c>MovedTo</c> oder
    /// Ultracode gesetzt war. Thread-sicher.
    /// </summary>
    public void ClaudeStarted()
    {
        lock (_gate)
        {
            _promptInputExitAt = null;
            if (_movedTo is null && _sessionUltracode is null) return;
            _movedTo = null;
            _sessionUltracode = null;
            _version++;
        }
    }

    // ------------------------------------------------------------------ Aus Apply, Snapshot, Attention, OnSessionEnd

    /// <summary>Ein fremdes Ereignis (Regeln im Kopf der Datei); aus <see cref="Apply"/> unter <see cref="_gate"/>.</summary>
    private void ApplyBackground(HookEvent e, DateTimeOffset now)
    {
        var origin = e.Origin;
        var sessionId = NullIfEmpty(e.SessionId);
        var key = origin.JobId ?? (sessionId is null ? null : BackgroundSessionKeyPrefix + sessionId);
        if (key is null)
        {
            _log($"Hintergrund-Ereignis ohne Kennung verworfen ({LogField(e.EventName)}).");
            return;
        }

        if (!_background.TryGetValue(key, out var session))
        {
            MakeRoomForBackground();
            session = new BackgroundSession(key, origin.JobId, now, ++_backgroundOrder)
            {
                Reserve = e.EventName == "SessionStart" && e.Source == "startup",
            };
            _background[key] = session;
            var source = NullIfEmpty(e.Source) is { } s ? " " + LogField(s) : string.Empty;
            var pid = origin.ProcessId is { } p ? p.ToString(CultureInfo.InvariantCulture) : "unbekannt";
            _log($"Hintergrund-Sitzung gesehen: {LogKey(key)} ({LogField(e.EventName)}{source}, Prozess {pid}).");
        }
        session.LastActivity = now;
        if (sessionId is not null) session.SessionId = sessionId;
        if (origin.ProcessId is { } processId) session.ProcessId = processId;

        switch (e.EventName)
        {
            case "SessionStart":
                session.Ended = false;
                if (e.Source != "compact")
                {
                    session.Busy = false;
                    session.Wait = null;
                }
                if (e.Source == "fork" && origin.JobId is { } job && IsMoveToBackground(now))
                {
                    _movedTo = job;
                    _promptInputExitAt = null;
                    _log($"Sitzung in den Hintergrund verlagert: {job}.");
                }
                break;
            case "UserPromptSubmit":
                session.Reserve = false;
                session.Busy = true;
                session.Wait = null;
                break;
            case "PreToolUse":
                session.Busy = true;
                break;
            case "PostToolUse" or "PostToolUseFailure":
                session.Busy = true;
                session.Wait = null;
                break;
            case "PermissionRequest" when !session.Ended:
                var tool = e.ToolName ?? string.Empty;
                session.Busy = true;
                session.Wait = new BackgroundWait(tool == "AskUserQuestion" ? "question" : "permission", tool,
                                                  AttentionText.Summary(e.ToolName, e.ToolInput), now, ++_waitOrder);
                break;
            case "Notification" when e.NotificationType == "permission_prompt" && !session.Ended:
                session.Wait ??= new BackgroundWait("permission", string.Empty, string.Empty, now, ++_waitOrder);
                break;
            case "Notification" when e.NotificationType == "idle_prompt":
                session.Busy = false;
                session.Wait = null;
                break;
            case "SubagentStart":
                if (NormalizeAgentId(e.AgentId) is { } started) session.Agents.Add(started);
                break;
            case "SubagentStop":
                if (NormalizeAgentId(e.AgentId) is { } stopped) session.Agents.Remove(stopped);
                break;
            case "Stop" or "StopFailure":
                session.Busy = false;
                session.Wait = null;
                break;
            case "SessionEnd":
                session.Ended = true;
                session.Busy = false;
                session.Wait = null;
                session.Agents.Clear();
                ForgetMoveTo(session);   // die verlagerte Sitzung läuft nicht mehr
                var reason = NullIfEmpty(e.Reason) is { } r ? LogField(r) : "ohne Grund";
                _log($"Hintergrund-Sitzung beendet: {LogKey(key)} ({reason}).");
                break;
        }
    }

    private void NoteMainSessionEnd(string? reason, DateTimeOffset now) =>
        _promptInputExitAt = reason == "prompt_input_exit" ? now : null;

    /// <summary>Kam das eigene <c>prompt_input_exit</c> höchstens <see cref="MoveWindow"/> vor <paramref name="now"/>?</summary>
    private bool IsMoveToBackground(DateTimeOffset now) =>
        _promptInputExitAt is { } exit && now >= exit && now - exit <= MoveWindow;

    /// <summary><c>snapshot.background</c>: sichtbare Sitzungen nach <c>Since</c> und <c>MovedTo</c>; ohne beides
    /// <see cref="BackgroundSnapshotDto.Empty"/>.</summary>
    private BackgroundSnapshotDto BackgroundSnapshot()
    {
        var sessions = VisibleBackground().Select(ToBackgroundDto).ToList();
        return sessions.Count == 0 && _movedTo is null ? BackgroundSnapshotDto.Empty : new BackgroundSnapshotDto(sessions, _movedTo);
    }

    /// <summary>Wartende sichtbare Hintergrund-Sitzungen als Zeilen der Warteliste (<see cref="Attention"/>), mit Zeit und
    /// Reihenfolge für die gemeinsame Sortierung mit den eigenen Freigaben.</summary>
    private IEnumerable<(DateTimeOffset Since, long Order, AttentionItem Item)> BackgroundWaitItems()
    {
        foreach (var s in _background.Values)
        {
            if (!s.Visible || s.Wait is not { } w) continue;
            yield return (w.Since, w.Order, new AttentionItem(BackgroundSessionDto.AttentionPrefix + s.Key,
                                                              HostTexts.BackgroundName(s.JobId), w.Kind, w.Tool, w.Summary, w.Since));
        }
    }

    /// <summary>Zahl der wartenden sichtbaren Hintergrund-Sitzungen (<see cref="TrackerSnapshot.WaitingCount"/>).</summary>
    private int BackgroundWaitingCount() => _background.Values.Count(s => s.Visible && s.Wait is not null);

    // ------------------------------------------------------------------ Intern

    /// <summary>Sichtbare Sitzungen (keine Reserve, nicht beendet) nach <c>Since</c>, dann Reihenfolge des Anlegens.</summary>
    private IEnumerable<BackgroundSession> VisibleBackground() =>
        _background.Values.Where(s => s.Visible).OrderBy(s => s.Since).ThenBy(s => s.Order);

    /// <summary>Vor einem neuen Eintrag: Bei <see cref="MaxBackgroundSessions"/> Einträgen fällt der älteste beendete weg,
    /// sonst die älteste unbenutzte Reserve, erst dann der älteste sichtbare Eintrag; war er die
    /// verlagerte Sitzung, gilt <c>MovedTo</c> nicht mehr.</summary>
    private void MakeRoomForBackground()
    {
        if (_background.Count < MaxBackgroundSessions) return;
        var victim = OldestBackground(s => s.Ended) ?? OldestBackground(s => s.Reserve) ?? OldestBackground(_ => true);
        if (victim is null) return;
        _background.Remove(victim.Key);
        ForgetMoveTo(victim);
    }

    /// <summary>Ältester Eintrag (nach <c>Since</c>, dann Reihenfolge des Anlegens), der <paramref name="match"/> erfüllt.</summary>
    private BackgroundSession? OldestBackground(Func<BackgroundSession, bool> match) =>
        _background.Values.Where(match).MinBy(s => (s.Since, s.Order));

    /// <summary>Nennt <c>MovedTo</c> diese Sitzung, gilt es nicht mehr (sie endete oder fiel aus der Liste); die Version
    /// erhöht <see cref="Apply"/>.</summary>
    private void ForgetMoveTo(BackgroundSession session)
    {
        if (session.JobId is { } job && job == _movedTo) _movedTo = null;
    }

    private static BackgroundSessionDto ToBackgroundDto(BackgroundSession s) =>
        new(s.Key, s.JobId, s.State, s.Agents.Count, s.Since, s.LastActivity,
            s.Wait is { } w ? new AttentionInfo(w.Kind, w.Tool, w.Summary, w.Since) : null);

    private static string LogField(string? text) => TextUtil.CleanLine(text, MaxBackgroundLogField);

    private static string LogKey(string key) => TextUtil.CleanLine(key, MaxBackgroundLogKey);

    /// <summary>Eine Hintergrund-Sitzung (Schlüssel, Kurzkennung und erste Zeit fest).</summary>
    private sealed class BackgroundSession(string key, string? jobId, DateTimeOffset since, long order)
    {
        public string Key { get; } = key;
        public string? JobId { get; } = jobId;
        public DateTimeOffset Since { get; } = since;
        public long Order { get; } = order;
        public string? SessionId { get; set; }
        public int? ProcessId { get; set; }
        public DateTimeOffset LastActivity { get; set; } = since;
        /// <summary>Reserve-Sitzung bis zum ersten <c>UserPromptSubmit</c>.</summary>
        public bool Reserve { get; set; }
        public bool Ended { get; set; }
        /// <summary>„läuft“ (sonst „bereit“), solange kein Warten offen ist.</summary>
        public bool Busy { get; set; }
        public BackgroundWait? Wait { get; set; }
        /// <summary>Laufende Subagenten (normalisierte Kennungen).</summary>
        public HashSet<string> Agents { get; } = new(StringComparer.Ordinal);
        public bool Visible => !Reserve && !Ended;
        public string State => Wait is not null ? "waiting" : Busy ? "running" : "ready";
    }

    /// <summary>Offene Freigabe bzw. Frage einer Hintergrund-Sitzung; <c>Order</c> aus <see cref="_waitOrder"/>.</summary>
    private sealed record BackgroundWait(string Kind, string Tool, string Summary, DateTimeOffset Since, long Order);
}
