// AgentTracker.Messages.cs – Nachrichten im AgentTracker
// Stand: 2026-11-26
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>Ersatzname eines Laufs ohne <c>workflowName</c> und <c>tool_input.name</c> (<see cref="OnWorkflowStart"/>).</summary>
    private const string FallbackRunName = "Workflow";
    /// <summary>So viele ↪ führt <see cref="SyncRoundStates"/> höchstens nach (die ältesten fallen weg; wie das Log).</summary>
    private const int MaxRoundWatch = 2000;

    /// <summary>So viele offene ↪ hält die Belegliste <see cref="_followUps"/> höchstens (wie das Log; die ältesten fallen
    /// weg – sie sind dann auch im Log weggefallen).</summary>
    private const int MaxFollowUps = 2000;
    private const int MaxSendTargets = 500;
    /// <summary>Absender der <c>&lt;teammate-message&gt;</c>, die eine Nachricht der Hauptsitzung trägt.</summary>
    private const string LeadTeammateId = "team-lead";

    private static readonly MessagePartyDto MainParty = new("main", "Haupt", null);
    /// <summary>Der Nutzer über Claudes Agenten-Panel.</summary>
    private static readonly MessagePartyDto UserParty = new("user", "Du", null);

    private readonly MessageLog _messages = new();
    /// <summary>Steigt bei jedem Wechsel der Hauptsitzung (<see cref="BumpMessages"/>); Teil von <see cref="MessagesVersion"/>.</summary>
    private long _messageEpoch;
    /// <summary>Kennungen der Agenten, die ein Eintrag berührt hat (Wechsel der Hauptsitzung berührt sie alle).</summary>
    private readonly HashSet<string> _messageAgents = new(StringComparer.Ordinal);
    /// <summary>Agent → sein ▶ (höchstens einer je Agent, auch wenn der Eintrag im Log weggefallen ist).</summary>
    private readonly Dictionary<string, BriefingMark> _briefings = new(StringComparer.Ordinal);
    /// <summary>Agent → sein letzter ◀ (Runde, Eintrag, Text); ein neuer Text derselben Runde ersetzt den des Eintrags.</summary>
    private readonly Dictionary<string, ResultMark> _results = new(StringComparer.Ordinal);
    /// <summary>runKey → Kennung der Zeile des Laufs.</summary>
    private readonly Dictionary<string, string> _runEntries = new(StringComparer.Ordinal);
    /// <summary>↪, deren Rundenzustand aus den Spannen folgt, in Sendereihenfolge (<see cref="WatchRound"/>).</summary>
    private readonly List<RoundWatch> _roundWatch = [];
    /// <summary>Offene ↪ mit Zustellstand („sent“ oder „pending“), in Sendereihenfolge: die Belegliste für (a)–(c).
    /// Unabhängig von <see cref="_roundWatch"/> – der Rundenzustand läuft auch nach „delivered“ weiter.</summary>
    private readonly List<FollowUp> _followUps = [];
    /// <summary><c>tool_use_id</c> eines <c>SendMessage</c> → Empfänger (schon beim Pre gemerkt) und die Runde, die
    /// es angestoßen hat (sobald Beleg (a) sie zeigt).</summary>
    private readonly Dictionary<string, SendTarget> _sendTargets = new(StringComparer.Ordinal);
    private readonly Queue<string> _sendTargetOrder = new();

    /// <summary>Version der Zeitleiste (<see cref="MessageTimelineDto.Version"/>): steigt bei jeder Änderung eines
    /// Eintrags und bei jedem Wechsel der Hauptsitzung (<c>CurrentSession</c> der Einträge kippt); streng steigend.</summary>
    public long MessagesVersion { get { lock (_gate) return CurrentMessagesVersion; } }

    private long CurrentMessagesVersion => _messages.Version + _messageEpoch;

    /// <summary>Zeitleiste der Seitenleiste: Einträge mit <c>InTimeline</c>, älteste zuerst,
    /// <c>CurrentSession</c> gegen die aktuelle Hauptsitzung, <c>Version</c> = <see cref="MessagesVersion"/>.</summary>
    public MessageTimelineDto GetMessages()
    {
        lock (_gate) return _messages.Timeline(_mainSessionId) with { Version = CurrentMessagesVersion };
    }

    /// <summary>Runden eines Agenten für <c>AgentDetail.Rounds</c>. Sind Spannen weggefallen (mehr als
    /// <see cref="AgentModel.MaxRounds"/> Runden), fallen auch die Runden mit kleinerer Nummer weg – sie wären sonst ohne
    /// Spanne „laufend“; die Zeitleiste behält ihre Einträge.</summary>
    private IReadOnlyList<RoundDto> RoundsOf(AgentModel a)
    {
        var spans = a.Rounds;
        var rounds = _messages.RoundsFor(a.Id, spans, _mainSessionId);
        if (spans.Count == 0 || spans[0].Number <= 1) return rounds;
        var first = spans[0].Number;
        return rounds.Count > 0 && rounds[0].Number < first ? rounds.Where(r => r.Number >= first).ToList() : rounds;
    }

    /// <summary>Zahl der Einträge in <see cref="RoundsOf"/>: derselbe Schlüssel wie dort; im Regelfall O(1) über
    /// <see cref="MessageLog.CountFor"/>, nur bei weggefallenen Spannen (mehr als <see cref="AgentModel.MaxRounds"/> Runden)
    /// über die gekürzten Runden.</summary>
    private int MessageCountOf(AgentModel a)
    {
        var spans = a.Rounds;
        return spans.Count > 0 && spans[0].Number > 1 ? RoundsOf(a).Sum(r => r.Items.Count) : _messages.CountFor(a.Id);
    }

    /// <summary>Aus <see cref="SetMainSession"/>: <c>CurrentSession</c> der Einträge kippt – neue Epoche, alle Agenten mit
    /// Einträgen bekommen eine neue Version (Detailansicht folgt).</summary>
    private void BumpMessages()
    {
        _messageEpoch++;
        foreach (var id in _messageAgents)
            if (_byId.TryGetValue(id, out var a)) a.Touch();
    }

    // ------------------------------------------------------------------ Einträge aus dem Zustand der Agenten

    /// <summary>
    /// Am Ende von <see cref="Apply"/> und in <see cref="Poll"/> (vor <c>SyncRunVersions</c>): die eine Stelle für alles,
    /// was aus dem Zustand der Agenten folgt – ▶ für jeden Agenten mit Auftrag und ohne ▶ (ein Workflow-Agent erst, wenn
    /// sein Lauf bekannt ist oder er endete; Zeit = sein Start), ◀ für das Ende der laufenden Runde mit Ergebnis
    /// und der
    /// Rundenzustand der ↪. Agenten fremder Sitzungen nie. true, wenn ein Agent berührt wurde.
    /// </summary>
    /// <param name="now">Uhr des Trackers; die Zeitpunkte der Einträge hier kommen aus dem Zustand der Agenten (Start,
    /// Ende der Spanne). Die Frist „noch nicht aufgenommen“ führt <see cref="TickMessages"/> (nur in <see cref="Poll"/>).</param>
    private bool SyncMessages(DateTimeOffset now)
    {
        var touched = false;
        foreach (var a in _agents)
        {
            if (!IsOwnAgent(a)) continue;
            if (a.Briefing is { } briefing)
                touched |= _briefings.TryGetValue(a.Id, out var mark)
                    ? FollowBriefing(a, mark, briefing)
                    : AddBriefing(a, briefing, a.Description, a.Started);
            touched |= SyncResult(a);
        }
        touched |= SyncRoundStates();
        return touched;
    }

    /// <summary>▶ eines Agenten (höchstens einer): Absender der Aufrufer (<see cref="CallerOf"/>), Runde 1, in der
    /// Zeitleiste außer bei Workflow-Agenten. Nicht für fremde Ereignisse und Agenten, nicht ohne Text,
    /// nicht für einen Workflow-Agenten, dessen Lauf noch unbekannt ist (dann später). true, wenn ein Agent berührt
    /// wurde.</summary>
    private bool AddBriefing(AgentModel a, string? text, string? summary, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(text) || _briefings.ContainsKey(a.Id) || _foreignEvent || !IsOwnAgent(a)) return false;
        if (CallerOf(a) is not { } from) return false;
        var id = _messages.Add(new MessageInput(
            Kind: MessageLog.KindBriefing, From: from, To: PartyOf(a), Summary: summary, Text: text, At: at, Control: null,
            TracksDelivery: false, InTimeline: a.Kind != AgentKind.WorkflowAgent, RoundAgentId: a.Id, Round: 1,
            RunKey: null, SessionId: a.SessionId, DedupKey: "brief:" + a.Id));
        _briefings[a.Id] = new BriefingMark(id, from.Key, a.Briefing);
        return TouchParties(from.Key, a.Id, a.Id);
    }

    /// <summary>Text des ▶, wenn sich der Auftrag des Agenten nach dem ersten Abgleich noch ändert: Die berechnete Aufgabe
    /// des Harness ersetzt den Rahmen eines Workflow-Agenten (<see cref="AgentModel.Briefing"/>, ApplyHarnessTask) –
    /// sonst widersprächen sich „Verlauf“ und „Nachrichten“. Der erste Auftrag aus dem Protokoll
    /// ersetzt den Text eines ▶ aus dem Agent-Aufruf nicht. true, wenn ein Agent berührt wurde.</summary>
    private bool FollowBriefing(AgentModel a, BriefingMark mark, string briefing)
    {
        if (mark.Seen == briefing) return false;
        var first = mark.Seen is null;
        mark.Seen = briefing;
        if (first) return false;
        _messages.SetText(mark.EntryId, briefing);
        return TouchParties(mark.FromKey, a.Id, a.Id);
    }

    /// <summary>◀ der laufenden Runde, sobald ihre Spanne beendet ist und sie ein Ergebnis hat: von dem Agenten an seinen
    /// Aufrufer, Zeit = Ende der Spanne, in der Zeitleiste nur bei Subagenten. Ändert ein Ergebnis mit Vorrang den
    /// Text derselben Runde (<see cref="AgentModel.SetResult"/>), folgt der Text des ◀. true, wenn ein Agent
    /// berührt wurde.</summary>
    private bool SyncResult(AgentModel a)
    {
        var last = a.Rounds[^1];
        if (last.Ended is not { } ended || a.RoundResultText is not { } text) return false;
        if (_results.TryGetValue(a.Id, out var mark) && mark.Round == last.Number)
        {
            if (mark.Text == text) return false;
            _messages.SetText(mark.EntryId, text);
            mark.Text = text;
            return TouchParties(a.Id, mark.ToKey, a.Id);
        }
        var to = CallerOf(a) ?? MainParty;
        var id = _messages.Add(new MessageInput(
            Kind: MessageLog.KindResult, From: PartyOf(a), To: to, Summary: null, Text: text, At: ended, Control: null,
            TracksDelivery: false, InTimeline: a.Kind == AgentKind.Subagent, RoundAgentId: a.Id, Round: last.Number,
            RunKey: null, SessionId: a.SessionId, DedupKey: $"result:{a.Id}:{last.Number}"));
        _results[a.Id] = new ResultMark(last.Number, id, text, to.Key);
        return TouchParties(a.Id, to.Key, a.Id);
    }

    /// <summary>Rundenzustand jeder beobachteten ↪: Spanne ihrer Runde offen → „running“, beendet → „done“ (eine
    /// weggefallene Spanne gilt als beendet); ohne Spanne (die Runde hat noch nicht begonnen) keiner. Nur bei einem
    /// Wechsel <c>SetRoundState</c>; „done“ ist endgültig und fällt aus der Liste. true, wenn ein Agent berührt wurde.</summary>
    private bool SyncRoundStates()
    {
        var touched = false;
        foreach (var w in _roundWatch)
        {
            if (!_byId.TryGetValue(w.AgentId, out var a) || RoundStateOf(a, w.Round) is not { } state || state == w.State) continue;
            _messages.SetRoundState(w.EntryId, state);
            w.State = state;
            touched |= TouchParties(null, a.Id, a.Id);
        }
        _roundWatch.RemoveAll(w => w.State == MessageLog.RoundDone);
        return touched;
    }

    /// <summary>Zustand der Runde <paramref name="round"/> eines Agenten aus seinen Spannen; null, solange sie nicht
    /// begonnen hat.</summary>
    private static string? RoundStateOf(AgentModel a, int round)
    {
        var spans = a.Rounds;
        if (spans.Count > 0 && round < spans[0].Number) return MessageLog.RoundDone;   // Spanne weggefallen
        for (var i = spans.Count - 1; i >= 0; i--)
            if (spans[i].Number == round) return spans[i].Ended is null ? MessageLog.RoundRunning : MessageLog.RoundDone;
        return null;
    }

    /// <summary>Ein ↪ an <paramref name="agentId"/>, dessen Rundenzustand <see cref="SyncMessages"/> aus der Spanne der
    /// Runde <paramref name="round"/> nachführt (höchstens <see cref="MaxRoundWatch"/>, die ältesten fallen weg).</summary>
    private void WatchRound(string entryId, string agentId, int round)
    {
        _roundWatch.Add(new RoundWatch(entryId, agentId, round));
        if (_roundWatch.Count > MaxRoundWatch) _roundWatch.RemoveRange(0, _roundWatch.Count - MaxRoundWatch);
    }

    // ------------------------------------------------------------------ SendMessage

    /// <summary>
    /// <c>PreToolUse</c>/<c>PostToolUse</c> von <c>SendMessage</c>, ein Eintrag je <c>tool_use_id</c> (Pre und Post;
    /// ohne Kennung kein Schutz gegen Doppelte): Steuernachricht → „control“, Absender Hauptsitzung → ↪ „follow-up“
    /// (Zustellstand, wenn der Empfänger ein eigener Agent ist), Absender ein Agent → ✉ „team“. Runde: ↪ und Anfrage zum
    /// Herunterfahren beim Empfänger (<see cref="NextRound"/>), ✉ und Antwort beim Absender (laufende Runde). Unabhängig
    /// von der Sitzung des Ereignisses: Zusage zum Herunterfahren und Zuordnung <c>tool_use_id</c> → Empfänger. Fremde Ereignisse erzeugen keinen
    /// Eintrag und keinen Beleg. Sendezeit = Empfang des Hooks (<see cref="HookEvent.Received"/>, vor dem Warten auf die
    /// Sperren), höchstens <paramref name="now"/>. Ein <c>PostToolUse</c> mit <c>success: false</c> nimmt seinen ↪ aus
    /// den Belegen.
    /// </summary>
    private void OnSendMessage(HookEvent e, DateTimeOffset now)
    {
        if (SendMessageCall.From(e) is not { } call)
        {
            if (IsFailedSend(e)) DropFollowUp(e.ToolUseId!);
            return;
        }
        var sender = call.SenderAgentId is { } senderId ? FindAgent(senderId) : null;
        if (call.Control == SendMessageCall.ShutdownApproved && sender is not null) sender.ShutdownApproved = true;
        var (to, target) = RecipientOf(call);
        if (target is not null && !string.IsNullOrEmpty(call.ToolUseId)) RememberSendTarget(call.ToolUseId, target.Id);
        if (_foreignEvent) return;

        var from = call.SenderAgentId is null ? MainParty
            : sender is not null ? PartyOf(sender)
            : new MessagePartyDto(call.SenderAgentId, NullIfEmpty(e.AgentType) ?? call.SenderAgentId, null);
        var kind = call.Control is not null ? MessageLog.KindControl
            : call.SenderAgentId is null ? MessageLog.KindFollowUp
            : MessageLog.KindTeam;
        var byRecipient = kind == MessageLog.KindFollowUp || call.Control == SendMessageCall.ShutdownRequest;
        var roundAgent = byRecipient ? target : sender;
        int? round = roundAgent is null ? null : byRecipient ? NextRound(roundAgent) : roundAgent.Round;
        var tracks = kind == MessageLog.KindFollowUp && target is not null && IsOwnAgent(target);
        var sentAt = e.Received < now ? e.Received : now;

        var before = _messages.Version;
        var entryId = _messages.Add(new MessageInput(
            Kind: kind, From: from, To: to, Summary: call.Summary, Text: call.Text ?? string.Empty, At: sentAt,
            Control: call.Control, TracksDelivery: tracks, InTimeline: true, RoundAgentId: roundAgent?.Id, Round: round,
            RunKey: null, SessionId: NullIfEmpty(e.SessionId),
            DedupKey: string.IsNullOrEmpty(call.ToolUseId) ? null : "send:" + call.ToolUseId));
        if (_messages.Version != before)   // neu
        {
            if (tracks)
            {
                _followUps.Add(new FollowUp(entryId, target!.Id, MainParty.Key, sentAt, NullIfEmpty(call.ToolUseId),
                                            TextKey.Of((call.Text ?? string.Empty).Trim()),
                                            call.Summary?.Trim() is { Length: > 0 } s ? TextKey.Of(s) : null));
                if (_followUps.Count > MaxFollowUps) _followUps.RemoveRange(0, _followUps.Count - MaxFollowUps);
                WatchRound(entryId, target.Id, round!.Value);
            }
            TouchParties(from.Key, to.Key, roundAgent?.Id);
        }

        if (e.EventName == "PostToolUse" && call.ResumedAgentId is { } resumed && !string.IsNullOrEmpty(call.ToolUseId) &&
            FindAgent(resumed) is { } agent && agent.Kind != AgentKind.Teammate && IsOwnAgent(agent) &&
            agent.State == AgentState.Running && !agent.RoundEnded &&
            _followUps.Find(f => f.AgentId == agent.Id && f.ToolUseId == call.ToolUseId) is { } open)
            DeliverResumed(agent, open, now);
    }

    /// <summary><c>PostToolUse</c> von <c>SendMessage</c> mit <c>tool_response.success</c> genau <c>false</c> (nichts
    /// gesendet) und einer <c>tool_use_id</c>.</summary>
    private static bool IsFailedSend(HookEvent e) =>
        e.EventName == "PostToolUse" && e.ToolName == "SendMessage" && !string.IsNullOrEmpty(e.ToolUseId) &&
        e.ToolResponse is { ValueKind: JsonValueKind.Object } response &&
        response.TryGet("success", out var success) && success.ValueKind == JsonValueKind.False;

    /// <summary>Fehlgeschlagener Versand: Der offene ↪ mit dieser <c>tool_use_id</c> verlässt Belegliste
    /// und Rundenzustand – kein späterer Beleg trifft ihn; der Eintrag bleibt („noch nicht aufgenommen“ nach der Frist).</summary>
    private void DropFollowUp(string toolUseId)
    {
        if (_followUps.Find(f => f.ToolUseId == toolUseId) is not { } open) return;
        _followUps.Remove(open);
        _roundWatch.RemoveAll(w => w.EntryId == open.EntryId);
    }

    /// <summary>Runde, zu der ein ↪ an den Agenten gehört: bei Teammates immer die nächste (die Nachricht wartet im
    /// Postfach auf die nächste Runde), sonst die laufende, wenn sie noch läuft, sonst die nächste.</summary>
    private static int NextRound(AgentModel a) => a.Kind == AgentKind.Teammate || a.RoundEnded ? a.Round + 1 : a.Round;

    /// <summary>Empfänger eines <c>SendMessage</c>: „team-lead“/„main“ von einem Agenten → Hauptsitzung; sonst der Agent
    /// mit dieser Kennung, sonst der jüngste eigene Teammate mit diesem Namen, sonst der jüngste Agent mit diesem Namen,
    /// sonst eine Partei aus dem rohen <c>to</c> (ohne Agent, also ohne Zustellstand).</summary>
    private (MessagePartyDto Party, AgentModel? Agent) RecipientOf(SendMessageCall call)
    {
        if (call.ToLead && call.SenderAgentId is not null) return (MainParty, null);
        var to = call.To;
        var agent = FindAgent(to)
                    ?? _agents.LastOrDefault(a => a.Kind == AgentKind.Teammate && a.Name == to && IsOwnAgent(a))
                    ?? _agents.LastOrDefault(a => a.Name == to);
        return agent is not null ? (PartyOf(agent), agent) : (new MessagePartyDto(to, to, null), null);
    }

    private void RememberSendTarget(string toolUseId, string agentId)
    {
        if (_sendTargets.TryGetValue(toolUseId, out var known))
        {
            if (known.AgentId != agentId) _sendTargets[toolUseId] = new SendTarget(agentId);
            return;
        }
        _sendTargets[toolUseId] = new SendTarget(agentId);
        _sendTargetOrder.Enqueue(toolUseId);
        while (_sendTargetOrder.Count > MaxSendTargets) _sendTargets.Remove(_sendTargetOrder.Dequeue());
    }

    /// <summary>Agent, an den das <c>SendMessage</c> mit dieser <c>tool_use_id</c> ging – die zweite
    /// <c>&lt;task-notification&gt;</c> eines fortgesetzten Subagenten trägt sie.</summary>
    private AgentModel? FindBySendToolUse(string? toolUseId) =>
        !string.IsNullOrEmpty(toolUseId) && _sendTargets.TryGetValue(toolUseId, out var t) && _byId.TryGetValue(t.AgentId, out var a) ? a : null;

    /// <summary>
    /// Runde, zu der eine <c>&lt;task-notification&gt;</c> des Agenten <paramref name="a"/> gehört: die
    /// <c>tool-use-id</c> eines <c>SendMessage</c> an ihn → die Runde, die es angestoßen hat; die seines Agent-Aufrufs → Runde 1, aber nur, wenn die laufende Runde ein <c>SendMessage</c>
    /// angestoßen hat (deren Meldung trägt dessen Kennung; welche Kennung die Meldung einer anders fortgesetzten Runde
    /// trägt, etwa nach einer Nachricht über das Agenten-Panel, ist nicht gemessen). Sonst null (unbekannt – die Meldung
    /// gilt der laufenden Runde, wie bisher). Teammates immer null: Ob ihre Meldungen in jeder Runde die
    /// <c>tool-use-id</c> des Aufrufs tragen, ist nicht gemessen.
    /// </summary>
    private int? NotificationRound(AgentModel a, string? toolUseId)
    {
        if (a.Kind == AgentKind.Teammate || string.IsNullOrEmpty(toolUseId)) return null;
        if (_sendTargets.TryGetValue(toolUseId, out var t) && t.AgentId == a.Id) return t.Round;
        return toolUseId == a.ToolUseId && a.Round > 1 && _sendTargets.Values.Any(s => s.AgentId == a.Id && s.Round == a.Round)
            ? 1
            : null;
    }

    // ------------------------------------------------------------------ Belege für „angekommen“

    /// <summary>Ein Subagent oder Workflow-Agent, dessen Runde beendet war,
    /// läuft wieder – fortgesetzt mit der Nachricht. Belegt den ältesten offenen ↪ an ihn, der vor jetzt gesendet wurde.
    /// Teammates nie, Agenten fremder Sitzungen nie.</summary>
    private void ConfirmByResume(AgentModel a, DateTimeOffset now)
    {
        if (a.Kind == AgentKind.Teammate || !IsOwnAgent(a)) return;
        if (OldestOpen(a.Id, now, _ => true) is { } open) DeliverResumed(a, open, now);
    }

    /// <summary>
    /// Aus <see cref="ApplyLine"/> vor <c>TranscriptLine.Parse</c>: Belege einer Protokollzeile des Agenten
    /// <paramref name="model"/> (nur Agentenprotokolle, nie das Hauptprotokoll). Der erste <c>&lt;teammate-message&gt;</c>
    /// eines Teammates ohne Auftrag ist sein Auftrag ohne Hülle und kein Beleg. Sonst, nur für
    /// eigene Agenten und nur mit Zeitpunkt: (b) <c>queued_command</c> mit gleichem Text, (c) <c>&lt;teammate-message&gt;</c>
    /// von „team-lead“ mit gleichem Text oder gleicher <c>summary</c> – nur bei Teammates –, (d) Nachricht des Nutzers
    /// (nicht als erste Nutzerzeile: die ist der Auftrag).
    /// </summary>
    private void ApplyEvidence(AgentModel model, string raw)
    {
        foreach (var ev in TranscriptEvidence.ParseAll(raw))
        {
            if (ev.Kind == TranscriptEvidence.KindTeammateMessage && model.Kind == AgentKind.Teammate && model.Briefing is null)
            {
                model.ApplyBriefing(ev.Text);
                continue;
            }
            if (!IsOwnAgent(model) || ev.At is not { } at) continue;
            switch (ev.Kind)
            {
                case TranscriptEvidence.KindQueuedCommand:
                    var queued = TextKey.Of(ev.Text.Trim());
                    DeliverMatching(model, at, f => f.Text == queued);
                    break;
                case TranscriptEvidence.KindTeammateMessage when model.Kind == AgentKind.Teammate && ev.FromTeammate == LeadTeammateId:
                    var text = TextKey.Of(ev.Text.Trim());   // ein Text-Treffer vor einem summary-Treffer
                    if (DeliverMatching(model, at, f => f.Text == text)) break;
                    if (ev.Summary?.Trim() is { Length: > 0 } s)
                    {
                        var summary = TextKey.Of(s);
                        DeliverMatching(model, at, f => f.Summary == summary);
                    }
                    break;
                case TranscriptEvidence.KindHuman when model.Briefing is not null:
                    AddUserFollowUp(model, ev.Text, at);
                    break;
            }
        }
    }

    /// <summary>(b)/(c): der älteste offene ↪ an den Agenten mit <c>SentAt ≤ at</c>, auf den der Beleg passt, wird
    /// „delivered“; ohne Treffer nichts. true bei einem Treffer.</summary>
    private bool DeliverMatching(AgentModel a, DateTimeOffset at, Func<FollowUp, bool> matches)
    {
        if (OldestOpen(a.Id, at, matches) is not { } open) return false;
        var delivered = _messages.MarkDeliveredEntry(open.EntryId, at);
        Close(a, open, at, delivered);
        return true;
    }

    /// <summary>(a): Der Agent läuft mit diesem ↪ in seiner laufenden Runde – „delivered“ über
    /// <c>MarkDeliveredEntry</c>; die laufende Runde ist die, die das <c>SendMessage</c> angestoßen hat.</summary>
    private void DeliverResumed(AgentModel a, FollowUp open, DateTimeOffset at)
    {
        if (open.ToolUseId is { } toolUseId && _sendTargets.TryGetValue(toolUseId, out var target) && target.AgentId == a.Id)
            target.Round = a.Round;
        var delivered = _messages.MarkDeliveredEntry(open.EntryId, at);
        Close(a, open, at, delivered);
    }

    /// <summary>Ältester offener ↪ an <paramref name="agentId"/> mit <c>SentAt ≤ at</c>, auf den
    /// <paramref name="matches"/> passt (bei gleicher Zeit der zuerst gesendete), oder null.</summary>
    private FollowUp? OldestOpen(string agentId, DateTimeOffset at, Func<FollowUp, bool> matches)
    {
        FollowUp? oldest = null;
        foreach (var f in _followUps)
            if (f.AgentId == agentId && f.SentAt <= at && (oldest is null || f.SentAt < oldest.SentAt) && matches(f)) oldest = f;
        return oldest;
    }

    /// <summary>Der ↪ ist belegt (oder im Log weggefallen): raus aus der Belegliste; belegt → Arbeitszeile
    /// „↪ Nachricht angekommen ‹HH:mm›“ und Absender und Empfänger berührt.</summary>
    private void Close(AgentModel a, FollowUp open, DateTimeOffset at, bool delivered)
    {
        _followUps.Remove(open);
        if (!delivered) return;
        a.AddWorkLine(ArrivedLine(at));
        TouchParties(open.FromKey, a.Id, a.Id);
    }

    /// <summary>(d) Nachricht des Nutzers über Claudes Agenten-Panel: ein eigener ↪ „Du“ an den Agenten, gleich
    /// angekommen (der Eintrag ist selbst der Beleg, <c>MarkDeliveredEntry</c>); Runde = die laufende, sonst die nächste;
    /// Zeit und Zustellzeit = Zeit der Zeile; Sitzung = aktuelle Hauptsitzung. Dieselbe Zeile noch einmal (gleicher
    /// Agent, gleiche Zeit) ergibt keinen zweiten.</summary>
    private void AddUserFollowUp(AgentModel a, string text, DateTimeOffset at)
    {
        var round = a.RoundEnded ? a.Round + 1 : a.Round;
        var before = _messages.Version;
        var entryId = _messages.Add(new MessageInput(
            Kind: MessageLog.KindFollowUp, From: UserParty, To: PartyOf(a), Summary: null, Text: text, At: at, Control: null,
            TracksDelivery: true, InTimeline: true, RoundAgentId: a.Id, Round: round, RunKey: null, SessionId: _mainSessionId,
            DedupKey: $"human:{a.Id}:{IsoTime.Format(at)}"));
        if (_messages.Version == before) return;
        _messages.MarkDeliveredEntry(entryId, at);
        WatchRound(entryId, a.Id, round);
        a.AddWorkLine(ArrivedLine(at));
        TouchParties(UserParty.Key, a.Id, a.Id);
    }

    public const string ArrivedPrefix = "↪ ";

    /// <summary>Arbeitszeile eines Belegs: „↪ Nachricht angekommen ‹HH:mm›“ in Ortszeit des Rechners.</summary>
    private static string ArrivedLine(DateTimeOffset at) =>
        ArrivedPrefix + "Nachricht angekommen " + at.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Aus <see cref="Poll"/>: Frist „noch nicht aufgenommen“. Genau die Empfänger der ↪, die in diesem
    /// Takt auf „pending“ wechseln, bekommen eine neue Version – keiner, dessen ↪
    /// schon früher kippte, und auch der eines fehlgeschlagenen Versands, der nicht mehr in der Belegliste steht. true, wenn ein Agent berührt wurde.</summary>
    private bool TickMessages(DateTimeOffset now)
    {
        var touched = false;
        foreach (var recipient in _messages.Tick(now)) touched |= TouchParties(null, recipient, null);
        return touched;
    }

    // ------------------------------------------------------------------ Workflow-Läufe

    /// <summary>Neuer Lauf (<see cref="OnWorkflowStart"/>): eine Zeile „workflow“ Haupt → Lauf, Zusammenfassung = Name des
    /// Laufs, Text leer (bis zum Ergebnis), Sitzung des Hooks. Nicht für fremde Ereignisse.</summary>
    private void AddRunEntry(WorkflowRun run, DateTimeOffset now)
    {
        if (_foreignEvent) return;
        _runEntries[run.Key] = _messages.Add(new MessageInput(
            Kind: MessageLog.KindWorkflow, From: MainParty, To: RunParty(run), Summary: run.Name, Text: string.Empty, At: now,
            Control: null, TracksDelivery: false, InTimeline: true, RoundAgentId: null, Round: null, RunKey: run.Key,
            SessionId: run.SessionId, DedupKey: "wf:" + run.Key));
    }

    /// <summary>Meldung zum Ende eines Laufs (<see cref="OnRunNotification"/>): ihr <c>result</c> wird der Text seiner
    /// Zeile; ohne Text oder ohne Zeile nichts.</summary>
    private void SetRunResult(WorkflowRun run, string? result)
    {
        if (string.IsNullOrWhiteSpace(result) || !_runEntries.TryGetValue(run.Key, out var id)) return;
        _messages.SetText(id, result);
    }

    // ------------------------------------------------------------------ Parteien, Berühren

    /// <summary>Agent einer eigenen Sitzung (oder ohne Sitzung): nur solche bekommen Einträge aus ihrem Zustand.</summary>
    private bool IsOwnAgent(AgentModel a) => a.SessionId is null || _mainSessions.Contains(a.SessionId);

    private static MessagePartyDto PartyOf(AgentModel a) => new(a.Id, a.Name, a.Color);

    /// <summary>Partei eines Laufs: Name des Laufs; beim Ersatznamen „Workflow“ der runKey (die Seite setzt
    /// „Workflow “ davor).</summary>
    private static MessagePartyDto RunParty(WorkflowRun run) =>
        new("wf:" + run.Key, run.Name == FallbackRunName ? run.Key : run.Name, null);

    /// <summary>Aufrufer eines Agenten: bei Workflow-Agenten der Lauf (unbekannter Lauf: null, solange der Agent
    /// nicht final ist, danach die Hauptsitzung), sonst der Agent <see cref="AgentModel.CallerId"/> (unbekannt: Kennung als
    /// Name), sonst die Hauptsitzung.</summary>
    private MessagePartyDto? CallerOf(AgentModel a)
    {
        if (a.Kind == AgentKind.WorkflowAgent)
        {
            if (a.WorkflowKey is { } key && _workflows.FirstOrDefault(w => w.Key == key) is { } run) return RunParty(run);
            return a.IsFinal ? MainParty : null;
        }
        if (a.CallerId is { } caller)
            return _byId.TryGetValue(caller, out var c) ? PartyOf(c) : new MessagePartyDto(caller, caller, null);
        return MainParty;
    }

    /// <summary>Berührt die Agenten zu Absender, Empfänger und Runden-Agent je einmal und merkt sie für
    /// <see cref="BumpMessages"/>; „main“, „user“ und „wf:…“ sind keine Agenten. true, wenn einer berührt wurde.</summary>
    private bool TouchParties(string? fromKey, string? toKey, string? roundAgentId)
    {
        var from = AgentByKey(fromKey);
        var to = AgentByKey(toKey);
        var round = AgentByKey(roundAgentId);
        if (from is not null) TouchMessageAgent(from);
        if (to is not null && to != from) TouchMessageAgent(to);
        if (round is not null && round != from && round != to) TouchMessageAgent(round);
        return from is not null || to is not null || round is not null;
    }

    private AgentModel? AgentByKey(string? key) => key is not null && _byId.TryGetValue(key, out var a) ? a : null;

    private void TouchMessageAgent(AgentModel a)
    {
        a.Touch();
        _messageAgents.Add(a.Id);
    }

    /// <summary>▶ eines Agenten: Eintrag, Schlüssel des Absenders und der Auftrag des Agenten beim letzten Abgleich
    /// (<c>null</c>: noch keiner, etwa beim ▶ aus dem Agent-Aufruf).</summary>
    private sealed class BriefingMark(string entryId, string fromKey, string? seen)
    {
        public string EntryId { get; } = entryId;
        public string FromKey { get; } = fromKey;
        public string? Seen { get; set; } = seen;
    }

    /// <summary>Letzter ◀ eines Agenten: Runde, Eintrag, gehaltener Text, Schlüssel des Empfängers.</summary>
    private sealed class ResultMark(int round, string entryId, string text, string toKey)
    {
        public int Round { get; } = round;
        public string EntryId { get; } = entryId;
        public string Text { get; set; } = text;
        public string ToKey { get; } = toKey;
    }

    /// <summary>Ein ↪, dessen Rundenzustand aus der Spanne seiner Runde folgt; <see cref="State"/> = zuletzt gesetzter.</summary>
    private sealed class RoundWatch(string entryId, string agentId, int round)
    {
        public string EntryId { get; } = entryId;
        public string AgentId { get; } = agentId;
        public int Round { get; } = round;
        public string? State { get; set; }
    }

    /// <summary>Ein offener ↪ der Belegliste: Eintrag, Empfänger, Schlüssel des Absenders, Sendezeit (Empfang des
    /// Hooks, höchstens die Uhr des Trackers), <c>tool_use_id</c> (null ohne), Fingerabdruck von Text und <c>summary</c>
    /// (beide getrimmt; <c>summary</c> null, wenn leer).</summary>
    private sealed record FollowUp(string EntryId, string AgentId, string FromKey, DateTimeOffset SentAt, string? ToolUseId,
                                   TextKey Text, TextKey? Summary);

    /// <summary>Fingerabdruck eines Texts für den exakten Vergleich, ohne den Text zu halten: Länge und SHA-256 der UTF-16-Zeichen (ohne Umweg über UTF-8,
    /// also auch bei einsamen Ersatzzeichen eindeutig).</summary>
    private readonly record struct TextKey(int Length, string Sha256)
    {
        public static TextKey Of(string text) =>
            new(text.Length, Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan()))));
    }

    /// <summary>Empfänger eines <c>SendMessage</c> und die Runde, die es angestoßen hat (null, solange unbekannt).</summary>
    private sealed class SendTarget(string agentId)
    {
        public string AgentId { get; } = agentId;
        public int? Round { get; set; }
    }
}
