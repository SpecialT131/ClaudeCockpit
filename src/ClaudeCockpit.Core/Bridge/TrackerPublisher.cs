// TrackerPublisher.cs – bildet aus dem Zustand des AgentTrackers die Nachrichten an die Oberfläche eines Fensters
//                       (Hauptfenster, Agentenfenster oder Vorschaufenster, PublisherScope)
// Stand: 2026-11-20
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Fenster, für das ein <see cref="TrackerPublisher"/> bildet: Welche Arten er bildet,
/// entscheidet allein der Umfang; Drosseln, Handschlag und Detail folgen in beiden denselben Regeln.</summary>
public enum PublisherScope
{
    /// <summary>Hauptfenster: agents, files, team, messages (auf Anfrage), agent-detail, attention, session-state, banner;
    /// nie history.</summary>
    MainWindow,

    /// <summary>Agentenfenster: agents, team, messages (auf Anfrage), history, agent-detail – nie files, attention, session-state, banner; nimmt dem Tracker keine Hinweise
    /// (<see cref="AgentTracker.TakeNotices"/> gehört dem Hauptfenster); <see cref="TrackerPublisher.Waiting"/> bleibt 0.</summary>
    AgentWindow,

    /// <summary>Vorschaufenster: nur files (Handschlag und Takt bei neuer FilesVersion mit eigener
    /// Drossel) – nie agents, team, messages, history, agent-detail, attention, session-state, banner; nimmt dem Tracker
    /// keine Hinweise; <see cref="TrackerPublisher.Waiting"/> bleibt 0.</summary>
    PreviewWindow,

    /// <summary>Nutzungsfenster: nur usage (Handschlag und Takt wie im Hauptfenster,
    /// eigene Drossel) – kein Schnappschuss, nie Hinweise; <see cref="TrackerPublisher.Waiting"/> bleibt 0.</summary>
    UsageWindow,
}

public sealed class TrackerPublisher
{
    /// <summary>Takt des Zeitgebers der App: Poll und Tick.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);

    private readonly AgentTracker _tracker;
    private readonly bool _hooksActive;
    private readonly Func<TimeSpan> _clock;
    private readonly Func<DateTimeOffset> _wallClock;
    private readonly PublisherScope _scope;
    private readonly UpdateThrottle _throttle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _filesThrottle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _teamThrottle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _messagesThrottle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _historyThrottle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _usageThrottle = new(UpdateThrottle.Default);
    private readonly UpdateThrottle _artifactsThrottle = new(UpdateThrottle.Default);
    private int? _sentArtifactsVersion;
    private long? _sentUsageVersion;
    /// <summary>Frühester Rücksetzpunkt (<see cref="UsageWindowDto.ResetsAt"/>) der zuletzt gesendeten Fenster, der damals
    /// in der Zukunft lag; null = keiner.</summary>
    private DateTimeOffset? _usageDeadline;
    private readonly DetailFollower _detail;
    /// <summary>Verlauf der Sitzung; nur im Umfang <see cref="PublisherScope.AgentWindow"/>
    /// gelesen, sonst null.</summary>
    private readonly SessionEventLog? _history;
    private int? _sentVersion;
    private int? _sentFilesVersion;
    private long? _sentTeamVersion;
    private long? _sentMessagesVersion;
    private int? _sentHistoryVersion;
    /// <summary>Die Seite hat seit ihrem letzten Laden <c>messages-request</c> geschickt.</summary>
    private bool _messagesWanted;
    /// <summary>Die Seite hat seit ihrem letzten Laden <c>history-request</c> geschickt (nur mit <see cref="_history"/>).</summary>
    private bool _historyWanted;
    /// <summary>Die Seite zeigt seit ihrem letzten Laden die Leiste „Claude wartet auf ‹n› Agenten“ (scope
    /// <see cref="HostMessages.AgentsWaitScope"/>), und der Host hat sie noch nicht entfernt.</summary>
    private bool _waitBannerShown;
    /// <summary>Die Seite zeigt seit ihrem letzten Laden die Leiste „Claude ist fertig“ (scope
    /// <see cref="HostMessages.DoneScope"/>), und der Host hat sie noch nicht entfernt.</summary>
    private bool _doneBannerShown;
    private string? _sentAttention;
    private string? _sentSessionState;

    /// <param name="tracker">Zustand der Sitzung (gehört der App, wird hier nicht freigegeben).</param>
    /// <param name="hooksActive">false = Claude läuft ohne Cockpit-Hooks; session-state meldet dann hooks "off".</param>
    /// <param name="clock">monotone Zeit, z. B. <c>TimeSpan.FromMilliseconds(Environment.TickCount64)</c>.</param>
    /// <param name="scope">Fenster, für das dieser Publisher bildet; Standard Hauptfenster.</param>
    /// <param name="history">Verlauf der Sitzung für <c>history</c>; wirkt nur im Umfang <see cref="PublisherScope.AgentWindow"/>, im Hauptfenster nie gelesen.</param>
    /// <param name="wallClock">Uhr für den Ablauf der Ratenfenster von <c>usage</c> (dieselbe wie die des Trackers);
    /// Standard <see cref="DateTimeOffset.Now"/>.</param>
    public TrackerPublisher(AgentTracker tracker, bool hooksActive, Func<TimeSpan> clock,
                            PublisherScope scope = PublisherScope.MainWindow, SessionEventLog? history = null,
                            Func<DateTimeOffset>? wallClock = null)
    {
        _wallClock = wallClock ?? (() => DateTimeOffset.Now);
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _hooksActive = hooksActive;
        _scope = scope;
        _history = scope == PublisherScope.AgentWindow ? history : null;
        _detail = new DetailFollower(tracker, clock);
    }

    /// <summary>Einstellung <c>artifacts.inApp</c>: nur dann wird aus einem neu angelegten Artefakt eine
    /// Hinweisleiste „Neues Artefakt“ mit <c>showArtifact</c>. Wirkt nur im Umfang <see cref="PublisherScope.MainWindow"/>;
    /// der Host setzt sie beim Start und bei jeder Änderung (nur UI-Thread).</summary>
    public bool ArtifactsInApp { get; set; }

    /// <summary>Höchstzahl der angebotenen Planungen, deren Kennung <see cref="OfferedCron"/> noch auflöst (älteste zuerst
    /// vergessen; ein Klick auf eine ältere Hinweisleiste bleibt dann ohne Wirkung).</summary>
    public const int MaxOfferedCrons = 20;

    /// <summary>Höchstlänge des Takt-Textes im Banner.</summary>
    private const int MaxCronBannerRhythm = 60;

    private readonly Dictionary<string, SessionCron> _offeredCrons = new(StringComparer.Ordinal);
    private readonly Queue<string> _offeredCronOrder = new();
    private long _offeredCronCount;

    /// <summary>Hinweisleiste „Als Aufgabe behalten“ zu Claudes Planungen; Standard an.
    /// Der Host schaltet sie aus, wenn es keine Orte der Aufgaben gibt. Abgeholt wird immer (ein späteres Einschalten holt
    /// nichts nach). Wirkt nur im Umfang <see cref="PublisherScope.MainWindow"/>; nur UI-Thread.</summary>
    public bool OfferKeepCron { get; set; } = true;

    /// <summary>Die Planung zur Kennung <paramref name="key"/> einer Hinweisleiste „Als Aufgabe behalten“
    /// (<c>banner-action</c> <c>keep-cron</c>, <c>data</c>); null, wenn unbekannt oder schon vergessen. Nur UI-Thread.</summary>
    public SessionCron? OfferedCron(string key) =>
        key is not null && _offeredCrons.TryGetValue(key, out var cron) ? cron : null;

    /// <summary>Merkt eine angebotene Planung unter einer neuen Kennung des Hosts (<c>cron-‹n›</c>, Form von
    /// <c>banner-action</c>) und vergisst die älteste über <see cref="MaxOfferedCrons"/>.</summary>
    private string RememberOfferedCron(SessionCron cron)
    {
        var key = "cron-" + (++_offeredCronCount).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _offeredCrons[key] = cron;
        _offeredCronOrder.Enqueue(key);
        while (_offeredCronOrder.Count > MaxOfferedCrons)
            _offeredCrons.Remove(_offeredCronOrder.Dequeue());
        return key;
    }

    /// <summary>Zahl der offenen Freigaben und Fragen (<see cref="AttentionSnapshot.Waiting"/>) beim letzten
    /// <see cref="PageLoaded"/> bzw. <see cref="Tick"/>; für den Fenstertitel.</summary>
    public int Waiting { get; private set; }

    /// <summary>Die Hinweise, die der letzte <see cref="Tick"/> dem Tracker genommen hat (<see cref="AgentTracker.TakeNotices"/>),
    /// in ihrer Reihenfolge – alle, auch die ohne Hinweisleiste (<c>done</c> bei inaktivem Fenster, <c>main-error</c>);
    /// sonst leer. Jeder Tick ersetzt sie, <see cref="PageLoaded"/> lässt sie stehen; im Umfang
    /// <see cref="PublisherScope.AgentWindow"/> immer leer. Für den <c>SessionEventDetector</c> des Hosts nach jedem Tick: Die Warteschlange hat nur einen Verbraucher.</summary>
    public IReadOnlyList<TrackerNotice> LastNotices { get; private set; } = [];

    /// <summary>Der zuletzt gebildete Schnappschuss des Trackers: aus <see cref="PageLoaded"/> und aus jedem
    /// <see cref="Tick"/>, der <c>agents</c> bildet; ohne neuen bleibt der alte (Drossel, keine Änderung). Null vor dem
    /// ersten Handschlag bzw. Takt. Für Ereignisse und Zählungen des Hosts nach jedem Tick: kein
    /// zweiter <see cref="AgentTracker.Snapshot"/> je Änderung.</summary>
    public TrackerSnapshot? LastSnapshot { get; private set; }

    /// <summary>Die Warteliste (<see cref="AgentTracker.Attention"/>) des letzten <see cref="Tick"/> bzw.
    /// <see cref="PageLoaded"/> – dieselbe, aus der <see cref="Waiting"/> stammt; im Umfang
    /// <see cref="PublisherScope.AgentWindow"/> immer leer.</summary>
    public AttentionSnapshot LastAttention { get; private set; } = NoAttention;

    /// <summary>Teams und Aufgaben aus dem letzten gebildeten <c>team</c> (Handschlag oder Takt mit neuer
    /// <see cref="AgentTracker.TeamVersion"/> und fälliger Drossel); ohne neues bleibt das alte. Null vor dem ersten
    /// Handschlag bzw. Takt.</summary>
    public TeamSnapshotDto? LastTeams { get; private set; }

    private static readonly AttentionSnapshot NoAttention = new(0, []);

    /// <summary>Handschlag nach dem Laden der Seite: agents, files, team, attention, session-state, usage sofort (ohne Drossel;
    /// als gesendet gemerkt, die Drosseln von agents, files und team zählen den Handschlag mit); im Agentenfenster nur
    /// agents und team, im Vorschaufenster nur files, im Nutzungsfenster nur usage.
    /// Setzt das Interesse an messages und history und deren gesendete Versionen zurück,
    /// nicht die Drosseln.</summary>
    public IReadOnlyList<string> PageLoaded()
    {
        _detail.Close();
        _messagesWanted = false;
        _sentMessagesVersion = null;
        _historyWanted = false;
        _sentHistoryVersion = null;
        _waitBannerShown = false;   // die neue Seite zeigt keine Leiste „wartet“ mehr
        _doneBannerShown = false;   // und keine Leiste „fertig“
        var now = _clock();
        if (_scope == PublisherScope.UsageWindow) return [UsageMessage(now)];   // nur die Balken, kein Schnappschuss
        var snapshot = _tracker.Snapshot();
        LastSnapshot = snapshot;
        var agents = HostMessages.Agents(snapshot);
        _sentVersion = snapshot.Version;
        _throttle.MarkSent(now);        // ersetzt jede gemerkte Zeit
        if (_scope == PublisherScope.AgentWindow) return [agents, TeamMessage(now)];
        if (_scope == PublisherScope.PreviewWindow) return [FilesMessage(now)];

        var attention = _tracker.Attention();
        var files = FilesMessage(now);
        var team = TeamMessage(now);
        LastAttention = attention;
        Waiting = attention.Waiting;
        _sentAttention = HostMessages.Attention(attention);
        _sentSessionState = HostMessages.SessionState(SessionState());
        return [agents, files, team, _sentAttention, _sentSessionState, UsageMessage(now), ArtifactsMessage(now)];
    }

    /// <summary>agent-detail der Seite: öffnet die Detailansicht und liefert sofort ihre Daten; <c>""</c> schließt sie
    /// (leere Liste).</summary>
    public IReadOnlyList<string> OpenDetail(string id) => _detail.Open(id) is { } json ? [json] : [];

    /// <summary>messages-request der Seite: ab jetzt bis zum nächsten <see cref="PageLoaded"/> Interesse an der
    /// Zeitleiste; liefert sofort <c>messages</c> – bei jeder Anfrage, auch ohne neue Version. Die Antwort zählt zur
    /// eigenen Drossel von messages.</summary>
    public IReadOnlyList<string> MessagesRequested()
    {
        _messagesWanted = true;
        return [MessagesMessage(_clock())];
    }

    /// <summary>history-request der Agentenseite: ab jetzt
    /// bis zum nächsten <see cref="PageLoaded"/> Interesse am Verlauf; liefert sofort <c>history</c> – bei jeder Anfrage,
    /// auch ohne neue Version; die Antwort zählt zur eigenen Drossel. Im Umfang <see cref="PublisherScope.MainWindow"/>
    /// oder ohne Verlauf leer (kein Interesse, nie history).</summary>
    public IReadOnlyList<string> HistoryRequested()
    {
        if (_history is not { } history) return [];
        _historyWanted = true;
        return [HistoryMessage(history, _clock())];
    }

    /// <summary>Ein Takt des Zeitgebers (nach <see cref="AgentTracker.Poll"/>): die fälligen Nachrichten in der
    /// Reihenfolge agents, files, team, messages, history, agent-detail, attention, session-state, usage, banner; im
    /// Agentenfenster nur agents, team, messages, history (mit Verlauf) und agent-detail, ohne
    /// <see cref="AgentTracker.TakeNotices"/>; im Hauptfenster nie history.</summary>
    /// <param name="windowActive">Fenster im Vordergrund (für „Claude ist fertig“; im Agentenfenster ohne Wirkung).</param>
    /// <param name="notifyDone">Einstellung <c>notifications.done</c> (im Agentenfenster ohne Wirkung).</param>
    public IReadOnlyList<string> Tick(bool windowActive, bool notifyDone)
    {
        var main = _scope == PublisherScope.MainWindow;
        var messages = new List<string>();
        var now = _clock();

        if (_scope == PublisherScope.PreviewWindow)    // nur files, eigene Drossel; kein Snapshot, kein Detail, keine Hinweise
        {
            if (_tracker.FilesVersion != _sentFilesVersion && _filesThrottle.IsDue(now)) messages.Add(FilesMessage(now));
            return messages;
        }
        if (_scope == PublisherScope.UsageWindow)      // nur usage, eigene Drossel; keine Hinweise
        {
            if (UsageDue(now)) messages.Add(UsageMessage(now));
            return messages;
        }

        IReadOnlyList<AgentSummary>? agents = null;
        if (_tracker.Version != _sentVersion && _throttle.IsDue(now))
        {
            var snapshot = _tracker.Snapshot();
            LastSnapshot = snapshot;
            messages.Add(HostMessages.Agents(snapshot));
            _sentVersion = snapshot.Version;
            _throttle.MarkSent(now);
            agents = snapshot.Agents;
        }

        if (main && _tracker.FilesVersion != _sentFilesVersion && _filesThrottle.IsDue(now)) messages.Add(FilesMessage(now));
        if (_tracker.TeamVersion != _sentTeamVersion && _teamThrottle.IsDue(now)) messages.Add(TeamMessage(now));
        if (_messagesWanted && _tracker.MessagesVersion != _sentMessagesVersion && _messagesThrottle.IsDue(now))
            messages.Add(MessagesMessage(now));
        // history nur im Agentenfenster mit Verlauf (_history ist sonst null) und nach history-request.
        if (_historyWanted && _history is { } history && history.Version != _sentHistoryVersion && _historyThrottle.IsDue(now))
            messages.Add(HistoryMessage(history, now));

        if (_detail.Update(agents) is { } detail) messages.Add(detail);
        if (!main) return messages;    // Agentenfenster: kein attention, session-state, banner

        var attention = _tracker.Attention();
        LastAttention = attention;
        Waiting = attention.Waiting;
        AddIfChanged(messages, HostMessages.Attention(attention), ref _sentAttention);
        AddIfChanged(messages, HostMessages.SessionState(SessionState()), ref _sentSessionState);
        if (UsageDue(now))
            messages.Add(UsageMessage(now));

        if (_tracker.ArtifactsVersion != _sentArtifactsVersion && _artifactsThrottle.IsDue(now)) messages.Add(ArtifactsMessage(now));

        LastNotices = _tracker.TakeNotices();
        // Nach TakeNotices gelesen: Die
        // Leiste „wartet“ gilt nur, solange der Tracker „fertig“ zurückhält und die Hauptsitzung nicht arbeitet – sonst geht
        // sie, auch nach „fertig“, /clear, /resume, SessionEnd und dem Ende von Claude; „fertig“ geht, sobald die
        // Hauptsitzung wieder arbeitet. Beides vor den Leisten dieses Takts.
        var mainWorking = _tracker.MainWorking;
        var waitValid = !mainWorking && _tracker.DoneHeld;
        if (!waitValid) ClearWaitBanner(messages);
        if (mainWorking) ClearDoneBanner(messages);
        foreach (var notice in LastNotices)
        {
            switch (notice.Kind)
            {
                case "agents-running":   // höchstens eine Leiste „wartet“, eine neue Zahl ersetzt sie; „fertig“ gilt nicht mehr
                    ClearDoneBanner(messages);
                    ClearWaitBanner(messages);
                    if (!waitValid) continue;
                    break;
                case "done":             // „fertig“ (auch ohne eigene Leiste) entfernt „wartet“ vor seiner eigenen
                    ClearWaitBanner(messages);
                    if (mainWorking) continue;
                    break;
            }
            if (HostTexts.NoticeBanner(notice, windowActive, notifyDone) is { } banner)
            {
                messages.Add(HostMessages.Banner(banner.Level, banner.Text, ScopeOf(notice)));
                if (notice.Kind == "agents-running") _waitBannerShown = true;
                if (notice.Kind == "done") _doneBannerShown = true;
            }
        }

        // Stufe B: jeder Takt holt die neuen ab; eine Hinweisleiste nur mit artifacts.inApp, nichts wird nachgeholt.
        foreach (var created in _tracker.TakeCreatedArtifacts())
        {
            if (ArtifactsInApp)
                messages.Add(HostMessages.Banner("info", HostTexts.NewArtifactBanner(created.Title), HostMessages.SessionScope, showArtifact: created.Key));
        }

        // Claudes wiederkehrende Planungen, je eine Hinweisleiste mit „Als Aufgabe behalten“;
        // jeder Takt holt ab, ohne OfferKeepCron wird nichts nachgeholt. Takt in Worten aus Claudes Ausdruck (nicht aus dem
        // Vorschlag, der bei weniger als 1 h „jede Stunde“ setzt).
        foreach (var cron in _tracker.TakeOfferedCrons())
        {
            if (!OfferKeepCron) continue;
            var text = HostTexts.KeepCronBanner(AutoTaskDrafts.PromptStart(cron.Prompt), TextUtil.CleanLine(AutoTaskSchedule.FromCron(cron.Schedule).Describe(), MaxCronBannerRhythm));
            var action = new BannerAction(BannerActions.KeepCron, HostTexts.KeepCronAction, RememberOfferedCron(cron));
            messages.Add(HostMessages.Banner("info", text, HostMessages.SessionScope, actions: [action]));
        }
        return messages;
    }

    /// <summary><c>scope</c> des Hinweises: <see cref="HostMessages.SessionScope"/> für
    /// <c>session-end</c> („Sitzung beendet (…)“), einen Hinweis der Claude-Sitzung, der nach „Neu starten“ nicht mehr gilt.
    /// Eigene scopes, die der Host mit <c>banner-clear</c> entfernt und die Seite bei „Neu starten“ mit den Hinweisen der
    /// Sitzung (<c>clearSession</c>, <c>SESSION_SCOPES</c> in banner-bar.js): <c>done</c> („Claude ist fertig“) →
    /// <see cref="HostMessages.DoneScope"/> und <c>agents-running</c>
    /// →
    /// <see cref="HostMessages.AgentsWaitScope"/>. <c>agent-error</c> ohne: Er betrifft einen Agenten, dessen Kachel bleibt
    /// (mit Zustand „Fehler“), und bleibt wie bisher, bis man ihn schließt.</summary>
    private static string? ScopeOf(TrackerNotice notice) => notice.Kind switch
    {
        "session-end" => HostMessages.SessionScope,
        "done" => HostMessages.DoneScope,
        "agents-running" => HostMessages.AgentsWaitScope,
        _ => null,
    };

    /// <summary>Entfernt die Leiste „wartet“, falls die Seite sie zeigt (<c>banner-clear</c> mit
    /// <see cref="HostMessages.AgentsWaitScope"/>; sonst nichts).</summary>
    private void ClearWaitBanner(List<string> messages)
    {
        if (!_waitBannerShown) return;
        messages.Add(HostMessages.BannerClear(HostMessages.AgentsWaitScope));
        _waitBannerShown = false;
    }

    /// <summary>Entfernt die Leiste „Claude ist fertig“, falls die Seite sie zeigt.</summary>
    private void ClearDoneBanner(List<string> messages)
    {
        if (!_doneBannerShown) return;
        messages.Add(HostMessages.BannerClear(HostMessages.DoneScope));
        _doneBannerShown = false;
    }

    /// <summary>Nachricht <c>files</c> mit den Workfiles (gelesene nur mit <see cref="AgentTracker.TrackReads"/>); merkt
    /// die Version des Schnappschusses und die Zeit für die eigene Drossel. Beides läuft auf dem UI-Thread, auf dem die
    /// App auch TrackReads setzt.</summary>
    private string FilesMessage(TimeSpan now)
    {
        var files = _tracker.Files(_tracker.TrackReads);
        _sentFilesVersion = files.Version;
        _filesThrottle.MarkSent(now);
        return HostMessages.Files(files);
    }

    /// <summary>Nachricht <c>artifacts</c>; merkt die Version des Schnappschusses und die Zeit
    /// für die eigene Drossel (wie <see cref="FilesMessage"/>).</summary>
    private string ArtifactsMessage(TimeSpan now)
    {
        var artifacts = _tracker.Artifacts();
        _sentArtifactsVersion = artifacts.Version;
        _artifactsThrottle.MarkSent(now);
        return HostMessages.Artifacts(artifacts);
    }

    /// <summary>Nachricht <c>team</c> (Teams und Aufgaben der Sitzung); merkt die Version des Schnappschusses und die Zeit
    /// für die eigene Drossel (wie <see cref="FilesMessage"/>).</summary>
    private string TeamMessage(TimeSpan now)
    {
        var teams = _tracker.GetTeams();
        LastTeams = teams;
        _sentTeamVersion = teams.Version;
        _teamThrottle.MarkSent(now);
        return HostMessages.Team(teams);
    }

    /// <summary>Nachricht <c>messages</c> (Zeitleiste); merkt die Version des Schnappschusses und die Zeit für die eigene
    /// Drossel (wie <see cref="FilesMessage"/>).</summary>
    private string MessagesMessage(TimeSpan now)
    {
        var timeline = _tracker.GetMessages();
        _sentMessagesVersion = timeline.Version;
        _messagesThrottle.MarkSent(now);
        return HostMessages.Messages(timeline);
    }

    /// <summary>Nachricht <c>history</c> (Verlauf der Sitzung); merkt die Version des Schnappschusses und die Zeit für die
    /// eigene Drossel (wie <see cref="MessagesMessage"/>).</summary>
    private string HistoryMessage(SessionEventLog history, TimeSpan now)
    {
        var snapshot = history.Snapshot();
        _sentHistoryVersion = snapshot.Version;
        _historyThrottle.MarkSent(now);
        return HostMessages.History(snapshot);
    }

    /// <summary>Nachricht <c>usage</c>; merkt die
    /// Version, die Zeit für die eigene Drossel und den nächsten Rücksetzpunkt der gesendeten Fenster (nur einer in der
    /// Zukunft: ein Fenster, das gerade abläuft, löst kein zweites Senden aus). Die Version wird vor dem Schnappschuss
    /// gelesen: Eine Änderung dazwischen kommt im nächsten fälligen Takt noch einmal.</summary>
    private string UsageMessage(TimeSpan now)
    {
        var usage = _tracker.Usage;
        _sentUsageVersion = usage.Version;
        var bars = usage.Snapshot();
        var wall = _wallClock();
        _usageDeadline = bars.Windows.Where(w => w.ResetsAt > wall).Select(w => w.ResetsAt).Min();
        _usageThrottle.MarkSent(now);
        return HostMessages.Usage(bars);
    }

    /// <summary>usage ist fällig: neue <see cref="UsageState.Version"/> oder ein abgelaufenes Fenster, und die eigene Drossel
    /// erlaubt es (Hauptfenster und Nutzungsfenster).</summary>
    private bool UsageDue(TimeSpan now) =>
        (_tracker.Usage.Version != _sentUsageVersion || UsageWindowExpired()) && _usageThrottle.IsDue(now);

    /// <summary>Der früheste Rücksetzpunkt der gesendeten Fenster ist vorbei: <see cref="UsageState.Snapshot"/> lässt das
    /// Fenster jetzt weg, ohne dass <see cref="UsageState.Version"/> steigt.</summary>
    private bool UsageWindowExpired() => _usageDeadline is { } deadline && _wallClock() > deadline;

    private SessionStateDto SessionState()
    {
        var state = _tracker.SessionState();
        return _hooksActive ? state : state with { Hooks = "off" };
    }

    private static void AddIfChanged(List<string> messages, string json, ref string? sent)
    {
        if (json == sent) return;
        messages.Add(json);
        sent = json;
    }
}
