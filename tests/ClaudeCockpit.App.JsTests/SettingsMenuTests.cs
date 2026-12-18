// SettingsMenuTests.cs – Tests für settings-menu.js mit Schein-Knopf und Schein-Menü
// Zweck: prüft die reine Funktion settingsMenuItems (Gruppe „Farbschema“ mit drei Einträgen, Haken beim wirksamen
//        Farbschema, ein anderer Wert gilt als system; Trenner; „Alle Einstellungen: config.json im Editor öffnen“) und
//        createSettingsMenu ohne Fenster: Klick öffnet über dem Knopf, ein zweiter Klick schließt; Eingabetaste
//        öffnet mit dem keydown als Auslöser (Fokus zurück auf „⚙“), eine Wiederholung tut nichts; eine Wahl setzt das
//        Farbschema zuerst in der Seite (setTheme) und schickt dann set-theme, „config.json“ schickt open-config; die
//        Einträge entstehen bei jedem Öffnen neu aus getTheme. Das Menü
//        selbst (Tasten, Lage, Fokus beim Schließen) prüfen ContextMenuTests; Knopf und Menü im echten WebView2 der
//        Rauchtest kf-farbschema.ps1. „Artefakte im Cockpit zeigen
//        (claude.ai)“ mit Haken und „claude.ai im Cockpit: abmelden und Daten löschen“.
// Stand: 2026-12-17
namespace ClaudeCockpit.App.JsTests;

public sealed class SettingsMenuTests
{
    private const string Fake = """
        class FakeElement {
          constructor(tag) { this.tagName = tag.toUpperCase(); this.listeners = {}; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ type, target: this, prevented: false, ctrlKey: false, altKey: false, shiftKey: false,
              metaKey: false, isComposing: false, repeat: false, preventDefault() { this.prevented = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          focus() { document.activeElement = this; }
        }
        globalThis.document = { activeElement: null };
        const terminal = new FakeElement('textarea');
        const button = new FakeElement('button');
        // Schein-Menü (context-menu.js): merkt open und close, isOpen nach dem letzten Aufruf.
        const log = [];
        let menuOpen = false;
        const menu = {
          open: spec => { log.push(['open', spec]); menuOpen = true; return true; },
          close: trigger => { log.push(['close', trigger ? trigger.type : 'ohne']); menuOpen = false; },
          isOpen: () => menuOpen,
        };
        const calls = [];
        let theme = 'system';
        const settings = createSettingsMenu({
          button, menu,
          send: (type, fields) => calls.push(['send', type, fields]),
          getTheme: () => theme,
          setTheme: value => { calls.push(['setTheme', value]); theme = value; },
        });
        const opens = () => log.filter(x => x[0] === 'open').map(x => x[1]);
        const lastSpec = () => opens().at(-1);
        const checked = spec => spec.items.filter(item => item.checked === true).map(item => item.id);

        """;

    private static void Check(string body) => JsModule.Load("settings-menu.js").Check(Fake + body);

    [Fact]
    public void Einträge_mit_Haken_nach_dem_Farbschema() => Check("""
        eq(settingsMenuItems('dark'), [
          { kind: 'heading', label: 'Farbschema' },
          { id: 'theme:system', label: 'Wie Windows', kind: 'radio', checked: false },
          { id: 'theme:dark', label: 'Dunkel', kind: 'radio', checked: true },
          { id: 'theme:light', label: 'Hell', kind: 'radio', checked: false },
          { kind: 'separator' },
          { id: 'artifacts-in-app', label: 'Artefakte im Cockpit anzeigen', kind: 'check', checked: false },
          { id: 'tasks-mcp', label: 'Aufgaben für Claude freigeben (MCP)', kind: 'check', checked: false,
            title: 'Wirkt ab dem nächsten Start eines Cockpits; eine laufende Sitzung behält ihren Stand.' },
          { kind: 'separator' },
          { id: 'artifact-view-signout', label: 'claude.ai im Cockpit: abmelden und Daten löschen' },
          { id: 'open-config', label: 'Alle Einstellungen: config.json im Editor öffnen' },
        ], 'dark: Gruppe, drei Einträge, Haken nur bei „Dunkel“, Trenner, Anzeige claude.ai (Stufe B), Trenner, config.json');
        const marks = value => settingsMenuItems(value).filter(item => item.checked === true).map(item => item.id);
        eq([marks('system'), marks('light')], [['theme:system'], ['theme:light']], 'system und light');
        eq([marks(undefined), marks('Dark'), marks(null), marks(''), marks(1)],
           [['theme:system'], ['theme:system'], ['theme:system'], ['theme:system'], ['theme:system']],
           'fehlend, andere Schreibweise oder unbekannt: gilt als system (Standard, Spezifikation 6)');
        """);

    [Fact]
    public void Klick_öffnet_über_dem_Knopf_ein_zweiter_schließt() => Check("""
        terminal.focus();
        const click = button.fire('click', { detail: 1 });
        eq(opens().length, 1, 'Klick öffnet');
        const spec = lastSpec();
        eq([spec.anchor === button, spec.opener === button, spec.point, spec.via, spec.key, spec.restore === terminal, typeof spec.onChoose],
           [true, true, null, 'pointer', null, true, 'function'],
           'über dem Knopf (anchor, opener), ohne Punkt, Maus; Fokus vorher im Terminal als restore (zurück über onClosed, P3)');
        eq(spec.items, settingsMenuItems('system'), 'Einträge aus dem wirksamen Farbschema');
        eq(click.prevented, false, 'Klick bleibt unberührt');
        button.fire('click', { detail: 1 });
        eq([log.length, log.at(-1)], [2, ['close', 'click']], 'zweiter Klick bei offenem Menü: close mit dem Klick, kein neues open');
        button.fire('click', { detail: 1 });
        eq(opens().length, 2, 'danach öffnet ein Klick wieder');
        """);

    [Fact]
    public void Eingabetaste_öffnet_mit_der_Taste_als_Auslöser() => Check("""
        button.focus();
        const down = button.fire('keydown', { key: 'Enter', code: 'Enter' });
        const spec = lastSpec();
        eq([opens().length, spec.via, spec.key === down, spec.restore === button, spec.anchor === button, spec.point, down.prevented],
           [1, 'keyboard', true, true, true, null, true],
           'Eingabetaste: via keyboard, key = das keydown, Fokus zurück auf „⚙“ (restore = Knopf), kein Klick des Browsers');
        button.fire('keydown', { key: 'Enter', code: 'Enter', repeat: true });
        eq(log.length, 1, 'Wiederholung: nichts (weder open noch close)');
        button.fire('keydown', { key: 'Enter', code: 'Enter', ctrlKey: true });
        eq(log.length, 1, 'Strg+Eingabe: nichts');
        """);

    [Fact]
    public void Wahl_setzt_das_Farbschema_sofort_und_schickt_set_theme() => Check("""
        button.fire('click', { detail: 1 });
        lastSpec().onChoose('theme:light', { type: 'click' });
        eq(calls, [['setTheme', 'light'], ['send', 'set-theme', { theme: 'light' }]],
           'erst in der Seite (setTheme), dann set-theme an den Host');
        calls.length = 0;
        button.fire('click', { detail: 1 });
        lastSpec().onChoose('theme:system');
        lastSpec().onChoose('theme:dark');
        eq(calls, [['setTheme', 'system'], ['send', 'set-theme', { theme: 'system' }], ['setTheme', 'dark'], ['send', 'set-theme', { theme: 'dark' }]],
           'system und dark ebenso');
        calls.length = 0;
        lastSpec().onChoose('theme:blau');
        lastSpec().onChoose('theme:');
        lastSpec().onChoose('unbekannt');
        lastSpec().onChoose(undefined);
        eq(calls, [], 'unbekannte Einträge: nichts');
        """);

    [Fact]
    public void config_json_öffnen_schickt_open_config() => Check("""
        button.fire('click', { detail: 1 });
        lastSpec().onChoose('open-config', { type: 'keydown' });
        eq(calls, [['send', 'open-config', {}]], 'nur open-config ohne Pfad (den kennt nur der Host), kein setTheme');
        """);

    [Fact]
    public void Haken_folgt_dem_wirksamen_Farbschema() => Check("""
        theme = 'light';
        button.fire('click', { detail: 1 });
        eq(checked(lastSpec()), ['theme:light'], 'light aus config');
        button.fire('click', { detail: 1 });
        theme = 'dark';
        button.fire('click', { detail: 1 });
        eq(checked(lastSpec()), ['theme:dark'], 'Datei geändert (neues config): der Haken folgt beim nächsten Öffnen');
        lastSpec().onChoose('theme:system');
        button.fire('click', { detail: 1 });
        button.fire('click', { detail: 1 });
        eq(checked(lastSpec()), ['theme:system'], 'nach einer Wahl sofort die Wahl');
        theme = undefined;
        button.fire('click', { detail: 1 });
        button.fire('click', { detail: 1 });
        eq(checked(lastSpec()), ['theme:system'], 'ohne Wert: „Wie Windows“');
        """);

    // „Artefakte im Cockpit anzeigen“ als
    // Eintrag mit Haken (menuitemcheckbox) nach config.sidebar.artifactsInApp bzw. der letzten Wahl; eine Wahl merkt den neuen
    // Wert in der Seite und schickt artifacts-in-app { on }. „claude.ai im Cockpit: abmelden und Daten löschen“ steht immer
    // im Menü und schickt artifact-view-signout ohne Rückfrage.
    private const string FakeInApp = """
        let inApp = false;
        const inAppCalls = [];
        const log2 = [];
        let open2 = false;
        const menu2 = {
          open: spec => { log2.push(spec); open2 = true; return true; },
          close: () => { open2 = false; },
          isOpen: () => open2,
        };
        const button2 = new FakeElement('button');
        createSettingsMenu({
          button: button2, menu: menu2,
          send: (type, fields) => inAppCalls.push(['send', type, fields]),
          getTheme: () => 'system',
          setTheme: () => {},
          getArtifactsInApp: () => inApp,
          setArtifactsInApp: on => { inAppCalls.push(['set', on]); inApp = on; },
        });
        const item = (spec, id) => spec.items.find(i => i.id === id);

        """;

    [Fact]
    public void Anzeige_claude_ai_mit_Haken_schickt_artifacts_in_app() => Check(FakeInApp + """
        button2.fire('click', { detail: 1 });
        eq(item(log2.at(-1), 'artifacts-in-app'), { id: 'artifacts-in-app', label: 'Artefakte im Cockpit anzeigen', kind: 'check', checked: false },
           'aus: Eintrag ohne Haken');
        log2.at(-1).onChoose('artifacts-in-app', { type: 'click' });
        eq(inAppCalls, [['set', true], ['send', 'artifacts-in-app', { on: true }]], 'Wahl: erst in der Seite, dann artifacts-in-app { on: true }');
        open2 = false;
        button2.fire('click', { detail: 1 });
        eq(item(log2.at(-1), 'artifacts-in-app').checked, true, 'nach der Wahl mit Haken');
        inAppCalls.length = 0;
        log2.at(-1).onChoose('artifacts-in-app', { type: 'keydown' });
        eq(inAppCalls, [['set', false], ['send', 'artifacts-in-app', { on: false }]], 'zweite Wahl schaltet aus');
        eq(settingsMenuItems('system', true).find(i => i.id === 'artifacts-in-app').checked, true, 'Haken aus dem Wert');
        eq([settingsMenuItems('system', 'true'), settingsMenuItems('system', 1)].map(items => items.find(i => i.id === 'artifacts-in-app').checked),
           [false, false], 'nur true gilt als an');
        """);

    [Fact]
    public void Abmelden_steht_immer_im_Menue_und_schickt_artifact_view_signout() => Check(FakeInApp + """
        for (const on of [false, true]) {
          eq(settingsMenuItems('dark', on).some(i => i.id === 'artifact-view-signout' && i.label === 'claude.ai im Cockpit: abmelden und Daten löschen'),
             true, `Eintrag mit artifactsInApp ${on} (R-P7)`);
        }
        button2.fire('click', { detail: 1 });
        log2.at(-1).onChoose('artifact-view-signout', { type: 'click' });
        eq(inAppCalls, [['send', 'artifact-view-signout', {}]], 'Wahl: artifact-view-signout ohne Felder, sonst nichts');
        """);

    // „Aufgaben für Claude freigeben (MCP)“ mit Haken und Tooltip nach config.sidebar.tasksMcp.
    private const string FakeMcp = """
        let mcp = false;
        const mcpCalls = [];
        const log3 = [];
        let open3 = false;
        const button3 = new FakeElement('button');
        createSettingsMenu({
          button: button3, menu: { open: spec => { log3.push(spec); open3 = true; return true; }, close: () => { open3 = false; }, isOpen: () => open3 },
          send: (type, fields) => mcpCalls.push(['send', type, fields]),
          getTheme: () => 'system', setTheme: () => {},
          getTasksMcp: () => mcp,
          setTasksMcp: on => { mcpCalls.push(['set', on]); mcp = on; },
        });

        """;

    [Fact]
    public void Eintrag_Aufgaben_fuer_Claude_mit_Haken_und_Tooltip() => Check(FakeMcp + """
        const tip = 'Wirkt ab dem nächsten Start eines Cockpits; eine laufende Sitzung behält ihren Stand.';
        eq(settingsMenuItems('system', false, false).find(i => i.id === 'tasks-mcp'),
           { id: 'tasks-mcp', label: 'Aufgaben für Claude freigeben (MCP)', kind: 'check', checked: false, title: tip }, 'aus');
        eq(settingsMenuItems('system', false, true).find(i => i.id === 'tasks-mcp').checked, true, 'an');
        eq([settingsMenuItems('system', false, 'true'), settingsMenuItems('system', false, 1)].map(items => items.find(i => i.id === 'tasks-mcp').checked),
           [false, false], 'nur true gilt als an');
        const ids = settingsMenuItems('system', false, false).map(i => i.id ?? i.kind);
        eq(ids.slice(-5), ['artifacts-in-app', 'tasks-mcp', 'separator', 'artifact-view-signout', 'open-config'], 'Schalter zusammen, Trenner, dann die Befehle (R11-9)');
        """);

    [Fact]
    public void Wahl_schaltet_um_und_sendet_tasks_mcp() => Check(FakeMcp + """
        button3.fire('click', { detail: 1 });
        eq(log3.at(-1).items.find(i => i.id === 'tasks-mcp').checked, false, 'zuerst ohne Haken');
        log3.at(-1).onChoose('tasks-mcp', { type: 'click' });
        eq(mcpCalls, [['set', true], ['send', 'tasks-mcp', { on: true }]], 'erst in der Seite, dann tasks-mcp { on: true }');
        open3 = false;
        button3.fire('click', { detail: 1 });
        eq(log3.at(-1).items.find(i => i.id === 'tasks-mcp').checked, true, 'nach der Wahl mit Haken');
        mcpCalls.length = 0;
        log3.at(-1).onChoose('tasks-mcp', { type: 'keydown' });
        eq(mcpCalls, [['set', false], ['send', 'tasks-mcp', { on: false }]], 'zweite Wahl schaltet aus');
        """);

    // „Statistik für Claude freigeben (MCP)“ direkt unter „Aufgaben für Claude …“;
    // Wert über options.statsMcp, ohne diese Option (undefined) bleibt das Menü wie es war.
    private const string FakeStats = """
        let stats = false;
        const statsCalls = [];
        const logS = [];
        let openS = false;
        const buttonS = new FakeElement('button');
        createSettingsMenu({
          button: buttonS, menu: { open: spec => { logS.push(spec); openS = true; return true; }, close: () => { openS = false; }, isOpen: () => openS },
          send: (type, fields) => statsCalls.push(['send', type, fields]),
          getTheme: () => 'system', setTheme: () => {},
          getStatsMcp: () => stats,
          setStatsMcp: on => { statsCalls.push(['set', on]); stats = on; },
        });

        """;

    [Fact]
    public void Eintrag_Statistik_fuer_Claude_unter_den_Aufgaben_mit_Haken_und_Zusatz() => Check(FakeStats + """
        const tip = 'Claude sieht dann auf Anfrage Zahlen, Namen und Pfade aller Projekte. Wirkt ab dem nächsten Start eines Cockpits; eine laufende Sitzung behält ihren Stand.';
        const item = on => settingsMenuItems('system', false, false, { statsMcp: on }).find(i => i.id === 'stats-mcp');
        eq(item(false), { id: 'stats-mcp', label: 'Statistik für Claude freigeben (MCP)', kind: 'check', checked: false, title: tip }, 'aus');
        eq(item(true).checked, true, 'an');
        eq([item('true').checked, item(1).checked], [false, false], 'nur true gilt als an');
        const ids = settingsMenuItems('system', false, false, { statsMcp: false }).map(i => i.id ?? i.kind);
        eq(ids.slice(-6), ['artifacts-in-app', 'tasks-mcp', 'stats-mcp', 'separator', 'artifact-view-signout', 'open-config'], 'direkt unter „Aufgaben für Claude“');
        eq(settingsMenuItems('system').some(i => i.id === 'stats-mcp'), false, 'ohne die Option (undefined) kein Eintrag');
        const base = settingsMenuItems('dark', true, true, { prerequisites: true });
        const withStats = settingsMenuItems('dark', true, true, { prerequisites: true, statsMcp: true }).filter(i => i.id !== 'stats-mcp');
        eq(withStats, base, 'alle übrigen Einträge unverändert');
        """);

    [Fact]
    public void Wahl_schaltet_um_und_sendet_stats_mcp() => Check(FakeStats + """
        buttonS.fire('click', { detail: 1 });
        eq(logS.at(-1).items.find(i => i.id === 'stats-mcp').checked, false, 'zuerst ohne Haken');
        logS.at(-1).onChoose('stats-mcp', { type: 'click' });
        eq(statsCalls, [['set', true], ['send', 'stats-mcp', { on: true }]], 'erst in der Seite, dann stats-mcp { on: true }');
        openS = false;
        buttonS.fire('click', { detail: 1 });
        eq(logS.at(-1).items.find(i => i.id === 'stats-mcp').checked, true, 'nach der Wahl mit Haken');
        statsCalls.length = 0;
        logS.at(-1).onChoose('stats-mcp', { type: 'keydown' });
        eq(statsCalls, [['set', false], ['send', 'stats-mcp', { on: false }]], 'zweite Wahl schaltet aus');
        """);

    [Fact]
    public void Ohne_Getter_fuer_Statistik_kein_Eintrag() => Check("""
        const b = new FakeElement('button');
        let o = false;
        const specs = [];
        createSettingsMenu({ button: b, menu: { open: s => { specs.push(s); o = true; return true; }, close() { o = false; }, isOpen: () => o },
          send: () => {}, getTheme: () => 'dark', setTheme: () => {} });
        b.fire('click', { detail: 1 });
        eq(specs[0].items.some(i => i.id === 'stats-mcp'), false, 'ohne getStatsMcp kein Eintrag');
        """);

    [Fact]   // „Anleitung …“ nach dem Abmelden, vor „Voraussetzungen …“
    public void Menue_mit_Anleitung_vor_Voraussetzungen() => Check("""
        const ids = settingsMenuItems('system', false, false, { prerequisites: true, guide: true }).map(i => i.id ?? i.kind);
        eq(ids.slice(-5), ['artifact-view-signout', 'separator', 'guide', 'prerequisites', 'open-config'], 'Reihenfolge mit Anleitung');
        eq(settingsMenuItems('system', false, false, { guide: true }).find(i => i.id === 'guide').label, 'Anleitung …', 'Wortlaut');
        eq(settingsMenuItems('system', false, false, { prerequisites: true }).some(i => i.id === 'guide'), false, 'ohne guide wie bisher');
        eq(settingsMenuItems('system').some(i => i.id === 'guide'), false, 'Standard ohne Eintrag');
        """);

    [Fact]
    public void Wahl_Anleitung_ruft_onGuide_ohne_Nachricht() => Check("""
        const b = new FakeElement('button');
        let o = false;
        const specs = [];
        const asked = [];
        const sends = [];
        createSettingsMenu({ button: b, menu: { open: s => { specs.push(s); o = true; return true; }, close() { o = false; }, isOpen: () => o },
          send: (type) => sends.push(type), getTheme: () => 'dark', setTheme: () => {}, onGuide: t => asked.push(t ? t.type : 'ohne') });
        b.fire('click', { detail: 1 });
        eq(specs[0].items.some(i => i.id === 'guide'), true, 'Eintrag mit Rückruf');
        specs[0].onChoose('guide', { type: 'keydown' });
        eq([asked, sends], [['keydown'], []], 'Rückruf mit Auslöser, keine Nachricht an den Host');
        const c = new FakeElement('button');
        const specs2 = [];
        createSettingsMenu({ button: c, menu: { open: s => { specs2.push(s); return true; }, close() {}, isOpen: () => false },
          send: () => {}, getTheme: () => 'dark', setTheme: () => {} });
        c.fire('click', { detail: 1 });
        eq(specs2[0].items.some(i => i.id === 'guide'), false, 'ohne Rückruf kein Eintrag');
        """);

    [Fact]
    public void Ohne_Getter_gilt_aus() => Check("""
        const sends = [];
        const b = new FakeElement('button');
        let o = false;
        const specs = [];
        createSettingsMenu({ button: b, menu: { open: s => { specs.push(s); o = true; return true; }, close() { o = false; }, isOpen: () => o },
          send: (type, fields) => sends.push([type, fields]), getTheme: () => 'dark', setTheme: () => {} });
        b.fire('click', { detail: 1 });
        eq(specs[0].items.find(i => i.id === 'artifacts-in-app').checked, false, 'ohne getArtifactsInApp: aus');
        specs[0].onChoose('artifacts-in-app');
        eq(sends, [['artifacts-in-app', { on: true }]], 'Wahl schickt an, auch ohne setArtifactsInApp');
        """);

    [Fact]   // „Voraussetzungen …“ nur in der Zentrale, vor „config.json“
    public void Voraussetzungen_nur_mit_eigenem_Rueckruf() => Check("""
        eq(settingsMenuItems('dark').some(i => i.id === 'prerequisites'), false, 'Cockpit: kein Eintrag');
        const ids = settingsMenuItems('dark', false, false, { prerequisites: true }).map(i => i.id ?? i.kind);
        eq(ids.slice(-4), ['separator', 'artifact-view-signout', 'prerequisites', 'open-config'], 'Befehle nach dem Trenner, Voraussetzungen vor config.json');
        eq(settingsMenuItems('dark', false, false, { prerequisites: true }).find(i => i.id === 'prerequisites').label, 'Voraussetzungen …', 'Wortlaut');
        const b = new FakeElement('button');
        let o = false;
        const specs = [];
        const asked = [];
        const sends = [];
        createSettingsMenu({ button: b, menu: { open: s => { specs.push(s); o = true; return true; }, close() { o = false; }, isOpen: () => o },
          send: (type, fields) => sends.push(type), getTheme: () => 'dark', setTheme: () => {}, onPrerequisites: t => asked.push(t ? t.type : 'ohne') });
        b.fire('click', { detail: 1 });
        eq(specs[0].items.some(i => i.id === 'prerequisites'), true, 'mit Rückruf im Menü');
        specs[0].onChoose('prerequisites', { type: 'click' });
        eq([asked, sends], [['click'], []], 'öffnet den Dialog der Seite, keine Nachricht an den Host');
        b.fire('click', { detail: 1 });
        """);

    // „Farben des Terminals“ und „Fokus-Ansicht“ – nur mit den Optionen termScheme
    // und focusView (Hauptseite); ohne sie bleibt das Menü, wie es war (Gegenprobe: Zentrale).
    private const string FakeLook = """
        const lookCalls = [];
        let scheme = 'werkbank';
        let focus = false;
        let openL = false;
        const logL = [];
        const buttonL = new FakeElement('button');
        createSettingsMenu({
          button: buttonL,
          menu: { open: s => { logL.push(s); openL = true; return true; }, close() { openL = false; }, isOpen: () => openL },
          send: (type, fields) => lookCalls.push(['send', type, fields]),
          getTheme: () => 'dark', setTheme: () => {},
          getTermScheme: () => scheme, setTermScheme: v => { lookCalls.push(['setTermScheme', v]); scheme = v; },
          getFocusView: () => focus, setFocusView: v => { lookCalls.push(['setFocusView', v]); focus = v; },
        });

        """;

    [Fact]
    public void Terminal_Aussehen_Einträge_an_ihrer_Stelle() => Check("""
        const look = { termScheme: 'werkbank', focusView: false };
        const items = settingsMenuItems('dark', false, false, look);
        eq(items.slice(0, 11).map(i => i.id ?? i.label ?? i.kind), [
          'Farbschema', 'theme:system', 'theme:dark', 'theme:light', 'separator',
          'Farben des Terminals', 'term-scheme:werkbank', 'term-scheme:windows', 'separator', 'focus-view', 'artifacts-in-app'], 'Reihenfolge: Schalter zusammen');
        eq(items.find(i => i.id === 'term-scheme:werkbank'), { id: 'term-scheme:werkbank', label: 'Werkbank', kind: 'radio', checked: true }, 'Werkbank');
        eq(items.find(i => i.id === 'term-scheme:windows'), { id: 'term-scheme:windows', label: 'Windows Terminal', kind: 'radio', checked: false }, 'Windows Terminal');
        eq(items.find(i => i.id === 'focus-view'),
           { id: 'focus-view', label: 'Fokus-Ansicht: nur Antworten, Bearbeitungen eingeklappt', kind: 'check', checked: false }, 'Fokus-Ansicht');
        eq(items.slice(11).map(i => i.id ?? i.kind), ['tasks-mcp', 'separator', 'artifact-view-signout', 'open-config'], 'Rest: Schalter, Trenner, Befehle');
        const win = settingsMenuItems('dark', false, false, { termScheme: 'windows', focusView: true });
        eq([win.find(i => i.id === 'term-scheme:windows').checked, win.find(i => i.id === 'term-scheme:werkbank').checked, win.find(i => i.id === 'focus-view').checked],
           [true, false, true], 'Haken folgt den Werten');
        const odd = settingsMenuItems('dark', false, false, { termScheme: 'xyz', focusView: 'true' });
        eq([odd.find(i => i.id === 'term-scheme:werkbank').checked, odd.find(i => i.id === 'focus-view').checked], [true, false],
           'Unbekanntes Schema gilt als werkbank, nur true gilt als an');
        eq(settingsMenuItems('dark', false, false, { prerequisites: true }), settingsMenuItems('dark', false, false, { prerequisites: true, termScheme: undefined, focusView: undefined }),
           'Gegenprobe: ohne die Optionen das heutige Menü');
        eq(settingsMenuItems('dark').some(i => i.id === 'focus-view' || String(i.id).startsWith('term-scheme:')), false, 'heutiges Menü ohne die neuen Einträge');
        """);

    [Fact]
    public void Wahl_des_Schemas_setzt_es_sofort_und_schickt_set_term_scheme() => Check(FakeLook + """
        buttonL.fire('click', { detail: 1 });
        eq(logL.at(-1).items.find(i => i.id === 'term-scheme:werkbank').checked, true, 'zuerst Werkbank');
        logL.at(-1).onChoose('term-scheme:windows', { type: 'click' });
        eq(lookCalls, [['setTermScheme', 'windows'], ['send', 'set-term-scheme', { scheme: 'windows' }]], 'erst in der Seite, dann an den Host');
        openL = false;
        buttonL.fire('click', { detail: 1 });
        eq(logL.at(-1).items.find(i => i.id === 'term-scheme:windows').checked, true, 'nach der Wahl mit Haken');
        lookCalls.length = 0;
        logL.at(-1).onChoose('term-scheme:blau');
        logL.at(-1).onChoose('term-scheme:');
        eq(lookCalls, [], 'unbekanntes Schema: nichts');
        """);

    [Fact]
    public void Wahl_der_Fokus_Ansicht_schaltet_um_und_schickt_focus_view() => Check(FakeLook + """
        buttonL.fire('click', { detail: 1 });
        logL.at(-1).onChoose('focus-view', { type: 'click' });
        eq(lookCalls, [['setFocusView', true], ['send', 'focus-view', { on: true }]], 'an');
        lookCalls.length = 0;
        logL.at(-1).onChoose('focus-view', { type: 'keydown' });
        eq(lookCalls, [['setFocusView', false], ['send', 'focus-view', { on: false }]], 'zweite Wahl: aus');
        """);

    [Fact]
    public void Ohne_Getter_der_neuen_Optionen_bleibt_das_Menü_wie_es_war() => Check("""
        button.fire('click', { detail: 1 });
        eq(lastSpec().items, settingsMenuItems('system'), 'ohne getTermScheme und getFocusView keine neuen Einträge');
        lastSpec().onChoose('focus-view');
        lastSpec().onChoose('term-scheme:windows');
        eq(calls.filter(c => c[1] === 'focus-view' || c[1] === 'set-term-scheme').length, 2, 'Wahl schickt auch ohne Setter');
        """);

    // ---------- Englisch ----------

    private static void CheckEn(string body) => JsModule.LoadWithQuery("?lang=en", "settings-menu.js").Check(Fake + body);

    [Fact]
    public void Menue_englisch() => CheckEn("""
        const items = settingsMenuItems('dark', true, false,
          { guide: true, prerequisites: true, termScheme: 'windows', focusView: false, statsMcp: false });
        eq(items.map(i => i.id ?? i.kind), ['heading', 'theme:system', 'theme:dark', 'theme:light', 'separator', 'heading',
          'term-scheme:werkbank', 'term-scheme:windows', 'separator', 'focus-view', 'artifacts-in-app', 'tasks-mcp', 'stats-mcp',
          'separator', 'artifact-view-signout', 'separator', 'guide', 'prerequisites', 'open-config'], 'Kennungen unverändert');
        eq(items.filter(i => i.kind !== 'separator').map(i => i.label), ['Color scheme', 'Same as Windows', 'Dark', 'Light',
          'Terminal colors', 'Workbench', 'Windows Terminal', 'Focus view: answers only, edits collapsed',
          'Show artifacts in the Cockpit', 'Share tasks with Claude (MCP)', 'Share statistics with Claude (MCP)',
          'claude.ai in the Cockpit: sign out and delete data', 'Guide…', 'Prerequisites…',
          'All settings: open config.json in the editor'], 'Beschriftungen');
        for (const i of items) for (const t of [i.label, i.title])
          eq(/[äöüßÄÖÜ„“]/.test(t ?? ''), false, 'kein Deutsch: ' + (i.id ?? i.kind));
        eq(items.find(i => i.id === 'tasks-mcp').title, 'Takes effect the next time a Cockpit starts; a running session keeps its current state.', 'Tooltip Aufgaben');
        eq(items.find(i => i.id === 'stats-mcp').title.startsWith('Claude then sees'), true, 'Tooltip Statistik');
        """);

    [Fact]
    public void Menue_deutsch_ohne_Query_unveraendert() => Check("""
        const items = settingsMenuItems('system', false, false, { guide: true, prerequisites: true, statsMcp: false });
        eq(items.filter(i => i.kind !== 'separator').map(i => i.label), ['Farbschema', 'Wie Windows', 'Dunkel', 'Hell',
          'Artefakte im Cockpit anzeigen', 'Aufgaben für Claude freigeben (MCP)', 'Statistik für Claude freigeben (MCP)',
          'claude.ai im Cockpit: abmelden und Daten löschen', 'Anleitung …', 'Voraussetzungen …',
          'Alle Einstellungen: config.json im Editor öffnen'], 'deutsche Beschriftungen');
        """);

    /// <summary>Die Namen der Einstellungen in den Meldungen (SettingsTexts.*.cs) lauten wie im Menü ⚙.</summary>
    [Theory]
    [InlineData("de", "De", "„([^“]+)“")]
    [InlineData("en", "En", "[\\\\]\"([^\"\\\\]+)[\\\\]\"")]
    public void Namen_der_Einstellungen_gleich_in_Menue_und_Meldung(string lang, string suffix, string pattern)
    {
        var source = File.ReadAllText(SymbolCouplingTests.Combine($"src/ClaudeCockpit.Core/Texts/SettingsTexts.{suffix}.cs"));
        var names = System.Text.RegularExpressions.Regex.Matches(source, pattern).Select(m => m.Groups[1].Value).ToList();
        var js = JsModule.LoadWithQuery("?lang=" + lang, "settings-menu.js");
        var labels = js.Evaluate(
            "settingsMenuItems('system', false, false, { statsMcp: false }).filter(i => i.kind === 'check').map(i => i.label).join('|')")
            .ToString().Split('|');
        Assert.Equal(3, labels.Length);
        foreach (var label in labels)
        {
            var name = label.EndsWith(" (MCP)", StringComparison.Ordinal) ? label[..^" (MCP)".Length] : label;
            Assert.True(names.Contains(name), $"„{name}“ steht nicht in SettingsTexts.{suffix}.cs (gefunden: {string.Join(" | ", names)})");
        }
    }

    // Gruppe „Updates“ zwischen den Schaltern und den Befehlen.
    private const string UpdateView = """
        const view = (o = {}) => ({ enabled: true, disabled: null, installed: '1.5.0', phase: 'none', version: null, excerpt: '',
          hasReleasePage: false, reason: null, lastCheckAt: null, lastCheckOutcome: null, lastCheckHttpStatus: null,
          checking: false, autoCheck: true, canCheckNow: true, ...o });
        const noon = new Date(2026, 11, 17, 12, 0);

        """;

    [Fact]
    public void Update_Gruppe_steht_vor_dem_Trenner_der_Befehle() => Check(UpdateView + """
        const plain = settingsMenuItems('dark', false, false);
        const withUpdate = settingsMenuItems('dark', false, false, { update: view(), now: noon });
        const ids = items => items.map(i => i.id ?? i.kind);
        eq(ids(withUpdate).slice(0, 8), ids(plain).slice(0, 8), 'bis zu den Schaltern unverändert');
        const sign = ids(withUpdate).indexOf('artifact-view-signout');
        eq(ids(withUpdate).slice(sign - 7, sign + 2), ['tasks-mcp', 'separator', 'heading', 'note', 'update-auto', 'update-check-now', 'separator', 'artifact-view-signout', 'open-config'].slice(0, 9),
           'Schalter, Trenner, Updates, Trenner, Befehle');
        eq(ids(withUpdate).filter(x => x === 'separator').length, ids(plain).filter(x => x === 'separator').length + 1, 'ein Trenner mehr');
        eq(settingsMenuItems('dark', false, false, { update: null, now: noon }), plain, 'ohne Nachricht keine Gruppe');
        eq(settingsMenuItems('dark', false, false, { update: undefined }), plain, 'Option fehlt');
        const ready = settingsMenuItems('dark', false, false, { update: view({ phase: 'ready', version: '1.6.0' }), now: noon });
        eq(ready.some(i => i.id === 'update-show'), true, 'bereit: Eintrag ansehen');
        """);

    [Fact]
    public void Wahl_der_Update_Eintraege_schickt_die_Nachrichten() => Check(UpdateView + """
        let current = view({ autoCheck: true });
        const shown = [];
        const button2 = new FakeElement('button');
        createSettingsMenu({
          button: button2, menu, send: (type, fields) => calls.push(['send', type, fields]),
          getTheme: () => 'system', setTheme: () => {}, getUpdate: () => current, onUpdateShow: trigger => shown.push(trigger ? trigger.type : 'ohne'),
        });
        button2.fire('click', { detail: 1 });
        const spec = lastSpec();
        eq(spec.items.some(i => i.id === 'update-auto' && i.checked === true), true, 'Haken nach autoCheck');
        spec.onChoose('update-auto', { type: 'click' });
        eq(calls, [['send', 'update-auto-check', { on: false }]], 'an → aus');
        calls.length = 0;
        current = view({ autoCheck: false });
        spec.onChoose('update-auto');
        eq(calls, [['send', 'update-auto-check', { on: true }]], 'aus → an');
        calls.length = 0;
        spec.onChoose('update-check-now');
        eq(calls, [['send', 'update-check-now', {}]], 'Jetzt suchen');
        calls.length = 0;
        spec.onChoose('update-show', { type: 'keydown' });
        eq([calls, shown], [[], ['keydown']], 'ansehen öffnet den Dialog der Seite, keine Nachricht');
        button2.fire('click', { detail: 1 });
        menuOpen = false;
        button2.fire('click', { detail: 1 });
        const fresh = lastSpec().items.find(i => i.id === 'update-auto');
        eq(fresh.checked, false, 'Einträge entstehen bei jedem Öffnen neu');
        const bare = new FakeElement('button');
        createSettingsMenu({ button: bare, menu, send: (type, fields) => calls.push(['send', type, fields]), getTheme: () => 'system', setTheme: () => {} });
        menuOpen = false;
        bare.fire('click', { detail: 1 });
        eq(lastSpec().items.some(i => String(i.id).startsWith('update')), false, 'ohne getUpdate (Seiten ohne Update) keine Gruppe');
        calls.length = 0;
        lastSpec().onChoose('update-show');
        eq(calls, [], 'ohne onUpdateShow kein Fehler');
        """);
}
