// UsageMainTests.cs – Tests für usage-window-page.js
// Zweck: prüft die Seite ohne Fenster im Schein-DOM der Agentenseite (AgentWindowDom) mit der Schein-Bridge wie ArchivePageTests:
//        genau ein usage-ready nach dem Anmelden der Bridge; der Handschlag (config, usage-init, usage, usage-report) wird
//        gerendert, usage-init vor dem ersten Bericht rollt erst nach ihm und darf im Betrieb wiederkommen; „Andocken“ schickt
//        usage-dock mit dem gezeigten Abschnitt (gehaltene Eingabetaste einmal); Strg+W und Alt+F4 → command close, Strg+F →
//        Suchfeld, Esc schließt nie das Fenster, Strg+Tab und F12 werden verschluckt; Hinweise und „Öffnen mit …“; und dass die
//        Seite nur Nachrichten der festen Liste sendet – nie usage-open, usage-close, usage-undock oder etwas für Claude. Dazu
//        der Quelltext ohne innerHTML, scrollIntoView und Farbwerte. (usage-main.js selbst lässt sich in Jint nicht laden.)
//        Terminalschema_aus_config (setTermScheme aus config, das Fenster folgt dem Schema).
// Stand: 2026-12-06
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class UsageMainTests
{
    private const string Setup = """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const types = () => sent().map(m => m.type);
        const logs = () => sent().filter(m => m.type === 'log');
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));

        // Seite wie usage.html: #app mit #banners, #usage-layer und #editor-choice
        const app = node('div', 'app', 'us-app');
        const banners = node('div', 'banners', 'banner-stack');
        const winHead = node('header', 'usage-head', 'us-head wb-winhead');
        const headIcon = node('span', 'usage-head-icon', 'wb-winhead__icon');
        const headActions = node('div', 'usage-head-actions', 'wb-winhead__actions');
        winHead.append(headIcon, headActions);
        const layerEl = node('section', 'usage-layer', 'usage-layer us-layer wb-winpanel');
        const choice = node('div', 'editor-choice', 'editor-choice'); choice.hidden = true;
        app.append(winHead, banners, layerEl, choice);
        document.body.append(app);

        let started = 0;
        const themes = [];
        const win = { addEventListener() {}, removeEventListener() {} };
        const open = (extra = {}) => {
          const page = createUsageWindowPage({ bridge, byId: id => document.getElementById(id), doc: document, win, startBridge: () => { started++; },
            setTheme: t => themes.push(t), ...extra });
          page.start();
          return page;
        };
        const press = (k, keyCode, f = {}) => document.fire('keydown', { type: 'keydown', key: k, code: k, keyCode, ctrlKey: false, altKey: false,
          shiftKey: false, metaKey: false, repeat: false, isComposing: false, defaultPrevented: false, prevented: false,
          preventDefault() { this.prevented = true; this.defaultPrevented = true; }, stopPropagation() {}, ...f });
        const scroll = () => one(layerEl, 'usage-scroll');
        const sectionEl = id => walk(layerEl, n => n.tagName === 'SECTION' && n.dataset.section === id)[0];
        const rowsOf = id => walk(sectionEl(id), n => n.tagName === 'TR').filter(tr => tr.parentNode.tagName === 'TBODY');
        const cells = tr => walk(tr, n => n.tagName === 'TD').map(td => td.textContent);
        const dockButton = () => one(headActions, 'usage-dock');
        const bars = {
          windows: [{ name: 'seven_day', percent: 58, resetsAt: '2026-11-13T16:00:00+01:00', at: '2026-11-10T11:43:00+01:00',
                      firstPercent: 54, firstAt: '2026-11-10T10:12:00+01:00' }],
          context: { tokens: 62000, windowSize: 200000, percent: 31, at: '2026-11-10T11:43:00+01:00' },
          forwarding: true, forwardingNote: null };
        const report = {
          top: [{ kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 117600, tokensPerLoad: 9800, count: 12, big: false, approx: false }],
          agents: [], instructions: [], reads: [],
          context: { last: null, lastAt: null, skillNames: [], mcpServerNames: [] },
          charsPerToken: 2, calibrated: false, hookFallback: false };
        const allowed = ['usage-ready', 'usage-dock', 'open-file', 'reveal-file', 'editor-chosen', 'clipboard-write', 'log', 'command'];
        const onlyAllowed = () => eq(sent().filter(m => !allowed.includes(m.type) || (m.type === 'command' && m.name !== 'close')).map(m => m.type), [],
          'nur Nachrichten der festen Liste (UsageWindowMessages)');
        const noLogs = () => eq(logs(), [], 'kein Protokoll (kein Fehler in einem Empfänger)');

        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-window-page.js", "bridge.js", "preview-dock-state.js", "icons.js")
            .Check(AgentWindowDom.FakeDom + Setup + body);

    [Fact]
    public void Start_schickt_genau_einmal_usage_ready() => Check("""
        const page = open();
        eq([started, sent()], [1, [{ type: 'usage-ready' }]], 'Bridge an, dann genau ein usage-ready');
        page.start();
        eq([started, sent().length], [1, 1], 'ein zweites start() tut nichts');
        host('config', { terminal: { theme: 'light' } });
        eq(themes, ['light'], 'Farbschema aus config');
        noLogs();
        """);

    [Fact]
    public void Terminalschema_aus_config() => Check("""
        // Plan „Terminal-Aussehen“, Task 2, Fix 1 (W1): .usage-layer liegt auf --term-background, also folgt das Fenster dem Schema.
        const schemes = [];
        open({ setTermScheme: s => schemes.push(s) });
        host('config', { terminal: { theme: 'light', colorScheme: 'windows' } });
        host('config', { sidebar: {} });
        eq([schemes.length, schemes[0], schemes[1]], [2, 'windows', undefined], 'Schema wie das Thema, fehlt es: undefined');
        noLogs();
        """);

    [Fact]
    public void Handschlag_rendert_Kopf_und_Bericht() => Check("""
        open();
        host('config', { terminal: { theme: 'dark' } });
        host('usage-init', { section: 'top' });
        host('usage', { bars });
        const note = one(layerEl, 'usage-note');
        eq([note.hidden, note.textContent.includes('wird nachgelesen')], [false, true], 'vor dem Bericht: „wird nachgelesen …“');
        eq(one(layerEl, 'usage-head').textContent.includes('Woche 58 %'), true, 'Kopf mit der Woche');
        host('usage-report', { report, backfilling: false });
        eq(cells(rowsOf('top')[0]).slice(0, 3), ['Anweisung', 'CLAUDE.md', '12×'], 'Größte Posten gezeichnet');
        eq(note.hidden, true, 'der Hinweis geht weg');
        host('usage-report', { report, backfilling: true });
        eq(note.hidden, false, 'wird weiter nachgelesen');
        host('usage', {});
        eq(one(layerEl, 'usage-head').textContent.includes('58 %'), false, 'usage ohne Balken: keine alte Zahl');
        noLogs();
        onlyAllowed();
        """);

    // „Andocken“ steht im Kopf des Fensters (#usage-head-actions), nicht in der Suchzeile; Symbol „usage“ im Kopf.
    [Fact]
    public void Andocken_steht_im_Kopf_des_Fensters() => Check("""
        open();
        eq([byClass(headActions, 'usage-dock').length, byClass(layerEl, 'usage-dock').length], [1, 0], 'Knopf im Kopf, nicht in der Suchzeile');
        eq([headIcon.childNodes.length, headIcon.childNodes[0].textContent], [1, ICONS.usage], 'Symbol „Nutzung“ im Kopf');
        noLogs();
        """);

    [Fact]
    public void Dock_Knopf_Andocken_schickt_usage_dock_mit_dem_Abschnitt() => Check("""
        open();
        host('usage-report', { report, backfilling: false });
        const button = dockButton();
        eq([plainWords(button.textContent), button.getAttribute('title'), button.getAttribute('aria-label')],
           [DOCK_IN.text, 'Zurück in die Reiterleiste des Cockpits', 'Andocken'], 'DOCK_IN, nicht DOCK_OUT');
        sent().length = 0;
        posted.length = 0;
        scroll().rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll().clientHeight = 400;
        sectionEl('context').rect = { top: 900, bottom: 1200, left: 0, right: 800 };
        button.click();
        eq(sent(), [{ type: 'usage-dock', section: 'top' }], 'Klick: usage-dock mit „top“');
        sectionEl('context').rect = { top: 20, bottom: 300, left: 0, right: 800 };
        scroll().scrollTop = 40; // ganz oben wäre es immer „top“ (R33)
        const enter = repeat => button.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        enter(false);
        enter(true);
        eq(sent().slice(1), [{ type: 'usage-dock', section: 'context' }], 'Eingabetaste einmal, mit „context“; gehaltene Taste nichts');
        noLogs();
        """);

    [Fact]
    public void usage_init_vor_dem_Bericht_rollt_erst_nach_ihm_und_darf_wiederkommen() => Check("""
        open();
        scroll().rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll().clientHeight = 400;
        scroll().scrollHeight = 3000;
        sectionEl('context').rect = { top: 900, bottom: 1200, left: 0, right: 800 };
        host('usage-init', { section: 'context' });
        eq(scroll().scrollTop, 0, 'ohne Inhalt noch nicht (der Abschnitt ist leer)');
        host('usage-report', { report, backfilling: false });
        eq(scroll().scrollTop, 900, 'nach dem ersten Bericht zum Kontext');
        host('usage-init', { section: 'top' });
        eq(scroll().scrollTop, 0, 'zurück zum Anfang');
        scroll().scrollTop = 700;
        host('usage-report', { report: { ...report, top: [] }, backfilling: false });
        eq(scroll().scrollTop, 700, 'spätere Berichte rollen nicht mehr');
        host('usage-init', { section: 'context' });
        eq(scroll().scrollTop, 1600, 'im Betrieb: ein neues usage-init springt gleich');
        host('usage-init', { section: 'unbekannt' });
        noLogs();
        """);

    [Fact]
    public void Tasten_im_Fenster() => Check("""
        open();
        host('usage-report', { report, backfilling: false });
        sent().length = 0;
        posted.length = 0;
        const close = press('w', 0x57, { ctrlKey: true });
        eq([close.prevented, sent()], [true, [{ type: 'command', name: 'close' }]], 'Strg+W: command close');
        posted.length = 0;
        const alt = press('F4', 0x73, { altKey: true });
        eq([alt.prevented, sent()], [true, [{ type: 'command', name: 'close' }]], 'Alt+F4: command close');
        posted.length = 0;
        const find = press('f', 0x46, { ctrlKey: true });
        eq([find.prevented, document.activeElement === one(layerEl, 'usage-search__input'), posted.length], [true, true, 0], 'Strg+F: Suchfeld, nichts gesendet');
        const esc = press('Escape', 0x1b);
        eq([esc.prevented, posted.length], [true, 0], 'Esc schließt nie das Fenster');
        const taken = press('Escape', 0x1b, { defaultPrevented: true });
        eq(taken.prevented, false, 'Esc im Suchfeld mit Text: schon genommen');
        for (const [k, code, f] of [['Tab', 0x09, { ctrlKey: true }], ['F12', 0x7b, {}], ['F', 0x46, { ctrlKey: true, shiftKey: true }]])
          eq([press(k, code, f).prevented, posted.length], [true, 0], `${k} verschluckt, nichts gesendet`);
        eq(press('a', 0x41).prevented, false, 'Buchstaben gehören dem Element');
        noLogs();
        """);

    [Fact]
    public void Hinweise_Oeffnen_mit_und_Fokus() => Check("""
        open();
        host('banner', { level: 'info', text: 'Pfad gesperrt', scope: null });
        eq(banners.textContent.includes('Pfad gesperrt'), true, 'Hinweis in der Hinweiszeile');
        host('editor-choice', { request: 1, editors: [{ id: 'code', name: 'VS Code' }] });
        eq(choice.hidden, false, '„Öffnen mit …“ offen');
        document.activeElement = document.body;
        host('focus');
        eq(document.activeElement === scroll(), true, 'Fokus aus dem Nichts in die Nutzung');
        noLogs();
        """);

    [Fact]
    public void Zusammenfassung_kopieren_geht_als_clipboard_write() => Check("""
        open();
        host('usage-report', { report, backfilling: false });
        sent().length = 0;
        posted.length = 0;
        const copy = walk(layerEl, n => n.className === 'button usage-copy')[0];
        copy.click();
        eq([sent().length, sent()[0].type, typeof sent()[0].text], [1, 'clipboard-write', 'string'], 'Zusammenfassung: clipboard-write');
        onlyAllowed();
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_scrollIntoView_und_ohne_Terminal_Nachrichten()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "wwwroot", "js");
        foreach (var file in new[] { "usage-window-page.js", "usage-main.js" })
        {
            var code = Regex.Replace(File.ReadAllText(Path.Combine(dir, file)), @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);
            Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|document\.write|scrollIntoView", code);
            Assert.DoesNotMatch(@"'(usage-open|usage-close|usage-undock|input|binary|resize|ready|paste-request|open-link)'", code);
        }
    }

    /// <summary>Knopf „Dock“ im Kopf des Fensters in Englisch.</summary>
    [Fact]
    public void Nutzung_Fenster_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-window-page.js", "bridge.js", "preview-dock-state.js", "icons.js")
        .Check(AgentWindowDom.FakeDom + Setup + """
        open();
        host('usage-report', { report, backfilling: false });
        const button = dockButton();
        eq([plainWords(button.textContent), button.getAttribute('title'), button.getAttribute('aria-label')],
           ['Dock', 'Back to the Cockpit tab bar', 'Dock'], 'Dock statt Andocken');
        eq(one(layerEl, 'usage-search__input').getAttribute('placeholder'), 'Search', 'Suchfeld');
        noLogs();
        """);
}
