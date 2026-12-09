// CentralStatsTests.cs – Tests des Bereichs „Statistik“ der Zentrale im Schein-DOM
// Zweck: prüft den Bereich so, wie der Host ihn bedient: fünfter Reiter ohne Zahl und Punkt, Strg+Tab durch
//        fünf Bereiche, central-area beim Wechsel, F6 und Eingabe im Band (Sprungleiste); Kopf mit Chips, „vorläufig“ und Kasten „Erstes
//        Zählen“ nur bei firstPass, Zahlen höchstens einmal je Sekunde; Zählzeile je Umfang und pausiert; Leisten und Quellenzeile mit dem
//        Datum der Tabelle; Überblick mit vier Feldern je Umfang, Token nach Art mit Tabelle und Balken (aria-hidden), Kasten „Gewicht
//        unbekannt“ und Lesehilfe; Ranglisten mit 10, „Alle ‹n› zeigen“, 200er-Schritten und „Weniger zeigen“ (Fokus bleibt), MCP-Server
//        aufklappen, Kreuztabelle mit th scope="row"; Drill-down wählt nur (Fokus auf h1, nie central-front); Sprungleiste mit Pfeilen,
//        Pos1, Ende und Eingabe (scrollTop, nie scrollIntoView); Anordnung unter der Maus gehalten, Umfang setzt sie zurück; „Zeitraum:
//        Alle“; angehängtes Cockpit; minimiert nichts gezeichnet; Texte aus Claudes Daten nur als Text.
//        Zeitzone der Engine Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10 Ortszeit (FakeDom).
// Stand: 2026-12-01
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-areas.js",
            "central-stats.js", "central-stats-format.js", "central-stats-view.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + body);

    /// <summary>Projekte Alpha und Beta, Übersicht wie vom Host (central-stats, HostMessages.CentralStats) mit bekannten Summen.</summary>
    internal const string Rig = """
        const P = 'C:\\Projekte\\Alpha', PK = 'p:c:\\projekte\\alpha';
        const B = 'D:\\Beta', BK = 'p:d:\\beta';
        const N = '\u202F';
        const RUN = G(1);
        const tabS = byId('central-tab-sessions'), tabF = byId('central-tab-files'), tabA = byId('central-tab-artifacts'), tabT = byId('central-tab-tasks');
        const tabX = byId('central-tab-stats');
        const paneS = byId('central-panel-sessions'), paneX = byId('central-panel-stats');
        const xscroll = byId('central-stats-scroll'), xjump = byId('central-stats-jump'), xbody = byId('central-stats-body'), xtitle = byId('central-stats-title');
        const xsrc = byId('central-stats-source'), xread = byId('central-stats-reading'), xreadBar = byId('central-stats-reading-bar'), xbars = byId('central-stats-bars');
        const xempty = byId('central-stats-empty'), xloading = byId('central-stats-loading'), xsections = byId('central-stats-sections');
        const cls = (n, c) => typeof n.className === 'string' && n.className.split(' ').includes(c);
        // Sichtbarer Text (ohne unsichtbare Texte und ohne die Beschriftungen der schmalen Tabelle) und gehörter Text (ohne aria-hidden).
        const seen = n => (n.nodeType === 3 ? n.data : cls(n, 'visually-hidden') || cls(n, 'wb-stattab__lab') || cls(n, 'wb-stattab__raw') || cls(n, 'wb-icon') ? '' : n.childNodes.map(seen).join(''));
        const heard = n => (n.nodeType === 3 ? n.data : n.getAttribute('aria-hidden') === 'true' ? '' : n.childNodes.map(heard).join(''));
        const xchips = () => walk(byId('central-stats-chips'), n => cls(n, 'wb-chip__text')).map(n => n.textContent);
        const sec = key => byId('central-stats-sec-' + key);
        const hOf = key => byId('central-stats-h-' + key);
        const htext = key => text(hOf(key), 'wb-stat__htext');
        const hcount = key => { const c = one(hOf(key), 'wb-count'); return c ? c.textContent : null; };
        const subOf = key => { const p = sec(key) ? one(sec(key), 'wb-stat__sub') : null; return p ? seen(p) : null; };
        const shownSections = () => xsections.children.flatMap(n => (n.tagName === 'SECTION' ? [n] : n.children.filter(c => c.tagName === 'SECTION')))
          .filter(s => !s.hidden).map(s => s.id.replace('central-stats-sec-', ''));
        const tbl = list => walk(xsections, n => n.tagName === 'TABLE' && n.dataset.list === list)[0] ?? null;
        const trs = list => (tbl(list) ? walk(tbl(list), n => n.tagName === 'TR' && n.dataset.key !== undefined) : []);
        const keysOf = list => trs(list).map(r => r.dataset.key);
        const cellOf = (tr, col) => tr.children.find(c => c.dataset.col === col) ?? null;
        const cell = (list, key, col) => { const tr = trs(list).find(r => r.dataset.key === key); const c = tr ? cellOf(tr, col) : null; return c ? seen(c).trim() : null; };
        const row3 = (list, key, cols) => cols.map(c => cell(list, key, c));
        const heads = list => (tbl(list) ? walk(tbl(list), n => n.tagName === 'TH' && n.getAttribute('scope') === 'col').map(n => n.textContent) : []);
        const caption = list => (tbl(list) ? walk(tbl(list), n => n.tagName === 'CAPTION')[0].textContent : null);
        const jumps = () => xjump.children.filter(b => b.tagName === 'BUTTON');
        const jumpLabels = () => jumps().map(b => text(b, 'wb-statarea__golabel'));
        const jumpTo = key => jumps().find(b => b.dataset.sec === key);
        const figs = () => byClass(xsections, 'wb-fig').map(f => [text(f, 'wb-fig__k'), seen(one(f, 'wb-fig__v')), seen(one(f, 'wb-fig__s'))]);
        const btn = (act, f = {}) => walk(xsections, n => n.tagName === 'BUTTON' && n.dataset.act === act && Object.entries(f).every(([k, v]) => n.dataset[k] === v))[0] ?? null;
        const visible = n => { for (let x = n; x; x = x.parentNode) if (x.hidden) return false; return true; };
        const D0 = '2026-10-21', D1 = '2026-10-20', D9 = '2026-10-12';
        const OPUS = 'claude-opus-5-5', HAIKU = 'claude-haiku-5-5', NEU = 'claude-sonnet-6-0-preview';
        const M1 = 1000000;
        const WEIGHTS = { date: '2026-10-20', models: {
          [OPUS]: { name: 'Opus 5.5', in: 4, w5: 5, w1h: 8, read: 0.2, out: 20, long: null },
          [HAIKU]: { name: 'Haiku 5.5', in: 1, w5: 1.25, w1h: 2, read: 0.1, out: 5, long: null } } };
        const CATALOG = [{ id: OPUS, name: 'Opus 5.5', window: 1000000, efforts: ['low', 'medium', 'high', 'xhigh', 'max'] },
          { id: HAIKU, name: 'Haiku 5.5', window: 200000, efforts: ['low', 'high'] }];
        // Sitzungen in stats.db: RUN und G(2) in Alpha, G(4) in Beta, G(7) in Alpha (central-state kennt sie nicht).
        const SS = [
          { id: RUN, cwd: P, baseline: 20000, baselineDay: D0, last: '2026-10-21T09:30:00.000Z' },
          { id: G(2), cwd: P, baseline: 40000, baselineDay: D1, last: '2026-10-20T18:00:00.000Z' },
          { id: G(4), cwd: B, baseline: 10000, baselineDay: D9, last: '2026-10-12T08:00:00.000Z' },
          { id: G(7), cwd: P, baseline: 5000, baselineDay: D0, last: '2026-10-21T08:00:00.000Z' },
        ];
        const u = (s, day, kind, key, model, answers, t = {}) => [s, day, kind, key, model, 0, answers, t.i ?? 0, t.w ?? 0, 0, t.r ?? 0, t.o ?? 0];
        // Verbrauch (Opus: Eingabe 4, Cache schreiben 5, lesen 0,2, Ausgabe 20; Haiku: 1, 1,25, 0,1, 5): A 21, B 13, C 5, D 3, E 1 = 43.
        const USAGE = () => [
          u(0, D0, 'all', 'main', OPUS, 10, { i: M1, w: M1, r: 10 * M1, o: M1 / 2 }),
          u(0, D0, 'all', 'agent', OPUS, 6, { i: M1 / 2, r: 5 * M1, o: M1 / 2 }),
          u(1, D1, 'all', 'main', OPUS, 4, { i: M1 / 4, w: M1 / 5, r: 5 * M1, o: M1 / 10 }),
          u(2, D9, 'all', 'main', HAIKU, 2, { i: M1, r: 10 * M1, o: M1 / 5 }),
          u(3, D0, 'all', 'main', OPUS, 2, { i: M1 / 4 }),
          u(0, D0, 'effort', 'high', OPUS, 16, { i: 1.5 * M1, w: M1, r: 15 * M1, o: M1 }),
          u(1, D1, 'effort', '', OPUS, 4, { i: M1 / 4, w: M1 / 5, r: 5 * M1, o: M1 / 10 }),
          u(2, D9, 'effort', 'low', HAIKU, 2, { i: M1, r: 10 * M1, o: M1 / 5 }),
          u(3, D0, 'effort', 'medium', OPUS, 2, { i: M1 / 4 }),
          u(0, D0, 'agent', 'Explore', OPUS, 6, { i: M1 / 2, r: 5 * M1, o: M1 / 2 }),
        ];
        const CTX = () => [[0, D0, 10, 400000, 60000], [1, D1, 4, 200000, 70000], [2, D9, 2, 30000, 20000], [3, D0, 2, 10000, 6000]];
        const t = (s, day, kind, key, calls, est, f = {}) => [s, day, kind, key, f.agent ?? 0, calls, est, f.images ?? 0, f.byUser ?? 0];
        const TOOLS = () => [
          t(0, D0, 'tool', 'Read', 5, 4000, { images: 1 }), t(0, D0, 'tool', 'Bash', 3, 1000), t(1, D1, 'tool', 'Grep', 2, 500),
          t(0, D0, 'skill', 'review', 2, 3000, { byUser: 1 }), t(0, D0, 'skill', 'design', 3, 1500), t(1, D1, 'skill', 'design', 1, 500, { byUser: 1 }),
          t(0, D0, 'mcp', 'context7/resolve', 2, 2000), t(0, D0, 'mcp', 'context7/docs', 1, 6000), t(1, D1, 'mcp', 'github/search', 1, 1000),
          t(0, D0, 'file', 'docs\\a.md', 3, 3000), t(1, D1, 'file', 'src\\b.cs', 1, 1000), t(0, D0, 'file', 'shot.png', 1, 0, { images: 1 }),
        ];
        const xmsg = (f = {}) => ({ failed: false, rebuilt: false, firstPass: false, archive: true, recentFrom: '2026-09-11', weights: WEIGHTS,
          catalog: CATALOG, sessions: SS, usage: USAGE(), context: CTX(), tools: TOOLS(), runs: [[0, D0, 'Explore', 2]], ...f });
        const xstate = (f = {}) => host('central-stats', xmsg(f));
        const xreading = (reading, firstPass = false) => host('central-stats-reading', { reading, firstPass });
        const projects = () => state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: P, title: 'Zweite in Alpha' }),
          row(G(3), { cwd: null, title: 'Ohne Ordner' }),
          row(G(4), { cwd: B, title: 'In Beta' }),
        ], { folders: [folder(P), folder(B)] });
        const showStats = (central = {}) => {
          open();
          config(central);
          projects();
          tabX.fire('click', { detail: 1 });
        };

        """;

    // ---------- Reiter und Zählen ----------

    [Fact]   // 4.1: fünfter und letzter Reiter „Statistik“ mit E9D2, nie gesperrt, ohne Zahl und ohne Punkt
    public void Reiter_Statistik_letzter_ohne_Zahl_und_Punkt() => Check("""
        open();
        config();
        projects();
        eq(byId('central-areas').children.map(n => n.id), ['central-tab-sessions', 'central-tab-files', 'central-tab-artifacts', 'central-tab-tasks', 'central-tab-stats'],
          'Reiterfolge: „Statistik“ als letzter');
        eq(CENTRAL_AREAS, ['sessions', 'files', 'artifacts', 'tasks', 'stats'], 'Bereiche');
        eq([tabX.getAttribute('role'), tabX.getAttribute('aria-selected'), tabX.getAttribute('tabindex'), tabX.getAttribute('aria-disabled'), paneX.hidden,
            tabX.getAttribute('aria-controls')], ['tab', 'false', '-1', null, true, 'central-panel-stats'], 'frei, nicht gewählt');
        eq([byClass(tabX, 'wb-count').length, byClass(tabX, 'wb-dot').length, text(tabX, 'wb-icon'), heard(tabX)], [0, 0, '\uE9D2', 'Statistik'],
          'ohne Zahl und Punkt; Symbol E9D2 aria-hidden, Name „Statistik“');
        xstate({ firstPass: true });
        xreading({ done: 3, total: 44, percent: 7, paused: false }, true);
        eq([byClass(tabX, 'wb-count').length, byClass(tabX, 'wb-dot').length, heard(tabX)], [0, 0, 'Statistik'], 'auch beim Zählen kein Punkt und keine Zahl');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        eq([tabX.getAttribute('aria-disabled'), paneX.hidden], [null, false], 'mit einer Sitzung ohne Ordner nie gesperrt');
        onlyAllowed();
        """);

    [Fact]   // 9: Strg+Tab und Strg+Umschalt+Tab durch fünf Bereiche („Statistik“ ist der letzte); Pfeile und Ende in der Reiterleiste
    public void Strg_Tab_durch_fuenf_Bereiche() => Check("""
        open();
        config();
        projects();
        byId('central-search').focus();
        const steps = (n, f = {}) => { const seen = []; for (let i = 0; i < n; i++) { docKey('Tab', 9, { ctrlKey: true, ...f }); seen.push(last('central-area').area); } return seen; };
        eq(steps(4), ['artifacts', 'tasks', 'stats', 'sessions'], 'ohne Projekt: „Dateien“ gesperrt, „Statistik“ vor dem Umlauf');
        rowEl(PK).fire('click', { detail: 1 });
        eq(steps(5), ['files', 'artifacts', 'tasks', 'stats', 'sessions'], 'mit Projekt: fünf Bereiche rundum');
        eq(steps(2, { shiftKey: true }), ['stats', 'tasks'], 'Strg+Umschalt+Tab rückwärts, von „Sitzungen“ zuerst „Statistik“');
        tabT.focus();
        press(tabT, 'ArrowRight');
        eq([last('central-area').area, document.activeElement === tabX], ['stats', true], '→ von „Aufgaben“ zu „Statistik“');
        press(tabX, 'ArrowRight');
        eq([last('central-area').area, document.activeElement === tabS], ['sessions', true], '→ von „Statistik“ rundum');
        press(tabS, 'End');
        eq([last('central-area').area, document.activeElement === tabX], ['stats', true], 'Ende: „Statistik“');
        onlyAllowed();
        """);

    [Fact]   // der Wechsel schickt central-area { area: 'stats' }; F6 durch Band, Sprungleiste und Rollfläche; Eingabe im Band
    public void central_area_stats_beim_Wechsel() => Check("""
        open();
        config();
        projects();
        tabX.fire('click', { detail: 1 });
        eq([last('central-area'), paneX.hidden, paneS.hidden, tabX.getAttribute('aria-selected'), tabX.getAttribute('tabindex')],
          [{ type: 'central-area', area: 'stats' }, false, true, 'true', '0'], 'Klick auf den Reiter');
        eq([regionOrder('stats', false), regionOrder('stats', false, true)],
          [['search', 'list', 'stats-jump', 'stats-scroll'], ['search', 'list', 'talks', 'stats-jump', 'stats-scroll']], 'Regionen (rein)');
        eq([xloading.hidden, xjump.hidden, xbody.getAttribute('aria-busy'), text(xloading, 'visually-hidden'), byClass(xloading, 'wb-statarea__skel').length],
          [false, true, 'true', 'Statistik wird gelesen …', 3], 'lädt: drei stille Platzhalter, keine Sprungleiste');
        const where = () => {
          const a = document.activeElement;
          if (a === byId('central-search')) return 'kopf';
          if (listEl.contains(a)) return 'liste';
          if (xjump.contains(a)) return 'sprung';
          if (a === xscroll) return 'fläche';
          return a.id || a.tagName;
        };
        byId('central-search').focus();
        const before = [];
        for (let i = 0; i < 3; i++) { docKey('F6', 117); before.push(where()); }
        eq(before, ['liste', 'fläche', 'kopf'], 'ohne Sprungleiste: F6 vom Band auf die Rollfläche');
        xstate();
        const seenRegions = [];
        for (let i = 0; i < 4; i++) { docKey('F6', 117); seenRegions.push(where()); }
        eq(seenRegions, ['liste', 'sprung', 'fläche', 'kopf'], 'F6: Liste → Sprungleiste → Rollfläche → Kopfzeile');
        docKey('F6', 117, { shiftKey: true });
        eq(where(), 'fläche', 'Umschalt+F6 rückwärts');
        press(rowEl('all'), 'Enter');
        eq([where(), document.activeElement === jumps()[0], count('central-front')], ['sprung', true, 0], 'Eingabe im Band: Fokus in die Sprungleiste');
        tabS.fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        eq(sent().filter(m => m.type === 'central-area').map(m => m.area).slice(-2), ['sessions', 'stats'], 'jeder Wechsel meldet den Bereich');
        onlyAllowed();
        """);

    [Fact]   // 4.5: Zählzeile je Umfang mit Balken „Zählen“; pausiert vom Host und bei nicht aktiver Zentrale; fertig ohne alten Stand
    public void Zaehlzeile_je_Umfang_und_pausiert() => Check("""
        showStats();
        xstate({ firstPass: true });
        eq(xread.hidden, true, 'ohne Zählstand keine Zeile');
        xreading({ done: 12, total: 44, percent: 27, paused: false }, true);
        const fill = one(xreadBar, 'wb-progress__fill');
        eq([xread.hidden, text(xread, 'wb-statarea__readtext'), xreadBar.getAttribute('role'), xreadBar.getAttribute('aria-label'), xreadBar.getAttribute('aria-valuenow'),
            fill.style.getPropertyValue('--wb-pct')], [false, 'Zählt nach … 12 von 44 Projekten, 27' + N + '%', 'progressbar', 'Zählen', '27', '27%'], 'Alle Projekte');
        rowEl(PK).fire('click', { detail: 1 });
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt dieses Projekt nach … 27' + N + '%', 'Projekt');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt das Projekt dieser Sitzung nach … 27' + N + '%', 'Sitzung');
        xreading({ done: 12, total: 44, percent: 30, paused: true }, true);
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt das Projekt dieser Sitzung nach … 30' + N + '% (pausiert, solange die Zentrale nicht aktiv ist)', 'pausiert (Host)');
        xreading({ done: 12, total: 44, percent: 31, paused: false }, true);
        win.fire('blur');
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt das Projekt dieser Sitzung nach … 31' + N + '% (pausiert, solange die Zentrale nicht aktiv ist)', 'Zentrale nicht aktiv');
        win.fire('focus');
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt das Projekt dieser Sitzung nach … 31' + N + '%', 'wieder aktiv');
        state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha', frame: 'framed', column: 1 }),
          row(G(4), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4712, title: 'In Beta', frame: 'framed', column: 2 }),
        ], { folders: [folder(P), folder(B)], frame: { maxColumns: 2, columns: [RUN, G(4)] } });
        rowEl('side').fire('click', { detail: 1 });
        eq(text(xread, 'wb-statarea__readtext'), 'Zählt die Projekte der Auswahl nach … 12 von 44, 31' + N + '%', 'Nebeneinander');
        xreading(null, false);
        eq([xread.hidden, text(xread, 'wb-statarea__readtext'), xreadBar.getAttribute('aria-valuenow'), fill.style.getPropertyValue('--wb-pct')], [true, '', null, ''],
          'fertig: die Zeile verschwindet ohne alten Stand');
        onlyAllowed();
        """);

    [Fact]   // Marke „vorläufig“ und Kasten „Erstes Zählen“ nur bei firstPass; Zahlen rücken höchstens je Sekunde vor
    public void vorlaeufig_und_Erstes_Zaehlen_nur_bei_firstPass() => Check("""
        showStats();
        xstate();
        const first = () => walk(xsections, n => cls(n, 'wb-stat__first'))[0] ?? null;
        eq([xchips(), first()], [['Alle Projekte', 'Alle Tage'], null], 'ohne firstPass: keine Marke, kein Kasten');
        advance(1000);
        xstate({ firstPass: true });
        const prov = walk(byId('central-stats-chips'), n => cls(n, 'wb-statarea__prov'))[0];
        eq([xchips(), prov.getAttribute('title'), text(first(), 'wb-callout__title'), text(first(), 'wb-callout__text'), text(first(), 'wb-icon'),
            sec('overview').children.indexOf(first()) < sec('overview').children.indexOf(one(sec('overview'), 'wb-statfigs'))],
          [['Alle Projekte', 'Alle Tage', 'vorläufig'], 'Noch nicht alle Projekte der Auswahl sind gezählt; die Anteile ändern sich noch.', 'Erstes Zählen',
            'Die Statistik zählt zum ersten Mal alle Projekte. Das dauert einige Minuten und läuft nur, solange dieser Bereich offen und die Zentrale aktiv ist. '
            + 'Bis dahin sind alle Zahlen vorläufig; Projekte, die noch fehlen, stehen am Ende der Tabelle.', '\uE946', true],
          'firstPass: Marke gestrichelt mit Tooltip, Kasten über den Kennzahlen');
        rowEl(PK).fire('click', { detail: 1 });
        eq(text(first(), 'wb-callout__text').startsWith('Die Statistik zählt zum ersten Mal dieses Projekt. Das dauert etwas'), true, 'Projekt: eigener Satz');
        rowEl('all').fire('click', { detail: 1 });
        // Zahlen höchstens einmal je Sekunde (G3 a, 8): ein neuer Stand gleich danach wartet bis zur nächsten Sekunde.
        eq(cell('tools', 'Bash', 'calls'), '3', 'vorher');
        xstate({ firstPass: true, tools: TOOLS().map(r => (r[3] === 'Bash' ? t(0, D0, 'tool', 'Bash', 7, 1000) : r)) });
        eq(cell('tools', 'Bash', 'calls'), '3', 'neue Zahlen nicht sofort');
        advance(999);
        eq(cell('tools', 'Bash', 'calls'), '3', 'noch nicht');
        advance(1);
        eq(cell('tools', 'Bash', 'calls'), '7', 'nach einer Sekunde');
        xreading(null, false);
        advance(1000); // Marke und Kasten folgen den Zahlen im 1-s-Takt (Fix-Runde 1, Code-K3)
        eq([xchips(), first()], [['Alle Projekte', 'Alle Tage'], null], 'erster Durchgang fertig: beides weg');
        onlyAllowed();
        """);

    // ---------- Leisten und Quellen ----------

    [Fact]   // 4.5, 4.14: Leiste „nicht lesbar“ mit dem letzten Stand darunter, „zählt nach einem Update neu“; weg mit dem nächsten Erfolg
    public void Leiste_nicht_lesbar_und_neu_nach_Update() => Check("""
        showStats();
        host('central-stats', { failed: true });
        const bar = () => xbars.children[0] ?? null;
        eq([xloading.hidden, xbars.children.length, text(bar(), 'wb-statarea__notice-title'), text(bar(), 'wb-icon'), bar().getAttribute('role')],
          [false, 1, 'Die Statistik ließ sich gerade nicht lesen.', '\uE7BA', 'status'], 'gescheitert vor dem ersten Stand: Leiste, es lädt weiter');
        xstate();
        eq([xloading.hidden, xbars.children.length, keysOf('projects')], [true, 0, [PK, BK]], 'erster Stand');
        host('central-stats', { failed: true });
        const failedBar = bar();
        eq([text(failedBar, 'wb-statarea__notice-text'), keysOf('projects'), cls(failedBar, 'wb-statarea__notice--info')],
          ['Vielleicht ist die Datei kurz belegt. Die Zentrale versucht es gleich wieder; bis dahin steht hier der letzte Stand. Einzelheiten stehen im Protokoll der Zentrale.',
            [PK, BK], false], 'gescheitert: der letzte Stand bleibt darunter');
        host('central-stats', { failed: true });
        eq(bar() === failedBar, true, 'dieselbe Leiste wird nicht neu gebaut (role status meldet sich einmal)');
        advance(1000);
        xstate({ rebuilt: true, firstPass: true });
        eq([xbars.children.length, cls(bar(), 'wb-statarea__notice--info'), text(bar(), 'wb-icon'), text(bar(), 'wb-statarea__notice-title'), text(bar(), 'wb-statarea__notice-text'),
            xchips().includes('vorläufig')], [1, true, '\uE946', 'Die Statistik zählt nach einem Update neu.',
            'Das Cockpit zählt jetzt genauer; bis der Durchgang fertig ist, sind die Zahlen vorläufig.', true], 'neues Schema: Hinweis, danach wie das erste Zählen');
        advance(1000);
        xstate();
        eq(xbars.children.length, 0, 'nächster Erfolg: Leiste weg');
        onlyAllowed();
        """);

    [Fact]   // Quellenzeile mit und ohne lesbares Agenten-Archiv; bei „Alle“ der Satz „– „Alle“ ist darum unvollständig.“
    public void Quellenzeile_mit_und_ohne_Archiv_und_Alle_unvollstaendig() => Check("""
        showStats();
        eq([xsrc.textContent, xsrc.hidden], ['', false], 'vor dem ersten Stand: leer, hält die Höhe');
        xstate();
        eq(xsrc.textContent, 'Aus Claudes Protokollen auf diesem Rechner und den Kopien im Agenten-Archiv, nur gelesen; gewichtet nach der Preisliste der Modelle vom 20.10.2026.',
          'mit Archiv');
        advance(1000);
        xstate({ archive: false });
        eq(xsrc.textContent, 'Aus Claudes Protokollen auf diesem Rechner, nur gelesen; gewichtet nach der Preisliste der Modelle vom 20.10.2026. '
          + 'Ohne Agenten-Archiv fehlen Sitzungen, deren Protokoll Claude schon entfernt hat – „Alle“ ist darum unvollständig.', 'ohne Archiv, Zeitraum „Alle“');
        byId('central-period').children.find(b => b.dataset.value === '7d').fire('click', { detail: 1 });
        eq(xsrc.textContent.endsWith('Ohne Agenten-Archiv fehlen Sitzungen, deren Protokoll Claude schon entfernt hat.'), true, '7 Tage: ohne den Satz zu „Alle“');
        eq(xchips(), ['Alle Projekte', '7 Tage'], 'Chip des Zeitraums');
        onlyAllowed();
        """);

    [Fact]   // das Datum der Tabelle kommt aus der Nachricht, nie fest; „So zählt die Statistik“ zu beim ersten Zeigen, gemerkt
    public void Datum_der_Tabelle_aus_der_Nachricht() => Check("""
        showStats();
        xstate();
        eq(xsrc.textContent.endsWith('vom 20.10.2026.'), true, 'Datum aus weights.date');
        advance(1000);
        xstate({ weights: { ...WEIGHTS, date: '2026-11-02' } });
        eq(xsrc.textContent.endsWith('vom 02.11.2026.'), true, 'neue Tabelle: neues Datum, keine Leiste');
        eq(xbars.children.length, 0, 'keine Leiste für neue Gewichte');
        const toggle = byId('central-stats-how-toggle');
        eq([toggle.getAttribute('aria-expanded'), toggle.getAttribute('aria-controls'), seen(toggle), byId('central-stats-how')], ['false', 'central-stats-how', 'So zählt die Statistik', null],
          'zu beim ersten Zeigen');
        toggle.fire('click', { detail: 1 });
        const facts = byId('central-stats-how');
        const dts = walk(facts, n => n.tagName === 'DT').map(n => n.textContent);
        const dds = walk(facts, n => n.tagName === 'DD').map(n => n.textContent);
        eq([toggle.getAttribute('aria-expanded'), text(toggle, 'wb-icon'), facts.tagName, dts], ['true', '\uE70D', 'DL',
          ['Gezählt', 'Anteil', 'Geschätzt (≈)', 'Grundlast', 'Kontext höchstens', 'Zeitraum', 'Quellen']], 'aufgeklappt: Faktenkarte 4.13');
        eq(dds[1], 'Token je Art mal Gewicht: neue Eingabe 1, Cache schreiben 1,25 (für eine Stunde 2), Cache lesen 0,05 bis 0,1, Ausgabe 5 '
          + '– mal dem Grundpreis des Modells (Opus 5.5 1, Haiku 5.5 0,25). Preisliste der Modelle vom 02.11.2026.', 'Faktoren und Datum aus der Tabelle');
        rowEl(PK).fire('click', { detail: 1 });
        eq([byId('central-stats-how-toggle').getAttribute('aria-expanded'), byId('central-stats-how') !== null], ['true', true], 'bleibt beim Umfangswechsel offen (Speicher der Seite)');
        onlyAllowed();
        """);

    // ---------- Überblick und Listen ----------

    [Fact]   // 4.2, 4.7: Überblick mit vier Feldern je Umfang (Alle, Projekt, Sitzung, Nebeneinander); Abschnitte und Sprungleiste je Umfang
    public void Ueberblick_vier_Felder_je_Umfang() => Check("""
        showStats();
        xstate();
        const group = one(xsections, 'wb-statfigs');
        eq([group.getAttribute('role'), group.getAttribute('aria-label'), htext('overview'), hcount('overview'), subOf('overview')],
          ['group', 'Überblick', 'Überblick', null, 'Verbrauch der Auswahl insgesamt; alle Anteile beziehen sich darauf.'], 'Überblick, Untertitel nach dem Zeitraum');
        eq(figs(), [['Projekte', '2', 'mit Antworten insgesamt'], ['Antworten', '24', 'davon 6 in Agenten'], ['Aus dem Cache', '88' + N + '%', 'des Eingelesenen'],
          ['Grundlast', '≈64' + N + '%', 'des Eingelesenen · Ø 19' + N + 'k, höchstens 40' + N + 'k']], 'Alle Projekte');
        const cacheBar = walk(byClass(xsections, 'wb-fig')[2], n => cls(n, 'wb-progress'))[0];
        eq([cacheBar.getAttribute('aria-hidden'), one(cacheBar, 'wb-progress__fill').style.getPropertyValue('--wb-pct'), heard(byClass(xsections, 'wb-fig')[3])],
          ['true', '87.7%', 'Grundlastungefähr 64' + N + '%des Eingelesenen · Ø 19' + N + 'k, höchstens 40' + N + 'k'],
          'Balken „Aus dem Cache“ aria-hidden; „≈“ für Bildschirmleser als „ungefähr“');
        eq([shownSections(), jumpLabels()], [['overview', 'hints', 'projects', 'models', 'agents', 'skills', 'tools', 'mcp', 'files', 'how'],
          ['Überblick', 'Hinweise', 'Projekte', 'Modelle und Effort', 'Agenten', 'Skills', 'Werkzeuge', 'MCP-Server', 'Dateien']], 'Abschnitte bei „Alle Projekte“');
        rowEl(PK).fire('click', { detail: 1 });
        eq(figs(), [['Anteil am Ganzen', '93' + N + '%', 'aller Projekte insgesamt'], ['Antworten', '22', 'davon 6 in Agenten'], ['Aus dem Cache', '86' + N + '%', 'des Eingelesenen'],
          ['Grundlast', '≈64' + N + '%', 'des Eingelesenen · Ø 22' + N + 'k, höchstens 40' + N + 'k']], 'Projekt');
        eq([shownSections(), jumpLabels()[2], xchips()], [['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files', 'how'], 'Sitzungen', ['Alpha', P, 'Alle Tage']],
          'Projekt: Sitzungen statt Projekte, Chips mit Pfad');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(figs(), [['Anteil am Projekt', '85' + N + '%', '79' + N + '% aller Projekte insgesamt'], ['Antworten', '16', 'davon 6 in Agenten'],
          ['Aus dem Cache', '86' + N + '%', 'des Eingelesenen'], ['Grundlast', '20' + N + 'k', '≈50' + N + '% des Eingelesenen · Kontext höchstens 60' + N + 'k']], 'Sitzung');
        eq([shownSections(), xchips()], [['overview', 'models', 'agents', 'skills', 'tools', 'mcp', 'files', 'how'], ['Sitzung „Läuft in Alpha“', 'Alpha', 'Alle Tage']], 'Sitzung: ohne Ranglisten der Sitzungen');
        state([
          row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha', frame: 'framed', column: 1 }),
          row(G(4), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4712, title: 'In Beta', frame: 'framed', column: 2 }),
        ], { folders: [folder(P), folder(B)], frame: { maxColumns: 2, columns: [RUN, G(4)] } });
        rowEl('side').fire('click', { detail: 1 });
        eq([figs()[0], figs()[1], xchips(), subOf('sessions'), keysOf('sessions')], [['Anteil am Ganzen', '86' + N + '%', 'aller Projekte insgesamt'], ['Antworten', '18', 'davon 6 in Agenten'],
          ['Nebeneinander, 2 Sitzungen', 'Alle Tage'], 'Die Sitzungen der Spalten, nach Anteil am Verbrauch der Auswahl.', ['s:' + RUN, 's:' + G(4)]], 'Nebeneinander');
        eq([cell('sessions', 's:' + RUN, 'name'), cell('sessions', 's:' + G(4), 'name')], ['Läuft in Alpha Alpha 11:30', 'In Beta Beta 12.10.'], 'mit Projekt und Zeit');
        onlyAllowed();
        """);

    [Fact]   // Tabelle „Token nach Art“ trägt alle Werte; die zwei gestapelten Balken sind aria-hidden, Segmente mit Tooltip
    public void Token_nach_Art_Tabelle_und_Balken_aria_hidden() => Check("""
        showStats();
        xstate();
        const kinds = one(xsections, 'wb-statkinds');
        const table = walk(kinds, n => n.tagName === 'TABLE')[0];
        eq([walk(table, n => n.tagName === 'CAPTION')[0].textContent, cls(walk(table, n => n.tagName === 'CAPTION')[0], 'visually-hidden'),
            walk(table, n => n.tagName === 'TH').map(n => [n.textContent, n.getAttribute('scope')])],
          ['Token nach Art', true, [['Art', 'col'], ['Token', 'col'], ['Anteil an den Token', 'col'], ['Anteil am Verbrauch', 'col']]], 'Kopf der Tabelle');
        const kindRows = walk(table, n => n.tagName === 'TR').slice(1).map(tr => tr.children.map(td => seen(td)));
        eq(kindRows, [['Neue Eingabe', '3' + N + 'M', '8,5' + N + '%', '21' + N + '%'], ['Cache schreiben', '1,2' + N + 'M', '3,4' + N + '%', '14' + N + '%'],
          ['Cache lesen', '30' + N + 'M', '85' + N + '%', '12' + N + '%'], ['Ausgabe', '1,3' + N + 'M', '3,7' + N + '%', '53' + N + '%'],
          ['Zusammen', '35,5' + N + 'M', '100' + N + '%', '100' + N + '%']], 'Zeilen mit rohen Token, Anteil an den Token und am Verbrauch');
        const tokenCell = walk(table, n => n.tagName === 'TR')[1].children[1];
        eq(heard(tokenCell), '3 Millionen', 'Token für Bildschirmleser ausgeschrieben');
        const swatches = byClass(table, 'wb-statkinds__sw');
        eq([swatches.length, swatches.map(s => s.getAttribute('aria-hidden')), swatches.map(s => s.className.split(' ')[1])],
          [4, ['true', 'true', 'true', 'true'], ['wb-statkinds__sw--input', 'wb-statkinds__sw--write', 'wb-statkinds__sw--read', 'wb-statkinds__sw--out']], 'Farbfelder vor dem Wort');
        const bars = one(kinds, 'wb-statkinds__bars');
        const stacks = byClass(bars, 'wb-statkinds__stack');
        eq([bars.getAttribute('aria-hidden'), byClass(bars, 'wb-statkinds__label').map(n => n.textContent), stacks.length,
            stacks[0].children.map(s => s.getAttribute('title')), stacks[1].children.map(s => Math.round(Number(s.style.getPropertyValue('flex-grow')) * 1000) / 1000)],
          ['true', ['Token', 'Verbrauch'], 2, ['Neue Eingabe: 8,5' + N + '% der Token', 'Cache schreiben: 3,4' + N + '% der Token', 'Cache lesen: 85' + N + '% der Token',
            'Ausgabe: 3,7' + N + '% der Token'], [20.93, 13.953, 11.628, 53.488]],
          'zwei Balken „Token“ und „Verbrauch“ (aria-hidden), Segmente in der Folge der Tabelle');
        onlyAllowed();
        """);

    [Fact]   // Kasten „‹n› Antworten mit Gewicht unbekannt“ mit den Kennungen; Marken an Modell, Kreuztabelle und Projekt
    public void Kasten_Gewicht_unbekannt_mit_Kennungen() => Check("""
        showStats();
        xstate({ usage: [...USAGE(), u(1, D1, 'all', 'main', NEU, 150, { i: 3 * M1, r: 9 * M1 }), u(1, D1, 'effort', 'high', NEU, 150, { i: 3 * M1, r: 9 * M1 }),
          u(2, D9, 'all', 'main', 'claude-x-1', 1, { i: M1 })] });
        const box = walk(xsections, n => cls(n, 'wb-stat__unknown'))[0];
        eq([text(box, 'wb-callout__title'), text(box, 'wb-callout__text'), text(box, 'wb-icon')],
          ['151 Antworten mit Gewicht unbekannt', 'Claude nennt dafür das Modell „claude-sonnet-6-0-preview“, „claude-x-1“, das die Tabelle der Gewichte dieses Cockpits '
            + 'noch nicht kennt. Ihre Token stehen unter „Modelle und Effort“; in keinem Anteil zählen sie mit. Mit einem Update des Cockpits kommen neue Gewichte dazu.',
            '\uE9CE'], 'Kasten mit Zahl und Kennungen (Komma)');
        const kinds = one(sec('overview'), 'wb-statkinds');
        eq(sec('overview').children.indexOf(box) > sec('overview').children.indexOf(kinds), true, 'unter „Token nach Art“');
        eq(subOf('overview'), 'Verbrauch der Auswahl insgesamt; alle Anteile beziehen sich darauf (ohne die Antworten mit Gewicht unbekannt).', 'Untertitel');
        eq([keysOf('models'), cell('models', NEU, 'name'), cell('models', NEU, 'share'), cell('models', NEU, 'answers'), cell('models', NEU, 'answerShare')],
          [[OPUS, HAIKU, NEU, 'claude-x-1'], NEU, 'Gewicht unbekannt', '150', '–'], 'Modelle: Kennung, Marke statt Anteil, am Ende nach rohen Token');
        const unknownName = walk(trs('models').find(r => r.dataset.key === NEU), n => cls(n, 'wb-mono'))[0];
        eq([unknownName.textContent, unknownName.getAttribute('title')], [NEU, NEU], 'unbekannt: Kennung in Cascadia mit Tooltip');
        eq([cell('models', OPUS, 'name'), walk(trs('models')[0], n => n.getAttribute && n.getAttribute('title') === OPUS).length > 0], ['Opus 5.5', true], 'bekannt: Name, Tooltip die Kennung');
        const pairRow = trs('pair').find(r => r.dataset.key === NEU);
        eq([seen(pairRow.children[0]).trim(), row3('pair', NEU, ['e:low', 'e:medium', 'e:high', 'total'])],
          [NEU + ' Gewicht unbekannt', ['–', '–', '150 Antw.', '150 Antw.']], 'Kreuztabelle: Kennung mit Marke, Zellen mit der Zahl der Antworten');
        eq([cell('projects', PK, 'name'), cell('projects', BK, 'name')], ['Alpha teils Gewicht unbekannt', 'Beta teils Gewicht unbekannt'], 'Projekte: Marke „teils Gewicht unbekannt“');
        const mark = walk(trs('projects')[0], n => cls(n, 'wb-stattab__mark'))[0];
        eq([text(mark, 'wb-icon'), mark.getAttribute('aria-hidden')], ['\uE9CE', null], 'Marke mit Symbol, als Text gelesen');
        onlyAllowed();
        """);

    [Fact]   // Lesehilfe immer sichtbar (role note), „Gewicht unbekannt“ nur, wenn es solche Antworten gibt
    public void Lesehilfe_sichtbar_Gewicht_unbekannt_nur_wenn_da() => Check("""
        showStats();
        xstate();
        const legend = () => walk(xsections, n => cls(n, 'wb-stat__legend'))[0];
        const legendKeys = () => walk(legend(), n => n.tagName === 'LI').map(li => li.dataset.key);
        eq([legend().getAttribute('role'), legend().getAttribute('aria-label'), text(legend(), 'wb-stat__legendtitle'), legendKeys(), visible(legend())],
          ['note', 'Lesehilfe', 'Lesehilfe', ['share', 'approx', 'baseline'], true], 'drei Punkte ohne unbekannte Modelle');
        const approx = walk(legend(), n => n.tagName === 'LI')[1];
        eq([seen(approx), heard(approx).startsWith('ungefähr')],
          ['≈ – geschätzt aus der Größe der Ergebnisse, nicht gemessen. Geschätzte Listen haben ihren eigenen Anteil: den an allen Ergebnissen der Liste.', true],
          '„≈“ sichtbar, für Bildschirmleser „ungefähr“');
        eq(seen(walk(legend(), n => n.tagName === 'LI')[0]), 'Anteil – Verbrauch gewichtet nach der Preisliste der Modelle: Ausgabe zählt am meisten, Cache lesen am wenigsten.',
          'Wortlaut 4.7');
        advance(1000);
        xstate({ usage: [...USAGE(), u(1, D1, 'all', 'main', NEU, 3, { i: M1 })] });
        eq(legendKeys(), ['share', 'approx', 'baseline', 'unknown'], 'mit unbekanntem Modell vier Punkte');
        eq(seen(walk(legend(), n => n.tagName === 'LI')[3]), 'Gewicht unbekannt – das Modell fehlt in der Tabelle des Cockpits; seine Antworten zählen in keinem Anteil.', 'vierter Punkt');
        onlyAllowed();
        """);

    [Fact]   // 4.8: genaue und geschätzte Ranglisten mit 10 Zeilen, „Alle ‹n› zeigen“ (bis 200), „‹k› weitere zeigen“, „Weniger zeigen“; Fokus bleibt
    public void Ranglisten_10_dann_Alle_n_zeigen_200_Weniger_Fokus_bleibt() => Check("""
        showStats();
        const many = [];
        for (let i = 0; i < 450; i++) many.push(t(0, D0, 'tool', 'W' + String(i).padStart(3, '0'), 1, 10000 - i));
        xstate({ tools: many });
        const more = () => btn('more', { list: 'tools' }), less = () => btn('less', { list: 'tools' });
        eq([trs('tools').length, visible(more()), seen(more()), visible(less()), caption('tools'), hcount('tools')],
          [10, true, 'Alle 450 zeigen', false, 'Werkzeuge nach geschätzter Größe der Ergebnisse, die ersten 10 von 450', '450'], 'die ersten 10');
        more().focus();
        more().fire('click', { detail: 1 });
        eq([trs('tools').length, seen(more()), visible(less()), document.activeElement === more(), caption('tools')],
          [200, '200 weitere zeigen', true, true, 'Werkzeuge nach geschätzter Größe der Ergebnisse, die ersten 200 von 450'], '„Alle 450 zeigen“ zeigt 200; der Fokus bleibt');
        press(more(), 'Enter');
        eq([trs('tools').length, seen(more()), document.activeElement === more()], [400, '50 weitere zeigen', true], 'Eingabe: 200 weitere');
        more().fire('click', { detail: 1 });
        eq([trs('tools').length, visible(more()), document.activeElement === less(), caption('tools')],
          [450, false, true, 'Werkzeuge nach geschätzter Größe der Ergebnisse'], 'alle: der Fokus geht auf „Weniger zeigen“, das an seine Stelle tritt');
        less().fire('click', { detail: 1 });
        eq([trs('tools').length, seen(more()), visible(less()), document.activeElement === more()], [10, 'Alle 450 zeigen', false, true], '„Weniger zeigen“: wieder 10');
        eq([trs('projects').length, btn('more', { list: 'projects' }) === null || !visible(btn('more', { list: 'projects' }))], [2, true], 'zwei Projekte: kein Knopf');
        more().fire('click', { detail: 1 });
        rowEl(PK).fire('click', { detail: 1 });
        eq(trs('tools').length, 200, 'die Länge bleibt je Liste gemerkt (Speicher der Seite)');
        onlyAllowed();
        """);

    [Fact]   // 4.9, 4.11, 4.12: Projekte, Sitzungen, Agenten und geschätzte Listen mit den Spalten und Werten aus den Summen
    public void Ranglisten_Spalten_und_Werte() => Check("""
        showStats();
        xstate();
        eq(heads('projects'), ['Projekt', 'Anteil', 'Sitzungen', 'Neue Eingabe', 'Cache schreiben', 'Cache lesen', 'Ausgabe', 'Aus dem Cache', 'Grundlast Ø / höchstens',
          'Grundlast, Anteil', 'Kontext höchstens'], 'Spalten „Projekte“');
        const cols = ['name', 'share', 'sessions', 'input', 'write', 'read', 'out', 'cache', 'baselineAvgMax', 'baselineShare', 'contextMax'];
        eq(row3('projects', PK, cols), ['Alpha', '93' + N + '%', '3', '2' + N + 'M', '1,2' + N + 'M', '20' + N + 'M', '1,1' + N + 'M', '86' + N + '%', '22' + N + 'k / 40' + N + 'k',
          '≈64' + N + '%', '70' + N + 'k · 7,0' + N + '%'], 'Alpha');
        eq(row3('projects', BK, cols), ['Beta', '7,0' + N + '%', '1', '1' + N + 'M', '0', '10' + N + 'M', '200' + N + 'k', '91' + N + '%', '10' + N + 'k / 10' + N + 'k',
          '≈67' + N + '%', '20' + N + 'k · 10' + N + '%'], 'Beta (Fenster des meistgenutzten Modells)');
        eq([caption('projects'), hcount('projects'), subOf('projects')],
          ['Projekte nach Verbrauch', '2', 'Nach Anteil am Verbrauch. Grundlast: Kontext der ersten Antwort einer Sitzung; ihr Anteil ist geschätzt.'], 'Kopf „Projekte“');
        const pick = btn('pick', { key: PK });
        eq([pick.getAttribute('title'), pick.textContent, cls(pick, 'wb-link')], ['Projekt „Alpha“ links wählen', 'Alpha', true], 'Textknopf mit Tooltip');
        eq(heads('tools'), ['Werkzeug', 'Anteil ≈', 'Aufrufe', 'Token ≈', 'Token je Aufruf ≈'], 'Spalten geschätzt');
        eq([row3('tools', 'Read', ['share', 'calls', 'est', 'perCall']), row3('tools', 'Grep', ['share', 'calls', 'est', 'perCall'])],
          [['≈73' + N + '%', '5', '≈4' + N + 'k', '≈800'], ['≈9,1' + N + '%', '2', '≈500', '≈250']], 'geschätzte Werte mit „≈“, Anteil an der Liste');
        eq(subOf('tools'), '≈Größe der Ergebnisse, auch aus Agenten; ohne MCP-Werkzeuge, Skills und den Aufruf von Agenten.', 'Untertitel mit „≈“');
        eq([keysOf('skills'), cell('skills', 'review', 'name'), cell('skills', 'design', 'name')], [['review', 'design'], '/review von dir', 'design 1 von dir'], 'Skills: „von dir“');
        eq([keysOf('files'), heads('files'), row3('files', 'c:\\projekte\\alpha|docs\\a.md', ['name', 'project', 'share', 'calls', 'est'])],
          [['c:\\projekte\\alpha|docs\\a.md', 'c:\\projekte\\alpha|src\\b.cs', 'c:\\projekte\\alpha|shot.png'], ['Datei', 'Projekt', 'Anteil ≈', 'Lesevorgänge', 'Token ≈', 'Token je Lesen ≈'],
            ['a.md docs', 'Alpha', '≈75' + N + '%', '3', '≈3' + N + 'k']], 'Dateien mit Spalte „Projekt“');
        eq([row3('files', 'c:\\projekte\\alpha|shot.png', ['name', 'share', 'est', 'perCall']), walk(trs('files')[2], n => n.getAttribute && n.getAttribute('title') === 'Bilder zählen nur als Aufruf, ohne Token.').length > 0],
          [['shot.png Bild', '≈0' + N + '%', '–', '–'], true], 'Bild: Marke, Token „–“ mit Tooltip, Anteil 0');
        eq(subOf('files'), '≈Größe der gelesenen Inhalte (Werkzeug „Read“), Pfad relativ zum Projekt. Bilder zählen nur als Aufruf, ohne Token.', 'Untertitel mit Bildern');
        eq([row3('agents', 'Explore', ['name', 'share', 'runs']), text(sec('agents'), 'wb-stat__foot')],
          [['Explore', '30' + N + '%', '2'], 'Agenten zusammen: 30' + N + '% des Verbrauchs; der Rest entfällt auf die Hauptsitzungen.'], 'Agenten mit Läufen und Fuß');
        const grid = one(xsections, 'wb-stat__grid');
        eq(grid.children.map(s => s.id), ['central-stats-sec-skills', 'central-stats-sec-tools', 'central-stats-sec-mcp'], 'geschätzte Listen im Raster, Dateien darunter');
        rowEl(PK).fire('click', { detail: 1 });
        eq([keysOf('sessions'), row3('sessions', 's:' + G(7), ['name', 'share']), btn('pick', { key: 's:' + G(7) })],
          [['s:' + RUN, 's:' + G(2), 's:' + G(7)], ['Sitzung 0b1c2d3e 10:00', '2,5' + N + '%'], null], 'unbekannte Sitzung als Text, Zeit der letzten Antwort');
        eq([row3('sessions', 's:' + G(2), ['name', 'share', 'answers', 'baseline', 'baselineShare', 'contextMax']), heads('files').includes('Projekt')],
          [['Zweite in Alpha gestern', '13' + N + '%', '4', '40' + N + 'k', '≈80' + N + '%', '70' + N + 'k · 7,0' + N + '%'], false], 'Sitzung mit Grundlast; Dateien ohne Projekt');
        onlyAllowed();
        """);

    [Fact]   // 4.12: MCP-Server aufklappen (aria-expanded, Name „‹Server›, ‹n› Werkzeuge“), Werkzeuge eingerückt mit unsichtbarem Vorsatz
    public void MCP_aufklappen_aria_expanded() => Check("""
        showStats();
        xstate();
        const tog = server => btn('mcp', { key: server });
        eq([keysOf('mcp'), tog('context7').getAttribute('aria-expanded'), tog('context7').getAttribute('aria-label'), tog('github').getAttribute('aria-label'),
            text(tog('context7'), 'wb-icon'), cell('mcp', 'context7', 'name'), cell('mcp', 'context7', 'share')],
          [['context7', 'github'], 'false', 'context7, 2 Werkzeuge', 'github, 1 Werkzeug', '\uE76C', 'context7 2 Werkzeuge', '≈89' + N + '%'], 'zu');
        tog('context7').focus();
        tog('context7').fire('click', { detail: 1 });
        const child = trs('mcp').find(r => r.dataset.key === 'context7/docs');
        eq([keysOf('mcp'), tog('context7').getAttribute('aria-expanded'), text(tog('context7'), 'wb-icon'), document.activeElement === tog('context7'),
            cls(child, 'wb-stattab__row--child'), text(child, 'visually-hidden'), cell('mcp', 'context7/docs', 'name'), cell('mcp', 'context7/docs', 'share')],
          [['context7', 'context7/docs', 'context7/resolve', 'github'], 'true', '\uE70D', true, true, 'Werkzeug von context7: ', 'docs', '≈67' + N + '%'],
          'auf: Werkzeuge mit Anteil an allen MCP-Ergebnissen; der Fokus bleibt am Aufklapper');
        press(tog('context7'), 'Enter');
        eq([keysOf('mcp'), tog('context7').getAttribute('aria-expanded'), document.activeElement === tog('context7')], [['context7', 'github'], 'false', true], 'Eingabe klappt zu');
        tog('context7').fire('click', { detail: 1 });
        rowEl(PK).fire('click', { detail: 1 });
        eq(tog('context7').getAttribute('aria-expanded'), 'true', 'aufgeklappt bleibt gemerkt');
        onlyAllowed();
        """);

    [Fact]   // Kreuztabelle Modell × Effort mit th scope="row", Spalten nach dem Katalog, „ohne Angabe“ zuletzt, „Zusammen“
    public void Kreuztabelle_mit_th_row() => Check("""
        showStats();
        xstate();
        eq([heads('pair'), caption('pair'), keysOf('pair')],
          [['Modell', 'low', 'medium', 'high', 'ohne Angabe', 'Zusammen'], 'Anteil am Verbrauch nach Modell und Effort', [OPUS, HAIKU]], 'Spalten aus dem Katalog, Zeilen wie „Modelle“');
        const rowHeads = trs('pair').map(r => r.children[0]);
        eq(rowHeads.map(h => [h.tagName, h.getAttribute('scope'), seen(h)]), [['TH', 'row', 'Opus 5.5'], ['TH', 'row', 'Haiku 5.5']], 'Zeilenköpfe th scope="row"');
        eq([row3('pair', OPUS, ['e:low', 'e:medium', 'e:high', 'e:', 'total']), row3('pair', HAIKU, ['e:low', 'e:medium', 'e:high', 'e:', 'total'])],
          [['–', '2,3' + N + '%', '79' + N + '%', '12' + N + '%', '93' + N + '%'], ['7,0' + N + '%', '–', '–', '–', '7,0' + N + '%']], 'Anteil am Verbrauch je Paar, leer „–“');
        const wrap = tbl('pair').parentNode;
        eq([cls(wrap, 'wb-stat__xwrap'), cls(tbl('pair'), 'wb-stattab--pair'), walk(sec('models'), n => n.tagName === 'H3').map(n => n.textContent)],
          [true, true, ['Modelle', 'Modell und Effort']], 'Karte mit waagrechtem Bildlauf, Unterteile h3');
        eq([heads('models'), row3('models', OPUS, ['name', 'share', 'answers', 'answerShare', 'input', 'cache'])],
          [['Modell', 'Anteil', 'Antworten', 'Anteil an den Antworten', 'Neue Eingabe', 'Cache schreiben', 'Cache lesen', 'Ausgabe', 'Aus dem Cache'],
            ['Opus 5.5', '93' + N + '%', '22', '92' + N + '%', '2' + N + 'M', '86' + N + '%']], 'Tabelle „Modelle“');
        onlyAllowed();
        """);

    // ---------- Bedienung ----------

    [Fact]   // 4.2, 9: der Name in „Projekte“ bzw. „Sitzungen“ wählt nur (kein central-front), der Bereich rollt an den Anfang, Fokus auf h1
    public void Drill_down_waehlt_nur_Fokus_auf_h1_kein_central_front() => Check("""
        showStats();
        xstate();
        xscroll.scrollTop = 480;
        const pick = btn('pick', { key: PK });
        pick.focus();
        pick.fire('click', { detail: 1 });
        eq([last('central-select'), count('central-front'), count('central-side-front'), document.activeElement === xtitle, xscroll.scrollTop, xchips(), rowEl(PK).getAttribute('aria-selected')],
          [{ type: 'central-select', scope: 'project', key: P }, 0, 0, true, 0, ['Alpha', P, 'Alle Tage'], 'true'], 'Projekt gewählt, Fokus auf „Statistik“');
        eq([xtitle.getAttribute('tabindex'), xtitle.getAttribute('aria-describedby'), xtitle.tagName], ['-1', 'central-stats-chips', 'H1'], 'h1 mit den Chips als Beschreibung');
        press(btn('pick', { key: 's:' + RUN }), 'Enter');
        eq([last('central-select'), count('central-front'), document.activeElement === xtitle, xchips(), paneX.hidden],
          [{ type: 'central-select', scope: 'session', key: RUN }, 0, true, ['Sitzung „Läuft in Alpha“', 'Alpha', 'Alle Tage'], false],
          'Eingabe auf einer laufenden Sitzung: wählt nur, kein Cockpit nach vorn');
        const sessions = sec('sessions');
        eq(sessions === null || sessions.hidden, true, 'Sitzung: kein Abschnitt „Sitzungen“');
        onlyAllowed();
        """);

    [Fact]   // Sprungleiste (toolbar, ein Tab-Halt), ← → Pos1 Ende bewegen den Fokus, Eingabe rollt mit scrollTop, Fokus auf h2
    public void Sprungleiste_Pfeile_Pos1_Ende_Eingabe_rollt_mit_scrollTop() => Check("""
        showStats();
        xstate();
        eq([xjump.hidden, xjump.getAttribute('role'), xjump.getAttribute('aria-label'), jumps().map(b => b.getAttribute('tabindex')), jumps().map(b => text(b, 'wb-icon'))],
          [false, 'toolbar', 'Abschnitte', ['0', '-1', '-1', '-1', '-1', '-1', '-1', '-1', '-1'],
            ['\uE9D2', STATS_SECTION_ICONS.hints, '\uE8B7', '\uE950', '\uE99A', '\uEA86', '\uE90F', '\uE968', '\uE8A5']], 'Leiste mit rollendem tabindex und Symbolen');
        jumps()[0].focus();
        press(jumps()[0], 'ArrowRight');
        eq([document.activeElement === jumps()[1], jumps().map(b => b.getAttribute('tabindex')).slice(0, 2)], [true, ['-1', '0']], '→');
        press(document.activeElement, 'End');
        eq(document.activeElement === jumpTo('files'), true, 'Ende');
        press(document.activeElement, 'Home');
        eq(document.activeElement === jumpTo('overview'), true, 'Pos1');
        press(document.activeElement, 'ArrowLeft');
        eq(document.activeElement === jumpTo('overview'), true, '← am Anfang bleibt');
        xscroll.rect = { left: 0, right: 1000, top: 100, bottom: 600, width: 1000, height: 500 };
        xscroll.clientHeight = 500;
        xscroll.scrollHeight = 3000;
        xscroll.scrollTop = 0;
        xjump.rect = { left: 0, right: 1000, top: 300, bottom: 340, width: 1000, height: 40 };
        hOf('agents').rect = { left: 24, right: 900, top: 1400, bottom: 1422, width: 876, height: 22 };
        hOf('files').rect = { left: 24, right: 900, top: 2900, bottom: 2922, width: 876, height: 22 };
        press(jumpTo('agents'), 'Enter');
        eq([xscroll.scrollTop, document.activeElement === hOf('agents'), hOf('agents').getAttribute('tabindex'), scrolled.length],
          [1400 - 100 - 40 - 12, true, '-1', 0], 'Eingabe: die Überschrift steht 12 px unter der Leiste, Fokus auf h2, nie scrollIntoView');
        jumpTo('files').fire('click', { detail: 1 });
        eq([xscroll.scrollTop, document.activeElement === hOf('files')], [2500, true], 'begrenzt auf scrollHeight − clientHeight');
        eq(statsJumpTop({ current: 0, viewTop: 100, headingTop: 160, navHeight: 40, max: 2500 }), 8, 'rein: Ziel = Abstand − Leiste − 12');
        eq(statsJumpTop({ current: 50, viewTop: 100, headingTop: 100, navHeight: 40, max: 2500 }), 0, 'nie unter 0');
        rowEl(PK).fire('click', { detail: 1 });
        eq([jumpLabels()[2], jumps().filter(b => b.getAttribute('tabindex') === '0').length], ['Sitzungen', 1], 'neuer Umfang: Einträge nach den Abschnitten, ein Tab-Halt');
        onlyAllowed();
        """);

    [Fact]   // 4.8: unter der Maus hält die Anordnung (Neues hinten, Entferntes weg); ein Wechsel von Umfang oder Zeitraum setzt sie sofort zurück
    public void Anordnung_haelt_unter_der_Maus_Umfang_setzt_zurueck() => Check("""
        showStats();
        xstate();
        eq(keysOf('tools'), ['Read', 'Bash', 'Grep'], 'nach ≈ Token');
        tbl('tools').fire('pointerenter');
        advance(1000);
        const tools = TOOLS().filter(r => r[3] !== 'Grep').map(r => (r[3] === 'Bash' ? t(0, D0, 'tool', 'Bash', 3, 9000) : r));
        xstate({ tools: [...tools, t(0, D0, 'tool', 'Edit', 1, 20000)] });
        eq([keysOf('tools'), cell('tools', 'Bash', 'est')], [['Read', 'Bash', 'Edit'], '≈9' + N + 'k'], 'unter der Maus: Folge bleibt, Neues hinten, Entferntes weg; Zahlen neu');
        byId('central-period').children.find(b => b.dataset.value === '30d').fire('click', { detail: 1 });
        eq(keysOf('tools'), ['Edit', 'Bash', 'Read'], 'Zeitraum: sofort neu geordnet');
        advance(1000);
        xstate({ tools: [...tools.map(r => (r[3] === 'Read' ? t(0, D0, 'tool', 'Read', 5, 90000) : r)), t(0, D0, 'tool', 'Edit', 1, 20000)] });
        eq(keysOf('tools'), ['Edit', 'Bash', 'Read'], 'wieder gehalten');
        rowEl(PK).fire('click', { detail: 1 });
        eq(keysOf('tools'), ['Read', 'Edit', 'Bash'], 'Umfang: sofort neu geordnet');
        advance(1000);
        xstate({ tools: [...tools, t(0, D0, 'tool', 'Edit', 1, 20000)] });
        eq(keysOf('tools'), ['Read', 'Edit', 'Bash'], 'gehalten');
        tbl('tools').fire('pointerleave');
        eq(keysOf('tools'), ['Edit', 'Bash', 'Read'], 'nach dem Verlassen: nach Verbrauch');
        onlyAllowed();
        """);

    [Fact]   // 4.14: Zeitraum ohne Antworten mit Textknopf „Zeitraum: Alle“ (role status) → central-prefs { period: 'all' }
    public void Zeitraum_ohne_Antworten_Knopf_Zeitraum_Alle() => Check("""
        showStats({ period: 'today' });
        xstate();
        rowEl(BK).fire('click', { detail: 1 });
        const button = walk(xempty, n => n.tagName === 'BUTTON')[0];
        eq([xempty.hidden, xempty.getAttribute('role'), text(xempty, 'wb-empty__title'), text(xempty, 'wb-empty__text'), button.textContent, xjump.hidden, shownSections()],
          [false, 'status', 'Keine Antworten in diesem Zeitraum', 'In der Auswahl hat Claude heute nicht geantwortet.', 'Zeitraum: Alle', true, ['hints']],
          'Zeitraum ohne Antworten: Satz und Textknopf, keine Sprungleiste, darunter nur „Hinweise“ (Statistik-Hinweise, G12/2)');
        button.focus();
        button.fire('click', { detail: 1 });
        eq([last('central-prefs'), xempty.hidden, keysOf('models'), document.activeElement === jumps()[0], byId('central-period').children.find(b => b.dataset.value === 'all').getAttribute('aria-checked')],
          [{ type: 'central-prefs', listMode: 'project', period: 'all', onlyActive: false }, true, [HAIKU], true, 'true'], '„Zeitraum: Alle“ wie die Kopfzeile; Fokus in die Sprungleiste');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([xempty.hidden, text(xempty, 'wb-empty__title'), xempty.getAttribute('role')], [false, 'Diese Sitzung ist noch nicht gezählt', null], 'Sitzung, die stats.db nicht kennt');
        onlyAllowed();
        """);

    // ---------- Weitere Zustände und Ruhe ----------

    [Fact]   // 4.2, 4.14: angehängtes Cockpit ohne Kennung: leerer Zustand über die ganze Breite (E71B), „Alle Projekte zeigen“
    public void angehaengt_Keine_Sitzungskennung() => Check("""
        open();
        config();
        state([row('pid:4711', { cwd: P, source: 'terminal', open: 'inTerminal', state: 'idle', attached: true, pid: 4711, title: 'Angehängt' }),
          row(RUN, { cwd: P, title: 'Läuft in Alpha' }), row(G(4), { cwd: B, title: 'In Beta' })], { folders: [folder(P), folder(B)] });
        tabX.fire('click', { detail: 1 });
        xstate();
        rowEl('s:pid:4711').fire('click', { detail: 1 });
        const button = walk(xempty, n => n.tagName === 'BUTTON')[0];
        eq([xempty.hidden, text(xempty, 'wb-icon'), text(xempty, 'wb-empty__title'), text(xempty, 'wb-empty__text'), button.textContent, cls(button, 'wb-linkbtn'), xjump.hidden,
            xsections.hidden, xchips()],
          [false, '\uE71B', 'Keine Sitzungskennung', 'Ein angehängtes Cockpit meldet keine Kennung – ihm lassen sich keine Antworten zuordnen.', 'Alle Projekte zeigen', true, true, true,
            ['Sitzung „Angehängt“', 'Alpha', 'Alle Tage']], 'angehängt');
        button.focus();
        button.fire('click', { detail: 1 });
        eq([last('central-select'), xempty.hidden, keysOf('projects'), document.activeElement === jumps()[0]], [{ type: 'central-select', scope: 'all' }, true, [PK, BK], true],
          '„Alle Projekte zeigen“');
        onlyAllowed();
        """);

    [Fact]   // minimiert zeichnet der Bereich nichts; wiederhergestellt gilt der neueste Stand
    public void minimiert_zeichnet_nicht() => Check("""
        showStats();
        xstate();
        eq(cell('tools', 'Read', 'calls'), '5', 'gezeichnet');
        document.visibilityState = 'hidden';
        document.fire('visibilitychange', {});
        const before = writes;
        advance(1000);
        xstate({ tools: TOOLS().map(r => (r[3] === 'Read' ? t(0, D0, 'tool', 'Read', 9, 4000) : r)) });
        advance(3000);
        xreading({ done: 1, total: 2, percent: 50, paused: true }, false);
        eq([cell('tools', 'Read', 'calls'), xread.hidden, writes - before], ['5', true, 0], 'minimiert: kein Schreibzugriff im DOM');
        document.visibilityState = 'visible';
        document.fire('visibilitychange', {});
        eq([cell('tools', 'Read', 'calls'), xread.hidden], ['9', false], 'wiederhergestellt: neuer Stand');
        tabS.fire('click', { detail: 1 });
        const hidden = writes;
        advance(1000);
        xstate({ tools: TOOLS() });
        advance(2000);
        eq(writes - hidden, 0, 'verborgener Bereich: neue Zahlen werden nicht gezeichnet');
        tabX.fire('click', { detail: 1 });
        eq(cell('tools', 'Read', 'calls'), '5', 'beim Zeigen der neueste Stand');
        onlyAllowed();
        """);

    [Fact]   // Regel des Bereichs: Texte aus Claudes Daten (Namen, Pfade, Titel, Kennungen) nur als Text – nie als Markup
    public void Texte_aus_Claudes_Daten_nur_textContent() => Check("""
        open();
        config();
        state([row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: '<u>Titel</u>' })], { folders: [folder(P)] });
        tabX.fire('click', { detail: 1 });
        const evil = '<img src=x onerror=alert(1)>';
        xstate({
          usage: [...USAGE(), u(0, D0, 'all', 'main', '<script>m()</script>', 1, { i: M1 }), u(0, D0, 'agent', '<u>agent</u>', OPUS, 1, { i: M1 })],
          tools: [t(0, D0, 'tool', evil, 1, 100), t(0, D0, 'skill', '<u>s</u>', 1, 100), t(0, D0, 'mcp', '<u>srv</u>/<img>', 1, 100), t(0, D0, 'file', '<script>x</script>\\y.md', 1, 100)],
        });
        rowEl(PK).fire('click', { detail: 1 });
        btn('mcp', { key: '<u>srv</u>' }).fire('click', { detail: 1 });
        const tags = walk(paneX, n => ['IMG', 'SCRIPT', 'U'].includes(n.tagName)).length;
        eq([tags, cell('tools', evil, 'name'), cell('models', '<script>m()</script>', 'name'), cell('sessions', 's:' + RUN, 'name').startsWith('<u>Titel</u>'),
            cell('agents', '<u>agent</u>', 'name'), cell('files', 'c:\\projekte\\alpha|<script>x</script>\\y.md', 'name'), cell('mcp', '<u>srv</u>/<img>', 'name')],
          [0, evil, '<script>m()</script>', true, '<u>agent</u>', 'y.md <script>x</script>', '<img>'], 'als Text, kein Element aus Claudes Daten');
        eq(xchips()[0], 'Alpha', 'Chips als Text');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([xchips()[0], walk(paneX, n => n.tagName === 'U').length], ['Sitzung „<u>Titel</u>“', 0], 'Titel der Sitzung im Chip als Text');
        onlyAllowed();
        """);
}
