// StatusBarTests.cs – Tests für status-bar.js (describeSession, describeSessionState, describeHooks)
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed class StatusBarTests
{
    private static void Check(string body) => JsModule.Load("status-bar.js", "icons.js").Check(body);

    [Fact]
    public void DescribeSession_mit_allem() => Check("""
        const d = describeSession({
          cwd: 'C:\\Projekt', claudePath: 'C:\\npm\\claude.cmd', claudeSource: 'PATH (npm)',
          conpty: 'ConPTY gebündelt 1.25.2609.30003', osBuild: 26200,
        });
        eq([d.claude.state, d.claude.text], ['ok', 'C:\\npm\\claude.cmd'], 'Claude');
        eq(d.claude.title, 'Claude: C:\\npm\\claude.cmd\nQuelle: PATH (npm)\nArbeitsordner: C:\\Projekt', 'Tooltip Claude');
        eq([d.conpty.state, d.conpty.text, d.conpty.title],
           ['ok', 'ConPTY gebündelt', 'ConPTY gebündelt 1.25.2609.30003'], 'ConPTY');
        """);

    [Fact]
    public void Claude_Pfad_wird_in_der_Mitte_gekuerzt() => Check("""
        eq(middleEllipsis('C:\\npm\\claude.cmd'), 'C:\\npm\\claude.cmd', 'kurz bleibt');
        const exact = 'C:\\' + 'a'.repeat(30) + 'x';
        eq([exact.length, middleEllipsis(exact)], [34, exact], 'genau 34 bleibt');
        const long = 'C:\\Users\\x\\AppData\\Local\\Programs\\claude\\bin\\claude.exe';
        const cut = middleEllipsis(long);
        eq([Array.from(cut).length <= 34, cut.startsWith('C:\\Users'), cut.endsWith('\\claude.exe'), cut.includes('…')], [true, true, true, true], 'lang: Anfang, …, Dateiname');
        eq(cut, 'C:\\Users\\x\\…\\claude\\bin\\claude.exe', 'Ordner davor bleibt, wenn der Anfang genug behält');
        const named = middleEllipsis('C:\\Users\\nutzer\\AppData\\Local\\Programs\\claude\\bin\\claude.exe');
        eq(named, 'C:\\Users\\nu…\\claude\\bin\\claude.exe', 'Schnitt im Ordnernamen, wenn der Anfang nicht bis zum Trenner reicht');
        const probe = 'C:\\Users\\x\\AppData\\Local\\Temp\\Cockpit Prüfung\\probe\\claude-task-probe.exe';
        eq([middleEllipsis(probe).length, middleEllipsis(probe).endsWith('\\claude-task-probe.exe')], [34, true], 'langer Dateiname bleibt ganz');
        const unix = '/home/benutzer/sehr/langer/ordner/pfad/claude';
        eq([middleEllipsis(unix).length <= 34, middleEllipsis(unix).endsWith('/claude'), middleEllipsis(unix).includes('…')], [true, true, true], 'auch mit „/“');
        const plain = 'a'.repeat(60);
        const mid = middleEllipsis(plain);
        eq([mid.length, mid.includes('…'), mid.startsWith('aaaa'), mid.endsWith('aaaa')], [34, true, true, true], 'ohne Trennzeichen hälftig');
        const name = 'C:\\x\\' + 'n'.repeat(60) + '.exe';
        const big = middleEllipsis(name);
        eq([big.length, big.startsWith('…'), big.endsWith('.exe')], [34, true, true], 'sehr langer Dateiname: nur das Ende');
        const emoji = 'C:\\Ordner\\' + '😀'.repeat(40) + '\\claude.exe';
        const em = middleEllipsis(emoji);
        eq([Array.from(em).length, em.length, Array.from(em).filter(c => c === '😀').length], [34, 46, 12], 'Ersatzzeichen bleiben ganz');
        eq([middleEllipsis('abcdef', 4), middleEllipsis('', 34), middleEllipsis(undefined)], ['ab…f', '', ''], 'Grenzen');
        const d = describeSession({ claudePath: long, cwd: 'C:\\p', claudeSource: 'PATH', conpty: 'ConPTY gebündelt' });
        eq([d.claude.text, d.claude.title.startsWith('Claude: ' + long)], [cut, true], 'sichtbar gekürzt, Tooltip voll');
        """);

    [Fact]
    public void DescribeSession_System_ConPTY_ohne_Version() => Check("""
        const d = describeSession({ claudePath: 'x', conpty: 'ConPTY des Systems' });
        eq([d.conpty.text, d.conpty.title], ['ConPTY des Systems', 'ConPTY des Systems'], 'System');
        """);

    [Fact]
    public void DescribeSession_fehlendes_Claude_und_ConPTY() => Check("""
        const d = describeSession({ cwd: 'C:\\x', claudePath: null, claudeSource: null, conpty: null });
        eq([d.claude.state, d.claude.text], ['error', 'Claude nicht gefunden'], 'Claude fehlt');
        eq([d.conpty.state, d.conpty.text], ['error', 'ConPTY nicht geladen'], 'ConPTY fehlt');
        const e = describeSession(undefined);
        eq([e.claude.state, e.conpty.state], ['error', 'error'], 'ohne info');
        """);

    [Fact]
    public void Modell_und_Effort_vor_dem_ersten_Hook() => Check("""
        eq(describeSessionState(undefined).text, '–', 'ohne Zustand');
        eq(describeSessionState({ model: null, effort: null, hooks: 'pending' }).text, '–', 'beides unbekannt');
        eq(describeSessionState({ model: 'Opus 5.5', effort: 'high' }).text, 'Opus 5.5 · high', 'beides bekannt');
        eq(describeSessionState({ model: 'Opus 5.5', effort: null }).text, 'Opus 5.5 · –', 'Effort unbekannt');
        eq(describeSessionState({ model: null, effort: 'low' }).text, '– · low', 'Modell unbekannt');
        const none = describeSessionState(null);
        eq([none.pending, none.title], [false, 'Modell: unbekannt\nEffort: unbekannt'], 'Tooltip ohne Werte');
        """);

    [Fact]
    public void Neu_eingestellter_Wert_bis_Claude_ihn_meldet() => Check("""
        const state = { model: 'Opus 5.5', modelId: 'claude-opus-5-5', effort: 'high', hooks: 'ok', ready: true };
        const effort = describeSessionState(state, { kind: 'effort', value: 'low', turnStarted: false });
        eq([effort.text, effort.pending], ['Opus 5.5 · low', true], 'Effort vorläufig');
        eq(effort.title.includes('Claude bestätigt den Wert mit dem nächsten Hook.'), true, 'Tooltip nennt die Bestätigung');
        eq(effort.title.split('\n'), ['Modell: Opus 5.5 (claude-opus-5-5)', 'Effort: low',
          'Neu eingestellt; Claude bestätigt den Wert mit dem nächsten Hook.'], 'Tooltip Effort vorläufig');
        const model = describeSessionState(state, { kind: 'model', value: 'Fable 5.1', turnStarted: true });
        eq([model.text, model.pending], ['Fable 5.1 · high', true], 'Modell vorläufig');
        // Die Kennung gehört zum alten Modell und steht beim vorläufigen Modell nicht im Tooltip.
        eq(model.title.split('\n'), ['Modell: Fable 5.1', 'Effort: high',
          'Neu eingestellt; Claude bestätigt den Wert mit dem nächsten Hook.'], 'Tooltip Modell vorläufig');
        const plain = describeSessionState(state, null);
        eq([plain.text, plain.pending], ['Opus 5.5 · high', false], 'ohne vorläufigen Wert');
        // Angezeigte Werte für die Haken der Auswahl (eine Regel „vorläufig vor gemeldet“).
        eq([effort.model, effort.effort, model.model, model.effort, plain.model, plain.effort],
           ['Opus 5.5', 'low', 'Fable 5.1', 'high', 'Opus 5.5', 'high'], 'angezeigte Werte');
        const empty = describeSessionState(state, { kind: 'effort', value: ' ', turnStarted: false });
        eq([empty.effort, empty.pending], ['high', false], 'leerer vorläufiger Wert zählt nicht');
        eq([describeSessionState(null).model, describeSessionState(null).effort], [null, null], 'ohne Zustand');
        """);

    [Fact]
    public void Ultracode_steht_nach_dem_Effort_nur_wenn_es_an_ist() => Check("""
        const state = { model: 'Opus 5.6', modelId: 'claude-opus-5-6', effort: 'xhigh', ultracode: true };
        const on = describeSessionState(state);
        eq([on.text, on.model, on.effort, on.pending], ['Opus 5.6 · xhigh · Ultracode', 'Opus 5.6', 'xhigh', false], 'an');
        eq(on.title.split('\n'), ['Modell: Opus 5.6 (claude-opus-5-6)', 'Effort: xhigh', 'Ultracode: an'], 'Tooltip an');
        for (const ultracode of [false, null, undefined, 'true', 1]) {
          const off = describeSessionState({ ...state, ultracode });
          eq([off.text, off.title.includes('Ultracode')], ['Opus 5.6 · xhigh', false], 'sonst wie bisher');
        }
        // Eine Stufenwahl lässt Ultracode, wie es ist (gemessen).
        const pending = describeSessionState(state, { kind: 'effort', value: 'low', turnStarted: false });
        eq([pending.text, pending.effort], ['Opus 5.6 · low · Ultracode', 'low'], 'vorläufiger Effort');
        eq(describeSessionState({ model: null, effort: null, ultracode: true }).text, '– · – · Ultracode', 'Modell und Effort unbekannt');
        """);

    [Fact]
    public void Tooltip_nennt_die_Modellkennung() => Check("""
        const d = describeSessionState({ model: 'Opus 5.5', modelId: 'claude-opus-5-5', effort: 'xhigh' });
        eq(d.title.split('\n'), ['Modell: Opus 5.5 (claude-opus-5-5)', 'Effort: xhigh'], 'Tooltip');
        // Nach /model meldet der Tracker modelId null: nur der Name.
        eq(describeSessionState({ model: 'Fable 5.1', modelId: null, effort: null }).title.split('\n'),
           ['Modell: Fable 5.1', 'Effort: unbekannt'], 'ohne Kennung');
        """);

    // Schein-Elemente mit den Teilen, die createStatusBar und onPress benutzen.
    [Fact]
    public void Knopf_Agentenfenster_gedrückt_und_ohne_Hooks_gesperrt() => Check("""
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {},
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
          querySelector() { return { textContent: '' }; },
        });
        const button = mk();
        let presses = 0;
        const bar = createStatusBar(
          { claude: mk(), conpty: mk(), searchButton: mk(), agentWindow: button },
          { onSearch() {}, onAgentWindow() { presses++; } });
        eq([button.attrs['aria-disabled'], button.attrs['aria-pressed'], button.title],
          ['true', 'false', 'Agentenfenster – ohne Cockpit-Hooks gibt es keine Agenten.'],
          'vor dem ersten session-state gesperrt; der Tooltip beginnt mit dem Wort (verdichtete Leiste, Code K-1)');
        button.fire('click');
        button.fire('keydown', { key: 'Enter', repeat: false });
        eq(presses, 0, 'ein gesperrter Knopf schickt nichts (bleibt aber per Tab erreichbar: kein disabled)');
        eq('disabled' in button.attrs, false, 'kein disabled');
        bar.setAgentWindow({ available: true });
        eq([button.attrs['aria-disabled'] ?? null, button.attrs['aria-pressed']], [null, 'false'], 'frei');
        button.fire('click');
        eq(presses, 1, 'Klick schickt');
        button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq(presses, 2, 'gehaltene Eingabetaste schickt genau einmal');
        bar.setAgentWindow({ open: true });
        eq([button.attrs['aria-pressed'], button.attrs['aria-disabled'] ?? null], ['true', null], 'Fenster offen: gedrückt');
        bar.setAgentWindow({ open: false, available: false });
        eq([button.attrs['aria-pressed'], button.attrs['aria-disabled']], ['false', 'true'], 'Hooks aus: wieder gesperrt');
        """);

    [Fact]
    public void Statusleiste_hat_Knopf_Archiv_und_schickt_archive_open() => Check("""
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {},
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
          querySelector() { return { textContent: '' }; },
        });
        const button = mk();
        let presses = 0;
        const bar = createStatusBar(
          { claude: mk(), conpty: mk(), searchButton: mk(), archive: button },
          { onSearch() {}, onArchive() { presses++; } });
        eq([button.attrs['aria-pressed'], button.attrs['aria-disabled'] ?? null, button.title], ['false', null, 'Archiv – öffnen'], 'immer frei, auch ohne Hooks');
        button.fire('click');
        eq(presses, 1, 'Klick schickt');
        button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq(presses, 2, 'gehaltene Eingabetaste schickt genau einmal');
        bar.setArchive({ open: true });
        eq([button.attrs['aria-pressed'], button.title], ['true', 'Archiv – in den Vordergrund holen'], 'Fenster offen: gedrückt');
        bar.setArchive({ open: false });
        eq([button.attrs['aria-pressed'], button.title], ['false', 'Archiv – öffnen'], 'wieder zu');
        """);

    // Warnsymbol am Knopf „Archiv“ nach archive-alert – Symbol warn in .status-alert (aria-hidden),
    // Sprechtext in .status-alert-text, der Titel nennt den Grund. Schein-Knoten mit replaceChildren: setIcon baut das Symbol als Element.
    private const string AlertRig = """
        globalThis.document = { createElement: tag => ({ tagName: tag, className: '', textContent: '', attrs: {},
          setAttribute(k, v) { this.attrs[k] = String(v); } }) };
        const place = () => ({ children: [], textContent: '', hidden: true, replaceChildren(...nodes) { this.children = nodes; } });
        const glyph = node => (node.children.length === 1 ? node.children[0].textContent : null);
        const mk = (parts = {}) => ({
          attrs: {}, listeners: {}, title: '', dataset: {}, parts,
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
          querySelector(sel) { return this.parts[sel] ?? null; },
        });
        const alertEl = place();
        const spoken = { textContent: '' };
        const button = mk({ '.status-symbol': place(), '.status-alert': alertEl, '.status-alert-text': spoken });
        const bar = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), archive: button }, { onSearch() {}, onArchive() {} });
        const shown = () => [alertEl.hidden, glyph(alertEl), spoken.textContent, button.title];

        """;

    [Fact]
    public void Archiv_Warnsymbol_room() => Check(AlertRig + """
        eq(shown(), [true, null, '', 'Archiv – öffnen'], 'Anfang ohne Warnung');
        bar.setArchive({ alert: 'room' });
        eq(shown(), [false, ICONS.warn, 'zu wenig Platz', 'Archiv – öffnen · zu wenig Platz'], 'room: Symbol warn, Sprechtext, Titel');
        eq(describeArchiveAlert('room'), { on: true, icon: 'warn', text: 'zu wenig Platz' }, 'Beschreibung mit Symbolname');
        eq(button.attrs['aria-pressed'], 'false', 'nicht gedrückt');
        """);

    [Fact]
    public void Archiv_Warnsymbol_space() => Check(AlertRig + """
        bar.setArchive({ alert: 'space' });
        eq(shown(), [false, ICONS.warn, 'wenig Platz', 'Archiv – öffnen · wenig Platz'], 'space: Symbol warn, Sprechtext, Titel');
        eq(describeArchiveAlert('space'), { on: true, icon: 'warn', text: 'wenig Platz' }, 'Beschreibung');
        """);

    [Fact]
    public void Archiv_ohne_Warnung() => Check(AlertRig + """
        bar.setArchive({ alert: 'room' });
        bar.setArchive({ alert: null });
        eq(shown(), [true, null, '', 'Archiv – öffnen'], 'alert null: verborgen, Titel wie heute');
        bar.setArchive({ alert: 'x' });
        eq(shown(), [true, null, '', 'Archiv – öffnen'], 'unbekannter Grund wie null');
        eq([describeArchiveAlert(null).on, describeArchiveAlert(undefined).on, describeArchiveAlert('folder').on], [false, false, false], 'sonst aus');
        """);

    [Fact]
    public void Archiv_open_behaelt_alert() => Check(AlertRig + """
        bar.setArchive({ alert: 'space' });
        bar.setArchive({ open: true });
        eq([button.attrs['aria-pressed'], ...shown()], ['true', false, ICONS.warn, 'wenig Platz', 'Archiv – in den Vordergrund holen · wenig Platz'], 'open behält die Warnung');
        bar.setArchive({ alert: 'room' });
        eq([button.attrs['aria-pressed'], button.title], ['true', 'Archiv – in den Vordergrund holen · zu wenig Platz'], 'alert behält open');
        bar.setArchive({});
        eq([button.attrs['aria-pressed'], button.title], ['true', 'Archiv – in den Vordergrund holen · zu wenig Platz'], 'Fehlendes bleibt wie es war');
        """);

    // Knopf „⏱ Aufgaben“ mit Punkt für ungesehene Läufe (tasks-dot) und Sprechtext.
    [Fact]
    public void Statusleiste_hat_Knopf_Aufgaben_mit_Punkt_und_schickt_tasks_open() => Check("""
        const dot = { hidden: true, textContent: '' };
        const spoken = { textContent: '' };
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {},
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
          querySelector(selector) { return selector === '.status-dot' ? dot : selector === '.status-dot-text' ? spoken : { textContent: '' }; },
        });
        const button = mk();
        let presses = 0;
        const bar = createStatusBar(
          { claude: mk(), conpty: mk(), searchButton: mk(), tasks: button },
          { onSearch() {}, onTasks() { presses++; } });
        eq([button.attrs['aria-pressed'], button.attrs['aria-disabled'] ?? null, button.title, dot.hidden, spoken.textContent],
           ['false', null, 'Aufgaben – öffnen', true, ''], 'Anfang: frei, ohne Punkt');
        button.fire('click');
        eq(presses, 1, 'Klick schickt');
        button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq(presses, 2, 'gehaltene Eingabetaste schickt genau einmal');
        bar.setTasks({ open: true });
        eq([button.attrs['aria-pressed'], button.title], ['true', 'Aufgaben – in den Vordergrund holen'], 'Fenster offen: gedrückt');
        bar.setTasksDot(2);
        eq([dot.hidden, dot.textContent, spoken.textContent, button.title],
           [false, TASKS_DOT_TEXT, '2 neue Ergebnisse', 'Aufgaben – in den Vordergrund holen · 2 neue Ergebnisse'], 'Punkt bei count > 0');
        bar.setTasksDot(1);
        eq(spoken.textContent, '1 neues Ergebnis', 'Einzahl');
        bar.setTasks({ open: false });
        eq(button.title, 'Aufgaben – öffnen · 1 neues Ergebnis', 'Titel nennt die Zahl auch zu');
        bar.setTasksDot(0);
        eq([dot.hidden, dot.textContent, spoken.textContent, button.title], [true, '', '', 'Aufgaben – öffnen'], 'ohne ungesehene Läufe kein Punkt');
        bar.setTasksDot(-3);
        eq(dot.hidden, true, 'negativ wie 0');
        bar.setTasksDot('5');
        eq(dot.hidden, true, 'keine Zahl wie 0');
        eq([describeTasksDot(3), describeTasksDot(1), describeTasksDot(0), describeTasksDot(2.5)],
           [{ on: true, text: '3 neue Ergebnisse' }, { on: true, text: '1 neues Ergebnis' }, { on: false, text: '' }, { on: false, text: '' }],
           'Sprechtext');
        """);

    // tasks-dot { count, review } – Punkt bei count + review > 0, Sprechtext mit beiden.
    [Fact]
    public void Punkt_mit_Ergebnissen_und_Pruefungen() => Check("""
        const dot = { hidden: true, textContent: '' };
        const spoken = { textContent: '' };
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {},
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
          querySelector(selector) { return selector === '.status-dot' ? dot : selector === '.status-dot-text' ? spoken : { textContent: '' }; },
        });
        const button = mk();
        const bar = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), tasks: button }, { onSearch() {}, onTasks() {} });
        bar.setTasksDot(2, 1);
        eq([dot.hidden, dot.textContent, spoken.textContent, button.title],
           [false, TASKS_DOT_TEXT, '2 neue Ergebnisse, 1 zu prüfen', 'Aufgaben – öffnen · 2 neue Ergebnisse, 1 zu prüfen'], 'beides mit Komma');
        bar.setTasksDot(0, 1);
        eq([dot.hidden, dot.textContent, spoken.textContent, button.title], [false, TASKS_DOT_TEXT, '1 zu prüfen', 'Aufgaben – öffnen · 1 zu prüfen'], 'nur zu prüfen');
        bar.setTasksDot(0, 3);
        eq(spoken.textContent, '3 zu prüfen', 'mehrere zu prüfen');
        bar.setTasksDot(1, 2);
        eq(spoken.textContent, '1 neues Ergebnis, 2 zu prüfen', 'Einzahl und zu prüfen');
        bar.setTasksDot(2);
        eq([dot.hidden, spoken.textContent], [false, '2 neue Ergebnisse'], 'ohne review wie bisher');
        bar.setTasksDot(0, 0);
        eq([dot.hidden, dot.textContent, spoken.textContent, button.title], [true, '', '', 'Aufgaben – öffnen'], 'beides 0: kein Punkt');
        bar.setTasksDot(0, -1);
        eq(dot.hidden, true, 'negativ wie 0');
        bar.setTasksDot(0, '2');
        eq(dot.hidden, true, 'keine Zahl wie 0');
        bar.setTasksDot(3, 1.5);
        eq(spoken.textContent, '3 neue Ergebnisse', 'keine ganze Zahl zählt nicht');
        bar.setTasksDot(undefined, 1);
        eq(spoken.textContent, '1 zu prüfen', 'count fehlt');
        eq([describeTasksDot(2, 1), describeTasksDot(0, 1), describeTasksDot(0, 0), describeTasksDot(4)],
           [{ on: true, text: '2 neue Ergebnisse, 1 zu prüfen' }, { on: true, text: '1 zu prüfen' }, { on: false, text: '' },
            { on: true, text: '4 neue Ergebnisse' }], 'rein');
        """);

    // Knopf „◈ Zentrale“ – ein Klick oder Enter meldet genau einmal, kein „gedrückt“, nie gesperrt.
    [Fact]
    public void Statusleiste_hat_Knopf_Zentrale_und_meldet_ihn_genau_einmal() => Check("""
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {},
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) {
            const e = { prevented: false, preventDefault() { this.prevented = true; }, ...ev };
            for (const fn of this.listeners[t] ?? []) fn(e);
            return e;
          },
          querySelector() { return { textContent: '' }; },
        });
        const button = mk();
        let presses = 0;
        createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), central: button }, { onSearch() {}, onCentral() { presses++; } });
        eq([button.title, button.attrs['aria-pressed'] ?? null, button.attrs['aria-disabled'] ?? null],
           ['Zentrale – öffnen oder nach vorn holen', null, null], 'Titel, kein Umschaltknopf, nie gesperrt');
        button.fire('click', { detail: 1 });
        eq(presses, 1, 'Klick meldet einmal');
        const enter = button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq([presses, enter.prevented], [2, true], 'gehaltene Eingabetaste meldet genau einmal, ohne Klick des Browsers');
        button.fire('keydown', { key: 'Enter', repeat: false, ctrlKey: true });
        eq(presses, 2, 'Strg+Enter löst nicht aus');
        const bare = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk() }, { onSearch() {} });
        eq(typeof bare.update, 'function', 'ohne Knopf kein Fehler');
        const silent = mk();
        createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), central: silent }, { onSearch() {} });
        silent.fire('click', { detail: 1 });
        eq(presses, 2, 'ohne onCentral kein Fehler');
        """);

    // Knopf „⇱ Lösen“ bzw. „⇤ In den Rahmen“ nach frame-state, über onPress.
    [Fact]
    public void Knopf_Rahmen_nach_frame_state_ueber_onPress() => Check("""
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {}, hidden: false,
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) {
            const e = { prevented: false, preventDefault() { this.prevented = true; }, ...ev };
            for (const fn of this.listeners[t] ?? []) fn(e);
            return e;
          },
          querySelector() { return { textContent: '' }; },
        });
        const button = mk();
        button.hidden = true;
        const symbol = { textContent: 'x' }, value = { textContent: 'Lösen' };
        button.querySelector = sel => (sel === '.status-symbol' ? symbol : sel === '.status-value' ? value : null);
        const doc = { activeElement: null };
        button.ownerDocument = doc;
        const calls = [];
        const bar = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), frame: button }, { onSearch() {},
          onFrameRelease() { calls.push('release'); }, onFrameRequest() { calls.push('request'); }, onFrameGone() { calls.push('gone'); } });
        const shown = () => [button.hidden, symbol.textContent, value.textContent, button.title, button.attrs['aria-pressed'] ?? null];
        eq(button.hidden, true, 'ohne frame-state verborgen');
        button.fire('click', { detail: 1 });
        eq(calls, [], 'verborgen ohne Wirkung');
        bar.setFrame({ frame: 'framed', central: true });
        eq(shown(), [false, ICONS[describeFrame('framed', true).icon], 'Lösen', 'Lösen – aus dem Rahmen der Zentrale lösen, zurück an die Lage davor', null], 'im Rahmen: Lösen, kein Umschalter');
        button.fire('click', { detail: 1 });
        const enter = button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq([calls, enter.prevented], [['release', 'release'], true], 'frame-release über onPress, Wiederholungen ohne Wirkung');
        bar.setFrame({ frame: 'framed', central: false });
        eq(shown()[2], 'Lösen', 'im Rahmen auch ohne laufende Zentrale');
        doc.activeElement = button;
        bar.setFrame({ frame: 'detached', central: true });
        eq([shown(), calls.length], [[false, ICONS[describeFrame('detached', true).icon], 'In den Rahmen', 'In den Rahmen – wieder in den Rahmen der Zentrale legen', null], 2],
          'gelöst mit Zentrale: In den Rahmen; derselbe Knopf behält den Fokus');
        button.fire('click', { detail: 1 });
        eq(calls.slice(-1), ['request'], 'frame-request');
        bar.setFrame({ frame: 'detached', central: false });
        eq([button.hidden, calls.slice(-1)], [true, ['gone']], 'ohne Zentrale verborgen; hatte er den Fokus, geht er in die aktive Ansicht');
        doc.activeElement = null;
        bar.setFrame({ frame: 'none', central: true });
        eq([button.hidden, calls.filter(c => c === 'gone').length], [true, 1], 'nie im Rahmen: verborgen');
        bar.setFrame({ frame: 'irgendwas', central: true });
        eq(button.hidden, true, 'Unbekanntes: verborgen');
        eq([describeFrame('framed', false).icon === describeFrame('detached', true).icon, describeFrame('framed', false).action, describeFrame('detached', true).action, describeFrame('detached', false).shown, describeFrame(null, true).shown],
          [false, 'release', 'request', false, false], 'rein');
        """);

    [Fact]
    public void Hook_Zustand_mit_Symbol_Text_und_Farbe() => Check("""
        const bare = h => ({ state: h.state, text: h.text, title: h.title });
        eq(bare(describeHooks('ok')), { state: 'ok', text: 'Hooks aktiv', title: 'Cockpit-Hooks aktiv.' }, 'ok');
        const waiting = { state: 'pending', text: 'Hooks warten', title: 'Warte auf das erste Hook-Ereignis von Claude.' };
        eq(bare(describeHooks('pending')), waiting, 'pending');
        eq([describeHooks(undefined), describeHooks('irgendwas')], [describeHooks('pending'), describeHooks('pending')], 'fehlend und unbekannt gelten als warten');
        eq(bare(describeHooks('off')), { state: 'warn', text: 'Hooks aus',
          title: 'Claude läuft ohne Cockpit-Hooks: keine Agenten-Anzeige, Schalter gesperrt. Den Grund nennt der Hinweis beim Start.' }, 'off');
        const marks = ['ok', 'pending', 'off'].map(h => describeHooks(h).icon);
        eq(marks, ['check', 'pending', 'warn'], 'Namen der Symbole in ICONS');
        eq([new Set(marks.map(m => ICONS[m])).size, marks.every(m => typeof ICONS[m] === 'string')], [3, true], 'drei verschiedene Symbole');
        eq(['ok', 'pending', 'off'].map(h => describeHooks(h).text), ['Hooks aktiv', 'Hooks warten', 'Hooks aus'], 'Wörter');
        """);

    // Fehler von Claude und ConPTY mit Symbol aus ICONS und Wort (Zustand immer mit Symbol, Text und Farbe).
    [Fact]
    public void Fehler_mit_Symbol_und_Wort() => Check("""
        const bad = describeSession({ cwd: 'C:\\x', claudePath: null, claudeSource: null, conpty: null });
        eq([bad.claude.icon, bad.claude.text, bad.conpty.icon, bad.conpty.text],
           ['error', 'Claude nicht gefunden', 'error', 'ConPTY nicht geladen'], 'beide im Fehler');
        eq(typeof ICONS[bad.claude.icon], 'string', 'der Name steht in ICONS');
        const ok = describeSession({ claudePath: 'C:\\c', conpty: 'ConPTY gebündelt 1.25.2609.30003' });
        eq([ok.claude.icon, ok.conpty.icon], [null, null], 'ohne Fehler kein Symbol');
        """);

    // Die Symbole der Statusleiste werden aus ICONS gezeichnet (.wb-icon in .status-symbol bzw. .button__icon), die
    // Knöpfe der Fenstergruppe tragen ein Symbol und einen Tooltip, der mit dem Wort und „ – “ beginnt.
    [Fact]
    public void Statusleiste_zeichnet_Symbole_aus_ICONS() => Check("""
        globalThis.document = { createElement: tag => ({ tagName: tag, className: '', textContent: '', attrs: {},
          setAttribute(k, v) { this.attrs[k] = String(v); } }) };
        const place = () => ({ children: [], textContent: '', replaceChildren(...nodes) { this.children = nodes; } });
        const glyph = node => (node.children.length === 1 ? [node.children[0].className, node.children[0].textContent] : null);
        const mk = (parts = {}) => {
          const node = { attrs: {}, listeners: {}, title: '', dataset: {}, hidden: false, parts,
            getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
            setAttribute(k, v) { this.attrs[k] = String(v); },
            removeAttribute(k) { delete this.attrs[k]; },
            addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
            fire(t, ev = {}) { for (const fn of this.listeners[t] ?? []) fn({ preventDefault() {}, ...ev }); },
            querySelector(sel) { return this.parts[sel] ?? { textContent: '' }; } };
          return node;
        };
        const sym = () => mk({ '.status-symbol': place(), '.status-value': { textContent: '' } });
        const ico = () => mk({ '.button__icon': place() });
        const claude = mk({ '.status-symbol': place(), '.status-value': { textContent: '' } });
        const conpty = mk({ '.status-symbol': place(), '.status-value': { textContent: '' } });
        const els = { claude, conpty, searchButton: ico(), sidebarToggle: ico(), settings: ico(), agentWindow: sym(), archive: sym(),
          tasks: sym(), central: sym(), frame: sym() };
        const bar = createStatusBar(els, { onSearch() {} });
        const expected = { searchButton: 'search', sidebarToggle: 'sidebar', settings: 'settings' };
        for (const [key, name] of Object.entries(expected))
          eq(glyph(els[key].parts['.button__icon']), ['wb-icon', ICONS[name]], key);
        const windows = { agentWindow: 'agentWindow', archive: 'archive', tasks: 'tasks', central: 'central' };
        for (const [key, name] of Object.entries(windows))
          eq(glyph(els[key].parts['.status-symbol']), ['wb-icon', ICONS[name]], key);
        bar.update({ claudePath: null, conpty: null });
        eq([glyph(claude.parts['.status-symbol']), glyph(conpty.parts['.status-symbol'])],
           [['wb-icon', ICONS.error], ['wb-icon', ICONS.error]], 'Fehler: genau ein Symbol');
        bar.update({ claudePath: 'C:\\c', conpty: 'ConPTY gebündelt 1.2' });
        eq([claude.parts['.status-symbol'].children.length, conpty.parts['.status-symbol'].children.length], [0, 0], 'ok: kein Symbol');
        eq(claude.dataset.state, 'ok', 'Zustand ok');
        eq([els.tasks.title, els.archive.title, els.agentWindow.title.startsWith('Agentenfenster – ')], ['Aufgaben – öffnen', 'Archiv – öffnen', true],
           'Tooltips beginnen mit dem Wort und „ – “');
        eq(els.central.title.startsWith('Zentrale – '), true, 'Zentrale');
        bar.setFrame({ frame: 'framed', central: true });
        eq([glyph(els.frame.parts['.status-symbol']), els.frame.title.startsWith('Lösen – ')], [['wb-icon', ICONS.release], true], 'Lösen');
        bar.setFrame({ frame: 'detached', central: true });
        eq([glyph(els.frame.parts['.status-symbol']), els.frame.title.startsWith('In den Rahmen – ')], [['wb-icon', ICONS.reframe], true], 'In den Rahmen');
        """);

    // ---------- Englisch ----------

    private static void CheckEn(string body) => JsModule.LoadWithQuery("?lang=en", "status-bar.js", "icons.js").Check(body);

    [Fact]
    public void Statusleiste_englisch() => CheckEn("""
        eq([describeHooks('ok').text, describeHooks('ok').title], ['Hooks active', 'Cockpit hooks active.'], 'ok');
        eq(describeHooks(undefined).text, 'Hooks waiting', 'pending');
        eq(describeHooks('off').text, 'Hooks off', 'off');
        eq(describeHooks('off').title.startsWith('Claude is running without Cockpit hooks'), true, 'off Titel');
        eq(describeHooks('off').state, 'warn', 'Zustand unverändert');
        const s = describeSessionState({ model: 'Opus 5.5', modelId: 'claude-opus-5-5', effort: 'high' }, null);
        eq([s.text, s.title], ['Opus 5.5 · high', 'Model: Opus 5.5 (claude-opus-5-5)\nEffort: high'], 'Modell');
        eq(describeSessionState(null, null).title, 'Model: unknown\nEffort: unknown', 'unbekannt');
        eq(describeSessionState({ modelId: 'x-1' }, null).title, 'Model: x-1\nEffort: unknown', 'nur Kennung');
        eq(describeSessionState({ model: 'A' }, { kind: 'effort', value: 'low', turnStarted: 1 }).title.endsWith('Newly set; Claude confirms the value with the next hook.'), true, 'vorläufig');
        eq(describeTasksDot(1, 0).text, '1 new result', 'ein Ergebnis');
        eq(describeTasksDot(3, 2).text, '3 new results, 2 to review', 'beides');
        eq(describeTasksDot(0, 1).text, '1 to review', 'nur prüfen');
        eq([describeArchiveAlert('room').text, describeArchiveAlert('space').text], ['not enough space', 'low on space'], 'Archiv');
        const f = describeFrame('framed', false);
        eq([f.text, f.title.startsWith('Detach – '), f.icon, f.action], ['Detach', true, 'release', 'release'], 'Rahmen lösen');
        const g = describeFrame('detached', true);
        eq([g.text, g.title.startsWith('Re-attach – '), g.icon, g.action], ['Re-attach', true, 'reframe', 'request'], 'Rahmen');
        const d = describeSession({ claudePath: 'C:\\x\\claude.exe', claudeSource: 'PATH', cwd: 'C:\\p', conpty: 'ConPTY bundled 1.2.3' });
        eq(d.claude.title, 'Claude: C:\\x\\claude.exe\nSource: PATH\nWorking folder: C:\\p', 'Tooltip Claude');
        const none = describeSession({});
        eq([none.claude.text, none.claude.title, none.conpty.text], ['Claude not found', 'Claude Code was not found.', 'ConPTY not loaded'], 'fehlend');
        eq(none.conpty.title, 'The pseudo console (ConPTY) could not be loaded.', 'ConPTY Titel');
        for (const t of [none.claude.text, none.claude.title, none.conpty.text, none.conpty.title, describeHooks('off').title])
          eq(/[äöüßÄÖÜ„“]/.test(t), false, 'kein Deutsch');
        """);

    [Fact]
    public void Archiv_Titel_englisch() => CheckEn(AlertRig + """
        bar.setArchive({ alert: 'room' });
        eq(button.title, 'Archive – open · not enough space', 'Titel mit Warnung');
        bar.setArchive({ open: true, alert: null });
        eq(button.title, 'Archive – bring to front', 'Titel offen');
        """);

    // Knopf „Update“ nach der Nachricht update (sichtbar nur bei enabled und „bereit“).
    [Fact]
    public void Knopf_Update_nur_bei_bereit_Titel_und_onPress() => Check("""
        const mk = () => ({
          attrs: {}, listeners: {}, title: '', dataset: {}, hidden: false,
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; },
          setAttribute(k, v) { this.attrs[k] = String(v); },
          removeAttribute(k) { delete this.attrs[k]; },
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); },
          fire(t, ev = {}) {
            const e = { prevented: false, preventDefault() { this.prevented = true; }, ...ev };
            for (const fn of this.listeners[t] ?? []) fn(e);
            return e;
          },
          querySelector() { return { textContent: '' }; },
        });
        const button = mk();
        button.hidden = true;
        const symbol = { textContent: 'x' }, value = { textContent: '' };
        button.querySelector = sel => (sel === '.status-symbol' ? symbol : sel === '.status-value' ? value : null);
        const doc = { activeElement: null };
        button.ownerDocument = doc;
        const calls = [];
        const bar = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk(), update: button },
          { onSearch() {}, onUpdate() { calls.push('update'); }, onUpdateGone() { calls.push('gone'); } });
        const ready = { enabled: true, phase: 'ready', version: '1.6.0' };
        eq(button.hidden, true, 'ohne Nachricht verborgen');
        button.fire('click', { detail: 1 });
        eq(calls, [], 'verborgen ohne Wirkung');
        bar.setUpdate(ready);
        eq([button.hidden, symbol.textContent, value.textContent, button.title],
           [false, ICONS.update, '1.6.0', 'Update auf 1.6.0 bereit – klicken für Einzelheiten'], 'bereit: Symbol, Version, Titel');
        button.fire('click', { detail: 1 });
        const enter = button.fire('keydown', { key: 'Enter', repeat: false });
        button.fire('keydown', { key: 'Enter', repeat: true });
        eq([calls, enter.prevented], [['update', 'update'], true], 'onUpdate über onPress');
        bar.setUpdate({ ...ready, version: '1.7.0' });
        eq([button.hidden, value.textContent, button.title], [false, '1.7.0', 'Update auf 1.7.0 bereit – klicken für Einzelheiten'], 'neue Version');
        bar.setUpdate({ enabled: true, phase: 'downloading', version: '1.8.0' });
        eq([button.hidden, calls.length], [true, 2], 'downloading: verborgen');
        bar.setUpdate(ready);
        doc.activeElement = button;
        bar.setUpdate({ ...ready, enabled: false });
        eq([button.hidden, calls.at(-1)], [true, 'gone'], 'verschwindet er mit dem Fokus: onUpdateGone');
        bar.setUpdate(ready);
        bar.setUpdate(null);
        eq(button.hidden, true, 'null: verborgen');
        """);

    [Fact]
    public void Knopf_Update_ohne_Element_und_ohne_Rueckruf_ohne_Fehler() => Check("""
        const mk = () => ({ attrs: {}, listeners: {}, title: '', dataset: {}, hidden: false,
          getAttribute() { return null; }, setAttribute() {}, removeAttribute() {}, addEventListener() {}, querySelector() { return { textContent: '' }; } });
        const bar = createStatusBar({ claude: mk(), conpty: mk(), searchButton: mk() }, { onSearch() {} });
        bar.setUpdate({ enabled: true, phase: 'ready', version: '1.6.0' });
        eq(true, true, 'kein Fehler ohne Knopf');
        """);
}
