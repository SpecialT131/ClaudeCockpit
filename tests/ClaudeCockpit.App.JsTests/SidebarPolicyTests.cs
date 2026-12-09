// SidebarPolicyTests.cs – Tests für sidebar-policy.js (Kacheln, Breite, Öffnen/Einklappen, Beschriftung)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class SidebarPolicyTests
{
    private static void Check(string body) => JsModule.Load("sidebar-policy.js").Check(body);

    private const string Helpers = """
        const cfg = { autoOpen: true, autoCloseSeconds: 60, width: 380 };
        const a = (id, state, extra = {}) => ({ id, kind: 'subagent', state, currentSession: true, started: '2026-10-21T10:00:00+02:00', ...extra });
        const snap = (...agents) => ({ agents, workflows: [] });
        const K = 'session-2ccd1790#1';
        const tm = (id, state, x = {}) => a(id, state, { kind: 'teammate', teamKey: K, color: 'blue', ...x });
        const team = (x = {}) => ({ key: K, name: 'session-2ccd1790', members: [], tasks: null, ended: false, currentSession: true, ...x });

        """;

    [Fact]
    public void Von_Hand_geschlossen_bleibt_zu_bis_ein_neuer_Agent_startet() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        eq(p.agents(snap(a('x', 'running')), 0), 'open', 'erste aktive Kachel');
        p.opened(0); p.closed(1000);
        eq(p.agents(snap(a('x', 'running')), 2000), null, 'dieselbe Kachel öffnet nicht wieder');
        eq(p.agents(snap(a('x', 'running'), a('y', 'running')), 3000), 'open', 'neuer Agent öffnet');
        """);

    // Bei offenem Agentenfenster klappt die Leiste nicht von selbst auf; die Kacheln
    // bleiben gemerkt, sonst öffnete sie beim Schließen des Fensters für alle inzwischen gestarteten Agenten.
    [Fact]
    public void Kein_Aufklappen_bei_offenem_Agentenfenster() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.setAgentWindowOpen(true);
        eq(p.agents(snap(a('x', 'running')), 0), null, 'neuer Agent öffnet die Leiste nicht');
        p.setAgentWindowOpen(false);
        eq(p.agents(snap(a('x', 'running')), 1000), null, 'Schließen des Fensters klappt nicht für bekannte auf');
        eq(p.agents(snap(a('x', 'running'), a('y', 'running')), 2000), 'open', 'ein danach gestarteter Agent öffnet wieder');
        """);

    [Fact]
    public void Schließen_des_Fensters_klappt_nicht_für_inzwischen_gestartete_auf() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'running')), 0); p.opened(0); p.closed(100);
        p.setAgentWindowOpen(true);
        eq(p.agents(snap(a('x', 'running'), a('y', 'running'), a('z', 'waiting')), 1000), null, 'y und z starten bei offenem Fenster');
        p.setAgentWindowOpen(false);
        eq(p.agents(snap(a('x', 'running'), a('y', 'running'), a('z', 'waiting')), 2000), null, 'nach dem Schließen bleibt sie zu');
        eq(p.isOpen, false, 'Zustand unverändert');
        """);

    [Fact]
    public void Von_Hand_weiter_möglich_und_Einklappen_wie_bisher() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'running')), 0); p.opened(0);
        p.setAgentWindowOpen(true);
        p.agents(snap(a('x', 'done')), 10000);
        eq(p.tick(69999, false), null, 'vor Ablauf');
        eq(p.tick(70000, false), 'close', 'autoCloseSeconds gilt wie bisher');
        p.closed(70000);
        p.opened(80000);
        eq(p.isOpen, true, 'von Hand öffnen bleibt möglich');
        """);

    [Fact]
    public void Einklappen_erst_nach_Ruhe_und_nicht_während_Bedienung() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'running')), 0); p.opened(0);
        p.agents(snap(a('x', 'done')), 10000);
        eq(p.tick(69999, false), null, 'vor Ablauf');
        eq(p.tick(70000, true), null, 'Maus darüber, Detail offen oder Fokus in der Leiste');
        eq(p.tick(129999, false), null, 'Frist beginnt nach der Bedienung neu');
        eq(p.tick(130000, false), 'close', 'danach zu');
        """);

    [Fact]
    public void Breite_bleibt_zwischen_300_und_600_und_lässt_dem_Terminal_60_Prozent() => Check("""
        eq(sidebarWidth(1920, 380), 380, 'normal');
        eq(sidebarWidth(1920, 700), 600, 'Obergrenze');
        eq(sidebarWidth(1920, 250), 300, 'Untergrenze');
        eq(sidebarWidth(900, 380), 360, '40 Prozent');
        eq(sidebarWidth(600, 380), 240, 'schmales Fenster');
        eq(sidebarWidth(0, 380), 0, 'ohne Fenster');
        eq(sidebarWidth(1920, 'x'), 380, 'ungültig');
        eq(sidebarWidth(1000, 333.6), 334, 'ganzzahlig');
        """);

    [Fact]
    public void Ziehen_nach_links_verbreitert() => Check("""
        eq(dragWidth(380, 1000, 900, 1920), 480, '100 px links');
        eq(dragWidth(380, 1000, 1300, 1920), 300, 'nach rechts bis zur Untergrenze');
        eq(dragWidth(380, 1000, 0, 1920), 600, 'bis zur Obergrenze');
        """);

    [Fact]
    public void Tasten_am_Griff() => Check("""
        eq(keyWidth(380, 'ArrowLeft', false, 1920), 396, 'links');
        eq(keyWidth(380, 'ArrowLeft', true, 1920), 444, 'links groß');
        eq(keyWidth(380, 'ArrowRight', false, 1920), 364, 'rechts');
        eq(keyWidth(380, 'Home', false, 1920), 300, 'Home');
        eq(keyWidth(380, 'End', false, 1920), 600, 'End');
        eq(keyWidth(380, 'End', false, 1000), 400, 'End im schmalen Fenster');
        eq(keyWidth(380, 'a', false, 1920), null, 'andere Taste');
        """);

    [Fact]
    public void Ohne_autoOpen_öffnet_nichts() => Check(Helpers + """
        const p = createSidebarPolicy({ ...cfg, autoOpen: false });
        eq(p.agents(snap(a('x', 'running')), 0), null, 'aus');
        """);

    [Fact]
    public void Fertige_neue_Kachel_öffnet_nicht() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        eq(p.agents(snap(a('x', 'done')), 0), null, 'fertig');
        eq(p.agents(snap(a('x', 'done'), a('y', 'running')), 1000), 'open', 'laufend');
        """);

    [Fact]
    public void Workflow_Agenten_öffnen_nicht_einzeln() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        const wf = { key: 'w1', state: 'running' };
        eq(p.agents({ agents: [], workflows: [wf] }, 0), 'open', 'neuer Lauf');
        eq(p.agents({ agents: [a('x', 'running', { kind: 'workflow-agent', workflowKey: 'w1' })], workflows: [wf] }, 1000), null, 'Agent des Laufs');
        eq(p.agents({ agents: [a('z', 'running', { kind: 'workflow-agent', workflowKey: 'w9' })], workflows: [wf] }, 2000), 'open', 'unbekannter Lauf');
        """);

    [Fact]
    public void Kacheln_der_obersten_Ebene() => Check(Helpers + """
        const t = topLevelTiles({
          workflows: [{ key: 'w1', state: 'running' }],
          agents: [a('x', 'waiting', { kind: 'workflow-agent', workflowKey: 'w1' }), a('y', 'running'), a('y', 'done')],
        });
        eq(t.map(k => [k.key, k.type, k.id, k.state, k.active]),
           [['w:w1', 'workflow', 'w1', 'waiting', true], ['a:y', 'agent', 'y', 'done', false]], 'Kacheln');
        """);

    [Fact]
    public void Ohne_je_einen_Agenten_klappt_von_Hand_Geöffnetes_nicht_ein() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.opened(0);
        eq(p.tick(10000000, false), null, 'keine Kachel');
        """);

    [Fact]
    public void Von_Hand_geöffnet_nach_Ruhe_zählt_neu() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'done')), 0);
        p.opened(500000);
        eq(p.tick(559999, false), null, 'vor Ablauf');
        eq(p.tick(560000, false), 'close', 'nach Ablauf');
        """);

    [Fact]
    public void Neuer_aktiver_Agent_beendet_die_Ruhe() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'running')), 0); p.opened(0);
        p.agents(snap(a('x', 'done')), 10000);
        p.agents(snap(a('x', 'done'), a('y', 'running')), 20000);
        eq(p.tick(1000000, false), null, 'wieder aktiv');
        """);

    [Fact]
    public void autoCloseSeconds_0_klappt_nie_ein() => Check(Helpers + """
        const p = createSidebarPolicy({ ...cfg, autoCloseSeconds: 0 });
        p.agents(snap(a('x', 'done')), 0); p.opened(0);
        eq(p.tick(100000000, false), null, 'nie');
        """);

    [Fact]
    public void Geschlossene_Leiste_meldet_kein_close() => Check(Helpers + """
        const p = createSidebarPolicy(cfg);
        p.agents(snap(a('x', 'done')), 0);
        eq(p.tick(100000000, false), null, 'zu');
        eq(p.isOpen, false, 'isOpen');
        p.opened(1); eq(p.isOpen, true, 'isOpen offen');
        """);

    [Fact]
    public void Konfiguration_mit_Standardwerten() => Check("""
        eq(normalizeSidebarConfig(undefined), SIDEBAR_DEFAULTS, 'leer');
        eq(normalizeSidebarConfig({ autoOpen: false, autoCloseSeconds: 0, width: 450 }), { autoOpen: false, autoCloseSeconds: 0, width: 450 }, 'gültig');
        eq(normalizeSidebarConfig({ width: 'x', autoCloseSeconds: -1, autoOpen: 'ja' }), SIDEBAR_DEFAULTS, 'ungültig');
        eq(SIDEBAR_DEFAULTS, { autoOpen: true, autoCloseSeconds: 60, width: 380 }, 'Standard');
        """);

    // Der Knopf der Statusleiste heißt immer „Seitenleiste“; die Zahl aktiver Agenten steht als Marke daneben.
    [Fact]
    public void Knopf_der_Statusleiste_heisst_Seitenleiste() => Check("""
        eq(sidebarToggleText(0), { label: 'Seitenleiste', title: 'Seitenleiste ein- oder ausklappen: Agenten, Dateien, Nachrichten, Artefakte', count: '' }, 'ohne aktive Agenten');
        eq(sidebarToggleText(1), { label: 'Seitenleiste', title: 'Seitenleiste – 1 Agent aktiv', count: '1' }, 'ein Agent');
        eq(sidebarToggleText(4), { label: 'Seitenleiste', title: 'Seitenleiste – 4 Agenten aktiv', count: '4' }, 'vier Agenten');
        eq([sidebarToggleText(undefined).count, sidebarToggleText(-2).count, sidebarToggleText(NaN).count], ['', '', ''], 'ungültig');
        """);

    [Fact]
    public void Beschriftung_und_Zähler() => Check("""
        eq([agentsTabLabel(0), agentsTabLabel(1), agentsTabLabel(4)], ['Agenten', 'Agenten · 1 aktiv', 'Agenten · 4 aktiv'], 'Reiter (Tooltip, Sprechtext)');
        eq([waitingText(0), waitingText(1), waitingText(2), waitingText(3)], ['', '1 wartet', '2 warten', '3 warten'], 'wartet, nur Wörter');
        """);

    [Fact]
    public void Reiter_der_Seitenleiste_mit_Pfeiltasten() => Check("""
        eq(SIDEBAR_TABS, ['agents', 'files', 'messages', 'artifacts'], 'Reiter');
        eq(sidebarTabKey('agents', 'ArrowRight'), 'files', 'rechts');
        eq(sidebarTabKey('files', 'ArrowRight'), 'messages', 'rechts zu „Nachrichten“');
        eq(sidebarTabKey('messages', 'ArrowRight'), 'artifacts', 'rechts zu „Artefakte“');
        eq(sidebarTabKey('artifacts', 'ArrowRight'), 'agents', 'rechts rundum');
        eq(sidebarTabKey('agents', 'ArrowLeft'), 'artifacts', 'links rundum');
        eq(sidebarTabKey('artifacts', 'ArrowLeft'), 'messages', 'links von „Artefakte“');
        eq(sidebarTabKey('messages', 'ArrowLeft'), 'files', 'links von „Nachrichten“');
        eq(sidebarTabKey('files', 'ArrowLeft'), 'agents', 'links');
        eq(sidebarTabKey('messages', 'Home'), 'agents', 'Pos1');
        eq(sidebarTabKey('agents', 'End'), 'artifacts', 'Ende');
        eq(sidebarTabKey('agents', 'Enter'), null, 'andere Taste');
        eq(sidebarTabKey('unbekannt', 'ArrowRight'), 'files', 'unbekannter Reiter zählt als erster');
        """);

    // Mitglieder eines Teams bilden eine Kachel t:‹teamKey›; die Leiste öffnet beim ersten aktiven
    // Teammate, nicht für jedes weitere Mitglied desselben Teams.
    [Fact]
    public void Team_Kacheln_der_obersten_Ebene() => Check(Helpers + """
        const t = topLevelTiles(snap(tm('t1', 'running'), tm('t2', 'waiting'), a('s1', 'running')), [team()]);
        eq(t.find(k => k.type === 'team'), { key: 't:' + K, type: 'team', id: K, state: 'waiting', active: true, currentSession: true },
           'Team-Kachel mit dem Zustand des dringendsten Mitglieds');
        eq(t.map(k => k.key), ['t:' + K, 'a:s1'], 'keine a:t1/a:t2, a:s1 bleibt');
        const wf = topLevelTiles({ workflows: [{ key: 'w1', state: 'running' }],
          agents: [tm('x', 'running', { kind: 'workflow-agent', workflowKey: 'w1' })] }, [team()]);
        eq(wf.map(k => k.key), ['w:w1'], 'Agent mit teamKey und bekanntem Lauf bleibt beim Lauf');
        const p = createSidebarPolicy(cfg);
        eq(p.agents(snap(tm('t1', 'running')), 0), 'open', 'erstes aktives Teammate öffnet');
        p.opened(0); p.closed(1000);
        eq(p.agents(snap(tm('t1', 'running'), tm('t2', 'running')), 2000), null, 'zweites Mitglied desselben Teams öffnet nicht');
        """);

    [Fact]
    public void Platz_und_Rahmen_aus_dem_Team() => Check(Helpers + """
        // Platz nach TeamDto.currentSession (nach /clear tragen die Mitglieder false, das Team bleibt true; N3, L-C19).
        const cleared = [tm('t1', 'running', { currentSession: false }), tm('t2', 'idle', { currentSession: false })];
        eq(topLevelTiles(snap(...cleared), [team()])[0].currentSession, true, 'Team bekannt: Platz nach dem Team');
        eq(topLevelTiles(snap(...cleared), [team({ currentSession: false })])[0].currentSession, false, 'Team einer früheren Sitzung');
        eq(topLevelTiles(snap(...cleared))[0].currentSession, false, 'ohne teams: die Mitglieder');
        eq(topLevelTiles(snap(tm('t1', 'running', { currentSession: false }), tm('t2', 'idle')))[0].currentSession, true,
           'ohne teams: ein aktuelles Mitglied genügt');
        // Stufen-Review B, Punkt 3 (L-C12, P-C1): ein Team mit Aufgaben ohne Mitglieds-Kachel erscheint als Rahmen.
        const tasks = { items: [], allDone: true, total: 2 };
        eq(topLevelTiles(snap(a('s1', 'running')), [team({ tasks, currentSession: false })]),
           [{ key: 'a:s1', type: 'agent', id: 's1', state: 'running', active: true, currentSession: true },
            { key: 't:' + K, type: 'team', id: K, state: 'running', active: false, currentSession: false }],
           'nach den Agenten, Zustand läuft, öffnet die Leiste nie');
        eq(topLevelTiles(snap(a('s1', 'running')), [team()]).map(k => k.key), ['a:s1'], 'ohne Aufgaben und ohne Mitglied kein Rahmen');
        eq(topLevelTiles(snap(tm('t1', 'idle')), [team({ tasks })]).map(k => [k.key, k.state]), [['t:' + K, 'idle']],
           'mit Mitglied gilt dessen Zustand');
        """);

    [Fact]
    public void Seitenleiste_englisch() => JsModule.LoadWithQuery("?lang=en", "sidebar-policy.js").Check("""
        eq([agentsTabLabel(0), agentsTabLabel(3)], ['Agents', 'Agents · 3 active'], 'Reiter');
        eq(sidebarToggleText(0), { label: 'Sidebar', title: 'Show or hide the sidebar: agents, files, messages, artifacts', count: '' }, 'Knopf ohne Agenten');
        eq([sidebarToggleText(1).title, sidebarToggleText(4).title, sidebarToggleText(4).count], ['Sidebar – 1 agent active', 'Sidebar – 4 agents active', '4'], 'Knopf mit Agenten');
        eq(waitingText(2), '2 waiting', 'wartend');
        """);
}
