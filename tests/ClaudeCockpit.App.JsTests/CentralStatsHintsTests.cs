// CentralStatsHintsTests.cs – Tests des Abschnitts „Hinweise“ im Bereich „Statistik“ der Zentrale im Schein-DOM
// Zweck: prüft das Zeichnen: Kopf mit Zahlen, Uhrzeit und „vorläufig“, Gruppen je Umfang, Zeilen mit Stufe, Satz, Ordner, Datum und „Gesehen“,
//        Einzelheiten (offen je Schlüssel, zu beim Verlassen des Bereichs), Kürzung mit „Alle ‹n› zeigen“ (höchstens 200 neue Zeilen auf
//        einmal, Warnungen nie gekürzt), „weitere Projekte“, „Gesehene Hinweise“, „Was geprüft wird“, alle Zustände aus Abschnitt 4 (Karten,
//        Leisten, Sperre, Höhe beim Wiedereintritt), gehaltene Folge unter der Maus, Zeichnen nur bei geändertem Gezeigten (gleiche Knoten),
//        Claudes Texte nur als Text; die Handlungen stehen in CentralStatsHintsTests.Actions.cs. Auf der Seite: Platz nach „Überblick“
//        in drei Umfängen und in der Sprungleiste, nicht bei einer Sitzung; leerer Zeitraum nur mit „Hinweise“; bei verstecktem Bereich und
//        minimiert nur merken. Uhr: Mittwoch, 21.10.2026, 12:10 Ortszeit (FakeDom, Europe/Berlin).
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsHintsTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static void Check(string body) =>
        JsModule.Load(Berlin, "central-stats-hints.js", "central-stats-hints-format.js", "icons.js").Check(AgentWindowDom.FakeDom + Data + Rig + body);

    private static void Page(string body) =>
        JsModule.Load(Berlin, "central-page.js", "central-detail.js", "bridge.js", "central-areas.js", "central-stats.js", "central-stats-format.js",
            "central-stats-view.js", "central-stats-hints-format.js").Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + CentralStatsTests.Rig
            + Data + PageRig + body);

    /// <summary>Nachricht central-stats-hints wie vom Host: elf Regeln, zwei Projekte, Meldungen und gesehene Einträge.</summary>
    private const string Data = """
        const CHECKED = Date.UTC(2026, 9, 21, 9, 40);            // 11:40 Ortszeit
        const HL = {
          H1: { lines: 200, chars: 25000 }, H2: { chars: 10000, preview: 2000 }, H3: { min: 40000, mid: 150000, max: 200000 },
          H4: { min: 40000, mid: 150000, max: 200000 }, H5: { tokens: 15000 }, H6: { percent: 1 }, H7: { lines: 200 }, H8: { lines: 500 },
          H9: { tokens: 25000, kb: 256 }, H10: { tokens: 25000, chars: 50000 }, H15: { tokens: 100000 },
        };
        const HS = { H1: 'state', H2: 'period', H3: 'period', H4: 'state', H5: 'state', H6: 'state', H7: 'state', H8: 'disk', H9: 'period', H10: 'period', H15: 'period' };
        const HV = { H1: 'warn', H2: 'warn', H3: 'warn', H4: 'warn', H5: 'warn' };
        const HRULES = Object.keys(HL).map(id => ({ id, level: HV[id] ?? 'info', scope: HS[id], source: 'https://code.claude.com/docs/en/memory',
          checkedOn: '2026-11-30', checkedVersion: '2.1.332', limits: HL[id] }));
        const it = o => ({ key: 'k', p: 0, rule: 'H7', level: 'info', subject: '', name: null, folder: null, at: '2026-10-20', days: null, n: null, m: null,
          g: null, unit: null, window: null, model: null, disk: false, names: [], more: 0, also: null, ...o });
        const se = o => ({ key: 'k', p: 0, dir: 'F--A', cwd: 'F:\\A', rule: 'H7', level: 'info', subject: 'F:\\A\\CLAUDE.md', name: null, at: '2026-10-12', gone: false, ...o });
        const hmsg = (f = {}) => ({ type: 'central-stats-hints', checkedAt: CHECKED, failed: false, list: 'ok', ack: 0, recentFrom: '2026-09-11', rules: HRULES,
          models: [{ name: 'Haiku 5.5', limit: 100000 }], projects: [{ dir: 'F--A', cwd: 'F:\\A' }, { dir: 'F--C', cwd: 'F:\\C' }],
          items: [], seen: [], firstPass: false, ...f });
        const G7 = it({ key: 'g7', p: -1, subject: 'C:\\U\\.claude\\CLAUDE.md', folder: 'C:\\U\\.claude', n: 231 });
        const A2 = it({ key: 'a2', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 0], ['2026-10-21', 64]], at: '2026-10-21' });
        const A7 = it({ key: 'a7', subject: 'F:\\A\\src\\Core\\CLAUDE.md', folder: 'src\\Core', n: 231, disk: true, at: '2026-10-19' });
        const A8 = it({ key: 'a8', rule: 'H8', subject: 'F:\\A\\.claude\\skills\\x\\SKILL.md', folder: '.claude\\skills\\x', name: 'x', n: 620 });
        const C6 = it({ key: 'c6', p: 1, rule: 'H6', n: 12, m: 41, names: ['alpha', 'beta'], more: 10 });
        const many = (n, f = {}, pre = 'm') => Array.from({ length: n }, (_, i) => it({ key: pre + i, subject: 'F:\\A\\' + pre + String(i).padStart(4, '0') + '\\CLAUDE.md', n: 300, ...f }));
        const has = (n, c) => typeof n.className === 'string' && n.className.split(' ').includes(c);
        // Sichtbarer Text (ohne Symbole, Unsichtbares, Platzhalter) und gehörter Text.
        const vis = n => (n.nodeType === 3 ? n.data : n.hidden || has(n, 'visually-hidden') || has(n, 'wb-icon') || has(n, 'wb-btn__sizer') ? '' : n.childNodes.map(vis).join(''));
        const aud = n => (n.nodeType === 3 ? n.data : n.hidden || n.getAttribute('aria-hidden') === 'true' ? '' : n.childNodes.map(aud).join(''));
        const rowsIn = ul => ul.children.filter(c => has(c, 'wb-stathint'));
        const keysIn = ul => rowsIn(ul).map(c => c.dataset.key);

        """;

    /// <summary>Der Abschnitt allein, im Dokument; Aufrufe nach außen in calls.</summary>
    private const string Rig = """
        const calls = [];
        const make = () => {
          const h = createStatsHints({ doc: document, win: { setTimeout: (f, ms) => setTimeout(f, ms), clearTimeout: id => clearTimeout(id) }, now: () => clock,
            send: (...a) => calls.push(['send', ...a]), copy: (...a) => calls.push(['copy', ...a]), openLink: (...a) => calls.push(['open', ...a]),
            onMore: (...a) => calls.push(['more', ...a]) });
          body.append(h.node);
          return h;
        };
        const PROJ = [{ key: 'p:f:\\a', cwd: 'F:\\A', name: 'Alpha' }, { key: 'p:f:\\c', cwd: 'F:\\C', name: 'Cobra' }];
        const ALL = { kind: 'all', folders: [], sessionIds: [] }, FOLDER = { kind: 'folder', folders: ['f:\\a'], sessionIds: [] };
        const SIDE = { kind: 'side', folders: ['f:\\a', 'f:\\c'], sessionIds: [] };
        const up = (h, f = {}) => h.update({ scope: ALL, period: 'all', projects: PROJ, active: true, firstPass: false, hovering: false, ...f });
        const shown = (m, f = {}) => { const h = make(); h.receive(hmsg(m)); up(h, f); return h; };
        const next = (h, m, f = {}) => { h.receive(hmsg(m)); up(h, f); };
        const btn = (h, act, f = {}) => walk(h.node, n => n.dataset.act === act && Object.entries(f).every(([k, v]) => n.dataset[k] === v))[0] ?? null;
        const row = (h, key) => walk(h.node, n => has(n, 'wb-stathint') && n.dataset.key === key)[0] ?? null;
        const lists = h => byClass(h.node, 'wb-stathints__list');
        const groupsOf = h => byClass(h.node, 'wb-stathints__group').map(g => [text(g, 'wb-stathints__gname'), vis(one(g, 'wb-stathints__gsum'))]);
        const sumOf = h => vis(one(h.node, 'wb-stathints__sum'));
        const checkedOf = h => text(h.node, 'wb-stathints__checked');
        const card = h => one(h.node, 'wb-stat__none') ?? null;
        const chipOf = h => { const c = one(h.node, 'wb-statarea__prov'); return c && !c.hidden ? c : null; };
        const toggle = (h, key) => btn(h, 'hint-open', { key }).fire('click', { detail: 1 });
        const click = (h, act, f) => btn(h, act, f).fire('click', { detail: 1 });
        const factsOf = h => byClass(h.node, 'wb-stathint__facts').map(dl => dl.children.map(c => vis(c)));
        const nbsp = s => s.replace(/(\d)_(?=\d{3})/g, '$1\u202F');

        """;

    /// <summary>Die Seite mit zwei Projekten (CentralStatsTests.Rig) und der Nachricht der Hinweise.</summary>
    private const string PageRig = """
        const PP = [{ dir: 'C--Projekte-Alpha', cwd: P }, { dir: 'D--Beta', cwd: B }];
        const xhints = (f = {}) => host('central-stats-hints', { ...hmsg({ projects: PP, ...f }) });
        const I1 = it({ key: 'i1', subject: P + '\\CLAUDE.md', n: 231 });
        const I2 = it({ key: 'i2', p: 1, subject: B + '\\CLAUDE.md', n: 260 });
        const IP = it({ key: 'ip', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', days: [['2026-10-12', 3]], at: '2026-10-12' });
        const IPB = { ...IP, key: 'ipb', p: 1 };
        const hrows = () => walk(xsections, n => has(n, 'wb-stathint') && n.dataset.key !== undefined).map(n => n.dataset.key);
        const hcard = () => (sec('hints') ? text(sec('hints'), 'wb-stat__none') : null);
        const pageSide = () => {
          state([
            row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha', frame: 'framed', column: 1 }),
            row(G(4), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4712, title: 'In Beta', frame: 'framed', column: 2 }),
          ], { folders: [folder(P), folder(B)], frame: { maxColumns: 2, columns: [RUN, G(4)] } });
          rowEl('side').fire('click', { detail: 1 });
        };

        """;

    // ---------- Kopf, Umfang, Zeilen ----------

    [Fact]   // Abschnitt mit Kennungen, h2 (tabindex, aria-describedby), Symbol „flag“, Zahlen, Uhrzeit, Untertitel, Ansage leer
    public void Geruest_Kopf_und_Ansage() => Check("""
        const h = shown({ items: [G7, A2, A7, A8, C6] }, { period: '30d' });
        const h2 = one(h.node, 'wb-stat__h');
        eq([h.node.tagName, h.node.id, h.node.className, h.node.getAttribute('aria-labelledby'), h.node.getAttribute('aria-busy')],
          ['SECTION', 'central-stats-sec-hints', 'wb-stat__sec wb-stathints', 'central-stats-h-hints', null], 'Abschnitt');
        eq([h2.tagName, h2.id, h2.getAttribute('tabindex'), h2.getAttribute('aria-describedby'), text(h2, 'wb-icon') === ICONS.flag, text(h2, 'wb-stat__htext'), aud(h2)],
          ['H2', 'central-stats-h-hints', '-1', 'central-stats-hints-checked', true, 'Hinweise', 'Hinweise, 1 Warnung, 4 Hinweise'], 'Überschrift');
        eq([sumOf(h), checkedOf(h), one(h.node, 'wb-stathints__checked').id], ['1 Warnung, 4 Hinweise', 'geprüft um 11:40 Uhr', 'central-stats-hints-checked'], 'Zahlen und Uhrzeit');
        eq(text(h.node, 'wb-stat__sub'), HINT_TEXTS.sub('30d'), 'Untertitel mit Zeitraum');
        eq(chipOf(h), null, 'ohne „vorläufig“');
        const live = walk(h.node, n => n.id === 'central-stats-hints-live')[0];
        eq([live.tagName, live.getAttribute('role'), live.className, live.textContent], ['SPAN', 'status', 'visually-hidden', ''], 'Ansage leer');
        const all = btn(h, 'hints-seen-all');
        eq([all.tagName, all.getAttribute('type'), all.hidden, all.textContent, all.getAttribute('title'), has(all, 'wb-btn')],
          ['BUTTON', 'button', false, 'Alle gezeigten als gesehen', HINT_TEXTS.tips.seenAll, true], '„Alle gezeigten als gesehen“ ab zwei Meldungen');
        next(h, { items: [A7] });
        eq([all.hidden, sumOf(h)], [true, '1 Hinweis'], 'eine Meldung: ohne „Alle …“');
        h.focusHead();
        eq(document.activeElement === h2, true, 'focusHead');
        next(h, { items: [A7], checkedAt: Date.UTC(2026, 9, 20, 21, 58) });
        eq(checkedOf(h), 'geprüft am 20.10. um 23:58 Uhr', 'früherer Tag');
        """);

    [Fact]   // „Alle Projekte“ – Gruppe „Alle Projekte“ oben, dann Projekte mit Warnung, Name mit Tooltip; Liste hängt an h3
    public void Umfang_Alle_Projekte_Gruppen() => Check("""
        const h = shown({ items: [C6, A7, G7, A2, A8] });
        eq(groupsOf(h), [['Alle Projekte', '1 Hinweis, aus Claudes Benutzerordner'], ['Alpha', '1 Warnung, 2 Hinweise'], ['Cobra', '1 Hinweis']], 'Gruppen');
        const heads = byClass(h.node, 'wb-stathints__group');
        eq(heads.map(g => [g.tagName, has(g, 'wb-stat__h3'), text(g, 'wb-icon')]), [['H3', true, ICONS.all], ['H3', true, ICONS.folder], ['H3', true, ICONS.folder]], 'h3 mit Symbol');
        eq(heads.map(g => one(g, 'wb-stathints__gname').getAttribute('title')), [null, 'F:\\A', 'F:\\C'], 'Tooltip: der Ordner');
        eq(lists(h).map(keysIn), [['g7'], ['a2', 'a8', 'a7'], ['c6']], 'Warnungen zuerst, dann neu zuerst');
        eq(lists(h).map((l, i) => [l.tagName, l.getAttribute('role'), l.getAttribute('aria-labelledby') === heads[i].id, heads[i].id !== '']),
          [['UL', 'list', true, true], ['UL', 'list', true, true], ['UL', 'list', true, true]], 'Listen mit Namen aus der Gruppe');
        eq(new Set(heads.map(g => g.id)).size, 3, 'eigene Kennungen');
        eq(btn(h, 'hints-all-projects'), null, 'keine Zeile „gelten für alle Projekte“');
        // Folge im Abschnitt: Kopf, Untertitel, Gruppen, Aufklapper, Ansage
        eq(h.node.children.map(n => n.tagName + '.' + n.className.split(' ').slice(-1)[0]),
          ['DIV.wb-stathints__head', 'P.wb-stat__sub', 'H3.wb-stathints__group', 'UL.wb-stathints__list', 'H3.wb-stathints__group', 'UL.wb-stathints__list', 'H3.wb-stathints__group',
            'UL.wb-stathints__list', 'DIV.wb-stathints__discs', 'SPAN.visually-hidden'], 'Folge');
        """);

    [Fact]   // Projekt – eine Liste ohne h3, „‹n› Hinweise gelten für alle Projekte.“; Nebeneinander – Gruppen ohne „Alle Projekte“, auch bei einem
    public void Umfang_Projekt_und_Nebeneinander() => Check("""
        const h = shown({ items: [C6, A7, G7, A2] }, { scope: FOLDER });
        eq([groupsOf(h), lists(h).map(keysIn), lists(h)[0].getAttribute('aria-labelledby')], [[], [['a2', 'a7']], 'central-stats-h-hints'], 'Projekt: eine Liste, Name aus dem h2');
        eq([vis(one(h.node, 'wb-stathints__else')), btn(h, 'hints-all-projects').tagName, has(btn(h, 'hints-all-projects'), 'wb-linkbtn')],
          ['1 Hinweis gilt für alle Projekte. Alle Projekte zeigen', 'BUTTON', true], 'Zeile mit Textknopf');
        eq(sumOf(h), '1 Warnung, 1 Hinweis', 'Zahlen nur des Projekts');
        up(h, { scope: SIDE });
        eq([groupsOf(h), lists(h).map(keysIn), one(h.node, 'wb-stathints__else') !== undefined], [[['Alpha', '1 Warnung, 1 Hinweis'], ['Cobra', '1 Hinweis']], [['a2', 'a7'], ['c6']], true], 'Nebeneinander');
        up(h, { scope: { ...SIDE, folders: ['f:\\c'] } });
        eq(groupsOf(h), [['Cobra', '1 Hinweis']], 'auch bei einem Projekt mit Gruppe');
        next(h, { items: [C6] }, { scope: SIDE });
        eq(one(h.node, 'wb-stathints__else'), undefined, 'ohne Meldung für alle Projekte keine Zeile');
        const w = writes;
        up(h, { scope: { kind: 'session', folders: [], sessionIds: ['x'] } });
        eq(writes - w, 0, 'Sitzung: nichts gezeichnet');
        """);

    [Fact]   // Zeile mit Symbol, Wort, Satz, Ordner, Zusatz, Datum und „Gesehen“; Name aus dem Inhalt; Titel und Namen der Knöpfe
    public void Zeile_einer_Meldung() => Check("""
        const h = shown({ items: [A2, A7, A8] }, { scope: FOLDER, period: '30d' });
        const warn = row(h, 'a2'), info = row(h, 'a7'), disk = row(h, 'a8');
        eq([warn.tagName, warn.children.map(n => n.tagName)], ['LI', ['BUTTON', 'BUTTON']], 'je Zeile zwei Bedienelemente');
        const tog = btn(h, 'hint-open', { key: 'a2' });
        eq([tog.getAttribute('type'), tog.getAttribute('aria-expanded'), tog.getAttribute('aria-controls'), tog.className], ['button', 'false', null, 'wb-stathint__tog'], 'Zeilenknopf zu');
        eq(aud(tog), nbsp('Warnung: Ausgabe des Hooks „start.ps1 (SessionStart)“ in 30 Tagen 64-mal gekürzt (Grenze 10_000 Zeichen), zuletzt 21.10.2026'), 'Name aus dem Inhalt');
        eq(byClass(tog, 'wb-icon').map(n => n.textContent), [ICONS.chevronRight, ICONS.warn], 'Pfeil und Stufe');
        eq([one(tog, 'wb-stathint__lvl').className, vis(one(tog, 'wb-stathint__lvl'))], ['wb-stathint__lvl wb-stathint__lvl--warn', 'Warnung'], 'Stufe Warnung');
        eq([one(tog, 'wb-stathint__where').hidden, one(tog, 'wb-stathint__note').hidden], [true, true], 'ohne Ordner und Zusatz keine Zeile');
        eq([one(info, 'wb-stathint__lvl').className, vis(one(info, 'wb-stathint__lvl')), byClass(info, 'wb-icon')[1].textContent === ICONS.info], ['wb-stathint__lvl wb-stathint__lvl--info', 'Hinweis', true], 'Stufe Hinweis');
        eq([vis(one(info, 'wb-stathint__text')), vis(one(info, 'wb-stathint__where')), one(info, 'wb-stathint__where').getAttribute('title'), vis(one(info, 'wb-stathint__note')), vis(one(info, 'wb-stathint__when'))],
          ['„CLAUDE.md“ hat 231 Zeilen (Empfehlung: unter 200)', 'src\\Core', 'F:\\A\\src\\Core\\CLAUDE.md', 'Seither geändert – auf der Platte mindestens 231 Zeilen', 'Sitzung vom 19.10.2026'], 'Ordner mit Tooltip, Zusatz, Datum');
        eq(aud(btn(h, 'hint-open', { key: 'a7' })), 'Hinweis: „CLAUDE.md“ hat 231 Zeilen (Empfehlung: unter 200), src\\Core, Seither geändert – auf der Platte mindestens 231 Zeilen, Sitzung vom 19.10.2026',
          'Name mit Ordner und Zusatz, Teile getrennt');
        eq(vis(one(disk, 'wb-stathint__when')), 'auf der Platte', 'H8');
        const act = k => btn(h, 'hint-seen', { key: k });
        eq([act('a2').textContent, act('a2').getAttribute('title'), act('a2').getAttribute('aria-label'), act('a2').getAttribute('aria-disabled'), has(act('a2'), 'wb-btn')],
          ['Gesehen', HINT_TEXTS.tips.seenWarn, 'Gesehen: Ausgabe des Hooks „start.ps1 (SessionStart)“ gekürzt', null, true], '„Gesehen“ an einer Warnung');
        eq(act('a7').getAttribute('title'), HINT_TEXTS.tips.seenInfo, '„Gesehen“ an einem Hinweis');
        eq(walk(h.node, n => n.tagName === 'A').length, 0, 'zu: keine Verweise');
        next(h, { items: [{ ...A7, at: null }] }, { scope: FOLDER });
        eq([one(row(h, 'a7'), 'wb-stathint__when').hidden, aud(btn(h, 'hint-open', { key: 'a7' })).endsWith('Zeilen')], [true, true], 'ohne Datum kein Trenner');
        """);

    // ---------- Einzelheiten ----------

    [Fact]
    public void Einzelheiten_aufgeklappt() => Check("""
        const A4 = it({ key: 'a4', rule: 'H4', level: 'warn', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: 'big', model: 'Opus 4.6', also: { rule: 'H7', n: 1432, disk: false } });
        const h = shown({ items: [A4, A7, C6, A2], seen: [se({ key: 'a4', rule: 'H4' })] });
        toggle(h, 'a4');
        const li = row(h, 'a4'), tog = btn(h, 'hint-open', { key: 'a4' });
        const panel = one(li, 'wb-stathint__open');
        eq([tog.getAttribute('aria-expanded'), tog.getAttribute('aria-controls') === panel.id, panel.id !== '', byClass(tog, 'wb-icon')[0].textContent === ICONS.chevronDown, li.children.map(n => n.tagName)],
          ['true', true, true, true, ['BUTTON', 'BUTTON', 'DIV']], 'offen: Pfeil, aria-controls, gleiche Karte');
        const f = hintFacts({ ...A4, count: null }, se({ key: 'a4', rule: 'H4' }), normalizeHints(hmsg()));
        eq(factsOf(h)[0], ['Datei', 'F:\\A\\CLAUDE.mdPfad kopieren', 'Dazu', f.also, 'Gesehen', 'Am 12.10.2026 als Hinweis gesehen; inzwischen ist daraus eine Warnung geworden.', 'Warum', f.why,
          'Was tun', f.todo, 'Quelle', 'code.claude.com/docs/en/memory'], 'Zeilen der dl');
        eq([one(li, 'wb-stathint__facts').tagName, one(li, 'wb-stathint__facts').children.map(n => n.tagName).join(' ').startsWith('DT DD DT DD'), text(li, 'wb-stathint__rule')],
          ['DL', true, 'Regel geprüft mit Claude Code 2.1.332 am 30.11.2026.'], 'dl und Fuß');
        eq([text(li, 'wb-stathint__path'), btn(h, 'hint-copy', { key: 'a4' }).tagName, text(btn(h, 'hint-copy'), 'wb-btn__label'), text(btn(h, 'hint-copy'), 'wb-icon') === ICONS.copy,
            one(btn(h, 'hint-copy'), 'wb-btn__swap') !== undefined, one(btn(h, 'hint-copy'), 'wb-btn__sizer').getAttribute('aria-hidden')],
          ['F:\\A\\CLAUDE.md', 'BUTTON', 'Pfad kopieren', true, true, 'true'], 'Pfad und „Pfad kopieren“ in fester Breite');
        const src = btn(h, 'hint-source');
        eq([src.tagName, src.getAttribute('role'), src.getAttribute('tabindex'), src.getAttribute('href'), src.getAttribute('title'), src.dataset.uri, text(src, 'wb-icon') === ICONS.external],
          ['A', 'link', '0', null, 'https://code.claude.com/docs/en/memory', 'https://code.claude.com/docs/en/memory', true], 'Quelle: Link ohne href');
        toggle(h, 'a4');
        eq([tog.getAttribute('aria-expanded'), tog.getAttribute('aria-controls'), one(li, 'wb-stathint__open'), byClass(tog, 'wb-icon')[0].textContent === ICONS.chevronRight], ['false', null, undefined, true], 'wieder zu');
        toggle(h, 'c6');
        eq(factsOf(h)[0].slice(0, 3), ['Skills', 'alpha, beta und 10 weitere', 'Warum'], 'H6: Namen, kein Gegenstand, kein „Pfad kopieren“');
        toggle(h, 'c6');
        toggle(h, 'a2');
        eq([factsOf(h)[0].slice(0, 2), btn(h, 'hint-copy'), one(h.node, 'wb-stathint__path')], [['Hook', 'start.ps1 (SessionStart)'], null, undefined], 'Hook ohne Pfad und „Pfad kopieren“');
        // Quelle ohne https: kein Link
        next(h, { items: [A2], rules: HRULES.map(r => ({ ...r, source: 'file:///c/x' })) });
        eq([btn(h, 'hint-source'), factsOf(h)[0].slice(-1)[0]], [null, 'file:///c/x'], 'ohne https nur Text');
        """);

    [Fact]   // offen bleibt je Schlüssel offen (gleicher Knoten), auch nach neuem Stand; beim Verlassen des Bereichs schließen sich offene Zeilen
    public void Offene_Zeile_bleibt_offen_und_schliesst_beim_Verlassen() => Check("""
        const h = shown({ items: [A2, A7, A8], seen: [se({ key: 's1' })] });
        const tog = btn(h, 'hint-open', { key: 'a7' });
        tog.fire('keydown', { key: 'Enter', repeat: false, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        tog.fire('keydown', { key: 'Enter', repeat: true, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        eq(tog.getAttribute('aria-expanded'), 'true', 'Eingabe öffnet, gehalten wirkt sie einmal');
        const li = row(h, 'a7'), dl = one(li, 'wb-stathint__facts'), why = dl.children.slice(-5)[0];
        next(h, { items: [it({ key: 'n1', subject: 'F:\\A\\neu\\CLAUDE.md', n: 250, at: '2026-10-21' }), A2, A7, A8], checkedAt: CHECKED + 60000, seen: [se({ key: 's1' })] });
        eq([row(h, 'a7') === li, one(row(h, 'a7'), 'wb-stathint__facts') === dl, dl.children.slice(-5)[0] === why, btn(h, 'hint-open', { key: 'a7' }) === tog, tog.getAttribute('aria-expanded')],
          [true, true, true, true, 'true'], 'gleiche Knoten, weiter offen');
        eq(keysIn(lists(h)[0]), ['a2', 'n1', 'a8', 'a7'], 'neu eingeordnet');
        next(h, { items: [A2, { ...A7, n: 240 }, A8], checkedAt: CHECKED + 120000, seen: [se({ key: 's1' })] });
        eq([row(h, 'a7') === li, vis(one(li, 'wb-stathint__text'))], [true, '„CLAUDE.md“ hat 240 Zeilen (Empfehlung: unter 200)'], 'geänderte Zahl im selben Knoten');
        // fällt die Zeile kurz weg (anderer Zeitraum, anderer Umfang), ist sie danach wieder offen
        up(h, { scope: { ...FOLDER, folders: ['f:\\c'] } });
        eq(row(h, 'a7'), null, 'anderes Projekt');
        up(h);
        eq(btn(h, 'hint-open', { key: 'a7' }).getAttribute('aria-expanded'), 'true', 'offen je Schlüssel');
        click(h, 'hints-seen-toggle');
        click(h, 'hints-rules-toggle');
        eq(byClass(h.node, 'wb-stathints__panel').length, 2, 'beide Aufklapper offen');
        h.leave();
        eq([byClass(h.node, 'wb-stathint__open').length, byClass(h.node, 'wb-stathints__panel').length, btn(h, 'hint-open', { key: 'a7' }).getAttribute('aria-expanded')], [0, 0, 'false'], 'verlassen: alles zu');
        up(h);
        next(h, { items: [A2, A7, A8] });
        eq([byClass(h.node, 'wb-stathint__open').length, btn(h, 'hint-open', { key: 'a7' }).getAttribute('aria-expanded')], [0, 'false'], 'beim Wiedereintritt zu');
        """);

    // ---------- Zeichnen nur bei Änderung ----------

    [Fact]   // Auftrag: dieselbe Nachricht schreibt nichts; „geprüft um“ allein tauscht nur seinen Text; Zeilen behalten ihre Knoten
    public void Neuzeichnen_nur_bei_Aenderung() => Check("""
        const items = [G7, A2, A7, A8, C6], seen = [se({ key: 's1' }), se({ key: 's2', rule: 'H6', subject: '' })];
        const h = shown({ items, seen });
        toggle(h, 'a7');
        click(h, 'hints-seen-toggle');
        click(h, 'hints-rules-toggle');
        const before = walk(h.node, () => true);
        let w = writes;
        next(h, { items, seen });
        eq(writes - w, 0, 'gleiche Nachricht: nichts geschrieben');
        const texts = () => walk(h.node, () => true).map(n => n.childNodes.filter(c => c.nodeType === 3).map(c => c.data).join('|'));
        const t0 = texts();
        next(h, { items, seen, checkedAt: CHECKED + 60000 });
        const t1 = texts();
        eq(t1.filter((t, i) => t !== t0[i]), ['geprüft um 11:41 Uhr'], 'nur der Text der Uhrzeit getauscht');
        const after = walk(h.node, () => true);
        eq([after.length, after.every((n, i) => n === before[i])], [before.length, true], 'alle Knoten dieselben');
        const m = moves, li = row(h, 'a8');
        next(h, { items: [G7, A2, A7, C6, A8, it({ key: 'n9', subject: 'F:\\A\\zz\\CLAUDE.md', n: 300, at: '2026-01-01' })], seen });
        eq([row(h, 'a8') === li, moves - m, keysIn(lists(h)[1])], [true, 0, ['a2', 'a8', 'a7', 'n9']], 'Neues kommt dazu, nichts wird verschoben');
        next(h, { items: [G7, A2, A8, C6], seen });
        eq([row(h, 'a7'), keysIn(lists(h)[1])], [null, ['a2', 'a8']], 'Weggefallenes ist weg');
        """);

    [Fact]   // Auftrag: receive merkt nur (auch viele Nachrichten); gezeichnet wird erst mit update, mit dem neuesten Stand
    public void Receive_merkt_nur() => Check("""
        const h = shown({ items: [A7] });
        const w = writes;
        h.receive(hmsg({ items: [A7, A8] }));
        h.receive(hmsg({ items: [A2] }));
        eq(writes - w, 0, 'receive zeichnet nicht');
        up(h);
        eq(lists(h).map(keysIn), [['a2']], 'der neueste Stand');
        const h2 = make();
        const w2 = writes;
        h2.receive(hmsg({ items: [A7] }));
        eq([writes - w2, h2.node.querySelector('.wb-stathint')], [0, null], 'auch vor dem ersten Zeigen');
        h2.receive(null);
        h2.receive('Müll');
        h2.receive({ type: 'central-stats' });
        up(h2);
        eq(lists(h2).map(keysIn), [['a7']], 'Fremdes ändert nichts');
        """);

    // ---------- Zustände ----------

    [Fact]   // wird geprüft, nicht in Live, nicht prüfbar – Karte statt Gruppen, Kopf ohne Zahlen; nur „wird geprüft“ ist aria-busy
    public void Zustand_wird_geprueft_wartet_nicht_pruefbar() => Check("""
        const h = make();
        up(h);
        eq([card(h).className, card(h).textContent, sumOf(h), checkedOf(h), h.node.getAttribute('aria-busy'), btn(h, 'hints-seen-all').hidden, lists(h).length, btn(h, 'hints-rules-toggle')],
          ['wb-stat__none wb-stathints__wait', HINT_TEXTS.cardChecking, '', 'wird geprüft …', 'true', true, 0, null], 'vor der ersten Nachricht (ohne Regeln kein „Was geprüft wird“)');
        next(h, { checkedAt: null, items: [A7], seen: [se({})] }, { firstPass: true });
        eq([card(h).textContent, checkedOf(h), lists(h).length, btn(h, 'hints-rules-toggle') !== null, btn(h, 'hints-seen-toggle'), chipOf(h)], [HINT_TEXTS.cardChecking, 'wird geprüft …', 0, true, null, null], 'wird geprüft');
        up(h, { active: false });
        eq([card(h).textContent, checkedOf(h), h.node.getAttribute('aria-busy')], [HINT_TEXTS.cardWaiting, '', null], 'nicht in Live');
        next(h, { checkedAt: null, failed: true });
        eq([card(h).textContent, checkedOf(h), h.node.getAttribute('aria-busy'), chipOf(h)], [HINT_TEXTS.cardFailed, '', null, null], 'nicht prüfbar');
        next(h, { items: [A7], failed: true });
        eq([card(h), checkedOf(h), lists(h).map(keysIn)], [null, 'geprüft um 11:40 Uhr', [['a7']]], 'gescheitert nach einer Gegenprobe: letzter Stand mit seiner Uhrzeit');
        up(h, { active: false });
        eq(lists(h).map(keysIn), [['a7']], 'inaktiv nach einer Gegenprobe: Meldungen bleiben stehen');
        """);

    [Fact]   // keine Meldung, erstes Zählen, gesehene treffen zu; „vorläufig“, wenn Nachricht oder Übersicht im ersten Durchgang ist
    public void Zustand_leer_und_vorlaeufig() => Check("""
        const h = shown({});
        eq([card(h).className, card(h).textContent, sumOf(h), one(h.node, 'wb-stathints__sum').hidden, btn(h, 'hints-rules-toggle') !== null, h.node.getAttribute('aria-busy')],
          ['wb-stat__none', 'Keine Hinweise zu den geprüften Punkten.', '', true, true, null], 'keine Meldung');
        next(h, { items: [A7], seen: [se({ key: 'a7' })] });
        eq(card(h).textContent, 'Keine weiteren Hinweise zu den geprüften Punkten. 1 gesehener Hinweis trifft derzeit zu.', 'gesehene treffen zu');
        next(h, { items: [A7, A8] }, { firstPass: true });
        const chip = chipOf(h);
        eq([chip.textContent, chip.getAttribute('title'), has(chip, 'wb-chip'), card(h), sumOf(h)], ['vorläufig', HINT_TEXTS.provisionalTitle, true, null, '2 Hinweise'], 'Übersicht zählt zum ersten Mal');
        const head = one(h.node, 'wb-stathints__head').children;
        eq(head.indexOf(chip) < head.indexOf(one(h.node, 'wb-stathints__checked')), true, 'vor der Uhrzeit');
        next(h, { items: [A7], firstPass: true });
        eq(chipOf(h) !== null, true, 'die Nachricht zählt zum ersten Mal');
        next(h, { items: [A7] });
        eq(chipOf(h), null, 'keine von beiden');
        next(h, {}, { firstPass: true });
        eq(card(h).textContent, 'Bisher keine Hinweise zu den geprüften Punkten; es wird noch gezählt.', 'erstes Zählen (Übersicht), keine Meldung');
        next(h, { seen: [se({ key: 's1' }), se({ key: 's2', gone: true })] }, { firstPass: true });
        click(h, 'hints-seen-toggle');
        eq([byClass(h.node, 'wb-stathint__state').map(n => vis(n.children[1])), byClass(h.node, 'wb-stattab__mark').length], [['wird geprüft …', 'wird geprüft …'], 0], 'W4: auch bei firstPass der Übersicht nichts „weg“');
        eq([byClass(h.node, 'wb-stathint__lvl--off').length, byClass(h.node, 'wb-stathint__state--off').length], [0, 0], 'bis zur Prüfung auch nicht grau');
        """);

    [Fact]   // drei Leisten unter dem Untertitel (role status, Symbol, Art); „neuere Fassung“ sperrt die vier Knöpfe, fokussierbar mit Grund
    public void Leisten_und_Sperre() => Check("""
        const items = [A7, A8], seen = [se({ key: 's1' }), se({ key: 's2', rule: 'H6', subject: '' })];
        const h = shown({ items, seen });
        click(h, 'hints-seen-toggle');
        const four = () => ['hint-seen', 'hint-restore', 'hints-seen-all', 'hints-restore-all'].map(a => btn(h, a));
        const bar = () => one(h.node, 'wb-stathints__notice') ?? null;
        eq([bar(), four().map(b => b.getAttribute('aria-disabled'))], [null, [null, null, null, null]], 'ohne Leiste, frei');
        next(h, { items, seen, list: 'newer' });
        eq([bar().className, bar().getAttribute('role'), text(bar(), 'wb-icon') === ICONS.lock, text(bar(), 'wb-statarea__notice-title'), text(bar(), 'wb-statarea__notice-text')],
          ['wb-statarea__notice wb-statarea__notice--info wb-stathints__notice', 'status', true, HINT_TEXTS.bars.newer.title, HINT_TEXTS.bars.newer.text], 'neuere Fassung');
        eq(h.node.children.indexOf(bar()), h.node.children.indexOf(one(h.node, 'wb-stat__sub')) + 1, 'unter dem Untertitel');
        eq(four().map(b => [b.getAttribute('aria-disabled'), b.getAttribute('title'), b.getAttribute('aria-description'), b.hasAttribute('disabled'), b.hidden]),
          [1, 2, 3, 4].map(() => ['true', HINT_TEXTS.tips.locked, HINT_TEXTS.tips.locked, false, false]), 'vier Knöpfe gesperrt, fokussierbar, mit Grund');
        const same = bar();
        next(h, { items, seen, list: 'newer', checkedAt: CHECKED + 60000 });
        eq(bar() === same, true, 'Leiste nicht neu gebaut (keine zweite Ansage)');
        next(h, { items, seen, list: 'unreadable' });
        eq([bar().className, text(bar(), 'wb-icon') === ICONS.warn, text(bar(), 'wb-statarea__notice-title'), text(bar(), 'wb-statarea__notice-text')],
          ['wb-statarea__notice wb-stathints__notice', true, HINT_TEXTS.bars.unreadable.title, HINT_TEXTS.bars.unreadable.text], 'unlesbar');
        eq([four().map(b => b.getAttribute('aria-disabled')), btn(h, 'hint-seen').getAttribute('title'), btn(h, 'hints-restore-all').getAttribute('title'), btn(h, 'hint-restore').getAttribute('title')],
          [[null, null, null, null], HINT_TEXTS.tips.seenInfo, HINT_TEXTS.tips.restoreAll, null], 'wieder frei mit ihren Tooltips');
        next(h, { items, seen, list: 'saveFailed' });
        eq([text(bar(), 'wb-statarea__notice-title'), byClass(h.node, 'wb-stathints__notice').length], [HINT_TEXTS.bars.saveFailed.title, 1], 'Speichern misslungen');
        next(h, { items, seen });
        eq(bar(), null, 'weg mit dem nächsten gelungenen Speichern');
        """);

    [Fact]   // beim Wiedereintritt gilt der alte Stand nicht mehr; die Karte „wird geprüft“ hält die letzte Höhe, bis der neue Stand da ist
    public void Hoehe_beim_Wiedereintritt() => Check("""
        const h = shown({ items: [A2, A7, A8] });
        h.node.offsetHeight = 412;
        toggle(h, 'a7');
        h.leave();
        const w = writes;
        h.receive(hmsg({ items: [A2] }));
        eq(writes - w, 0, 'verborgen nur gemerkt');
        up(h);
        eq([card(h).textContent, h.node.style.getPropertyValue('min-height'), has(h.node, 'wb-stathints--hold'), h.node.getAttribute('aria-busy'), lists(h).length],
          [HINT_TEXTS.cardChecking, '412px', true, 'true', 0], 'Wiedereintritt: Karte mit der letzten Höhe');
        h.receive(hmsg({ checkedAt: null })); up(h);
        eq(h.node.style.getPropertyValue('min-height'), '412px', 'auch nach der Antwort des Hosts');
        up(h, { active: false });
        eq([card(h).textContent, h.node.style.getPropertyValue('min-height')], [HINT_TEXTS.cardWaiting, '412px'], 'auch, solange die Zentrale nicht aktiv ist');
        next(h, { items: [A2], checkedAt: CHECKED + 60000 });
        eq([h.node.style.getPropertyValue('min-height'), h.node.className, lists(h).map(keysIn)], ['', 'wb-stat__sec wb-stathints', [['a2']]], 'neuer Stand: Höhe frei');
        const f = make();
        up(f);
        eq([f.node.style.getPropertyValue('min-height'), has(f.node, 'wb-stathints--hold')], ['', false], 'erster Eintritt: nur die Mindesthöhe der Karte');
        // ein Fehler von früher gilt nach dem Wiedereintritt nicht weiter
        next(h, { checkedAt: null, failed: true });
        h.leave();
        up(h);
        eq(card(h).textContent, HINT_TEXTS.cardChecking, 'Wiedereintritt nach „lassen sich gerade nicht prüfen“');
        """);

    // ---------- Folge unter der Maus ----------

    [Fact]   // Maus über dem Abschnitt hält die Anordnung (Neues hinten, Entferntes weg, nichts Sichtbares fällt der Kürzung zum Opfer); Umfang und Zeitraum ordnen sofort
    public void Maus_haelt_die_Folge() => Check("""
        const a = i => it({ key: 'x' + i, subject: 'F:\\A\\' + i + '\\CLAUDE.md', n: 300, at: '2026-10-1' + i });
        const h = shown({ items: [1, 2, 3, 4, 5].map(a) });
        const order = () => keysIn(lists(h)[0]);
        eq(order(), ['x5', 'x4', 'x3', 'x2', 'x1'], 'neu zuerst');
        up(h, { hovering: true });
        const neu = { ...A2, key: 'w' };
        next(h, { items: [...[1, 2, 4, 5].map(a), neu, a(6)] }, { hovering: true });
        eq(order(), ['x5', 'x4', 'x2', 'x1', 'w', 'x6'], 'gehalten: Entferntes weg, Neues hinten, auch die Warnung');
        up(h);
        eq(order(), ['w', 'x6', 'x5', 'x4', 'x2'], 'verlassen: Warnung zuerst, neu zuerst, wieder fünf');
        // die Gruppen halten ebenso
        const h2 = shown({ items: [C6] });
        next(h2, { items: [C6, A2] }, { hovering: true });
        eq(groupsOf(h2).map(g => g[0]), ['Cobra', 'Alpha'], 'Gruppen gehalten');
        up(h2);
        eq(groupsOf(h2).map(g => g[0]), ['Alpha', 'Cobra'], 'verlassen: mit Warnung zuerst');
        next(h2, { items: [{ ...A2, key: 'c2', p: 1 }, C6, A7] }, { hovering: true });
        eq(groupsOf(h2).map(g => g[0]), ['Alpha', 'Cobra'], 'gehalten, obwohl jetzt „Cobra“ die Warnung hat');
        up(h2, { hovering: true, period: '30d' });
        eq(groupsOf(h2).map(g => g[0]), ['Cobra', 'Alpha'], 'anderer Zeitraum ordnet sofort');
        up(h2, { hovering: true, scope: FOLDER });
        eq(lists(h2).map(keysIn), [['a7']], 'anderer Umfang');
        // gesehene Liste
        const s = k => se({ key: k, at: '2026-10-0' + k.slice(1) });
        const h3 = shown({ seen: ['s1', 's2'].map(s) });
        click(h3, 'hints-seen-toggle');
        const so = () => keysIn(lists(h3)[0]);
        eq(so(), ['s2', 's1'], 'gesehene: neu zuerst');
        next(h3, { seen: ['s1', 's2', 's3'].map(s) }, { hovering: true });
        eq(so(), ['s2', 's1', 's3'], 'gehalten');
        up(h3);
        eq(so(), ['s3', 's2', 's1'], 'verlassen');
        """);

    // ---------- Kürzung ----------

    [Fact]   // je Gruppe alle Warnungen, Hinweise bis fünf (Projekt zehn), „Alle ‹n› zeigen“, Schritte zu 200, „Weniger zeigen“; der Fokus bleibt
    public void Kuerzung_und_Alle_zeigen() => Check("""
        const h = shown({ items: [...many(7, { level: 'warn', rule: 'H4', g: 100, window: '200k' }, 'w'), ...many(3)] });
        const list = () => lists(h)[0];
        eq(rowsIn(list()).length, 7, 'sieben Warnungen: nie gekürzt, kein Hinweis dazu');
        const li = one(list(), 'wb-stathints__more');
        eq([li.tagName, list().children.indexOf(li), vis(li)], ['LI', 7, 'Alle 10 zeigen'], 'letzte Zeile der Karte');
        next(h, { items: many(6) });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more'))], [5, 'Alle 6 zeigen'], 'fünf Hinweise');
        next(h, { items: many(5) });
        eq([rowsIn(list()).length, one(list(), 'wb-stathints__more')], [5, undefined], 'genau fünf: kein Knopf');
        next(h, { items: many(11) }, { scope: FOLDER });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more'))], [10, 'Alle 11 zeigen'], 'Projekt: zehn');
        next(h, { items: many(450) });
        eq(vis(one(list(), 'wb-stathints__more')), 'Alle 450 zeigen', 'viele');
        const more = btn(h, 'hint-more'), less = btn(h, 'hint-less');
        more.focus();
        more.fire('click', { detail: 1 });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more')), document.activeElement === more], [200, '200 weitere zeigenWeniger zeigen', true], 'bis 200');
        more.fire('click', { detail: 1 });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more'))], [400, '50 weitere zeigenWeniger zeigen'], 'je 200 mehr');
        more.fire('click', { detail: 1 });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more')), more.hidden, document.activeElement === less], [450, 'Weniger zeigen', true, true], 'alle: Fokus auf den an seine Stelle getretenen Knopf');
        next(h, { items: many(450), checkedAt: CHECKED + 60000 });
        eq(rowsIn(list()).length, 450, 'bleibt beim neuen Stand');
        up(h, { hovering: true });
        less.fire('click', { detail: 1 });
        eq([rowsIn(list()).length, vis(one(list(), 'wb-stathints__more')), document.activeElement === more], [5, 'Alle 450 zeigen', true], '„Weniger zeigen“ auch unter der Maus');
        """);

    [Fact]   // höchstens 200 neue Zeilen auf einmal; der Rest folgt gleich danach (auch Warnungen, die nie gekürzt sind); verlassen bricht ab
    public void Hoechstens_200_neue_Zeilen_auf_einmal() => Check("""
        const items = many(450, { level: 'warn', rule: 'H4', g: 100, window: '200k' }, 'w');
        const h = shown({ items }, { scope: FOLDER });
        const n = () => rowsIn(lists(h)[0]).length;
        eq([n(), timers.size], [200, 1], 'zuerst 200');
        const step = () => { const [id, t] = [...timers][0]; timers.delete(id); t.fn(); };
        step();
        eq([n(), timers.size], [400, 1], 'dann 400');
        step();
        eq([n(), timers.size, keysIn(lists(h)[0])[0], keysIn(lists(h)[0])[449]], [450, 0, 'w0', 'w449'], 'alle, in ihrer Folge');
        const f = shown({ items }, { scope: FOLDER });
        eq(timers.size, 1, 'offen');
        f.leave();
        eq([timers.size, rowsIn(lists(f)[0]).length], [0, 200], 'verlassen: nichts mehr zu zeichnen');
        // Auch die gesehene Liste zählt mit: 150 Warnungen und 120 gesehene Einträge auf einmal.
        const g = shown({ items: items.slice(0, 150), seen: many(120, {}, 's').map(o => se({ key: o.key, subject: o.subject })) });
        click(g, 'hints-seen-toggle');
        click(g, 'hint-more', { list: '#seen' });
        eq(rowsIn(lists(g)[1]).length, 120, 'gesehene: alle 120 (unter 200 neue Zeilen)');
        up(g, { scope: { ...FOLDER, folders: ['f:\c'] } });
        up(g);
        eq([rowsIn(lists(g)[0]).length, rowsIn(lists(g)[1]).length, timers.size], [150, 50, 1], 'beide Listen zusammen: 200 neue Zeilen');
        step();
        eq([rowsIn(lists(g)[0]).length, rowsIn(lists(g)[1]).length], [150, 120], 'Länge bleibt gemerkt');
        """);

    [Fact]   // in „Alle Projekte“ nach zehn Gruppen ohne Warnung „‹k› weitere Projekte zeigen“ und zurück
    public void Weitere_Projekte_zeigen() => Check("""
        const projects = Array.from({ length: 13 }, (_, i) => ({ dir: 'F--P' + i, cwd: 'F:\\P' + String(i).padStart(2, '0') }));
        const items = projects.map((p, i) => it({ key: 'q' + i, p: i, subject: p.cwd + '\\CLAUDE.md', n: 300 }));
        const h = shown({ projects, items });
        eq([groupsOf(h).length, btn(h, 'hint-groups-more').textContent, btn(h, 'hint-groups-less').hidden], [10, '3 weitere Projekte zeigen', true], 'zehn Gruppen');
        const more = btn(h, 'hint-groups-more'), less = btn(h, 'hint-groups-less');
        more.focus();
        more.fire('click', { detail: 1 });
        eq([groupsOf(h).length, more.hidden, less.hidden, document.activeElement === less], [13, true, false, true], 'alle; Fokus auf „Weniger zeigen“');
        less.fire('click', { detail: 1 });
        eq([groupsOf(h).length, more.hidden, document.activeElement === more], [10, false, true], 'wieder zehn');
        next(h, { projects, items: items.slice(0, 10) });
        eq(btn(h, 'hint-groups-more'), null, 'genau zehn: kein Knopf');
        """);

    // ---------- Gesehene Hinweise, Was geprüft wird ----------

    // „gesehen am“ über format.js (Profil), nie aus dem ISO-Text geschnitten
    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string SeenRig = """
        const h = shown({ items: [], seen: [se({ key: 'a7', subject: 'F:\\A\\src\\Core\\CLAUDE.md' })] }, { period: '30d' });
        btn(h, 'hints-seen-toggle').fire('click', { detail: 1 });
        const st = one(row(h, 'a7'), 'wb-stathint__state');
        """;

    [Fact]
    public void Gesehen_am_folgt_dem_Profil()
    {
        Check(SeenRig + "eq(st.children[0].textContent, 'gesehen am 12.10.2026', 'de wie bisher');");
        JsModule.LoadWithQuery(EnUs, Berlin, "central-stats-hints.js", "central-stats-hints-format.js", "icons.js")
            .Check(AgentWindowDom.FakeDom + Data + Rig + SeenRig + "eq(st.children[0].textContent, 'seen on 10/12/2026', 'en-US');");
    }

    [Fact]   // Aufklapper mit Zahl (zu beim Eintritt, fehlt bei 0); Zeile mit Stufe, Kurzsatz, Projekt, Ordner, Datum, Zustand, Marke; „Alle wieder zeigen“
    public void Gesehene_Hinweise() => Check("""
        const seen = [
          se({ key: 'a7', subject: 'F:\\A\\src\\Core\\CLAUDE.md' }),
          se({ key: 'p1', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', at: '2026-10-13' }),
          se({ key: 'u1', p: -1, dir: '', cwd: null, subject: 'C:\\U\\.claude\\CLAUDE.md' }),
          se({ key: 'o1', p: -1, dir: 'F--Alt', cwd: 'F:\\Alt', subject: 'F:\\Alt\\CLAUDE.md', gone: true }),
        ];
        const h = shown({ items: [A7], seen }, { period: '30d' });
        const tog = btn(h, 'hints-seen-toggle');
        eq([has(tog, 'wb-disc'), tog.getAttribute('aria-expanded'), tog.getAttribute('aria-controls'), vis(tog), text(tog, 'wb-count'), btn(h, 'hints-restore-all').hidden, text(tog, 'wb-icon') === ICONS.chevronRight],
          [true, 'false', null, 'Gesehene Hinweise 4', '4', true, true], 'zu, mit Zahl');
        tog.fire('click', { detail: 1 });
        const panel = one(h.node, 'wb-stathints__panel');
        eq([tog.getAttribute('aria-expanded'), tog.getAttribute('aria-controls'), panel.id, text(tog, 'wb-icon') === ICONS.chevronDown], ['true', 'central-stats-hints-seen', 'central-stats-hints-seen', true], 'offen');
        const ul = lists(h).slice(-1)[0];
        eq([ul.getAttribute('role'), ul.getAttribute('aria-label'), keysIn(ul)], ['list', 'Gesehene Hinweise', ['u1', 'p1', 'a7', 'o1']], 'nach Projekt, neu zuerst, Verwaiste am Ende');
        const line = key => {
          const li = row(h, key);
          const st = one(li, 'wb-stathint__state');
          return [li.className, one(li, 'wb-stathint__lvl').className.split(' ')[1], vis(one(li, 'wb-stathint__lvl')), text(li, 'wb-stathint__text'), text(one(li, 'wb-stathint__proj'), 'wb-icon') === ICONS.all,
            vis(one(li, 'wb-stathint__proj')), st.children.map(n => n.textContent), st.children[1].getAttribute('title'), has(st, 'wb-stathint__state--off')];
        };
        eq(line('u1'), ['wb-stathint wb-stathint--seen', 'wb-stathint__lvl--off', 'Hinweis', '„CLAUDE.md“ über 200 Zeilen', true, 'Alle Projekte C:\\U\\.claude', ['gesehen am 12.10.2026', 'trifft derzeit nicht zu'], null, true], 'für alle Projekte');
        eq(line('p1'), ['wb-stathint wb-stathint--seen', 'wb-stathint__lvl--off', 'Warnung', 'Ausgabe des Hooks „start.ps1 (SessionStart)“ gekürzt', false, 'Alpha', ['gesehen am 13.10.2026', 'trifft derzeit nicht zu'],
          'in 30 Tagen nicht vorgekommen', true], 'Zeitraum-Regel mit Tooltip');
        eq(line('a7'), ['wb-stathint wb-stathint--seen', 'wb-stathint__lvl--info', 'Hinweis', '„CLAUDE.md“ über 200 Zeilen', false, 'Alpha src\\Core', ['gesehen am 12.10.2026', 'trifft derzeit zu'], null, false], 'trifft zu');
        eq([line('o1')[5], text(row(h, 'o1'), 'wb-stattab__mark'), byClass(h.node, 'wb-stattab__mark').length], ['Alt Projekt nicht mehr vorhanden', 'Projekt nicht mehr vorhanden', 1], 'Verwaister mit Marke, Datei direkt im Projekt ohne Ordner');
        eq([one(row(h, 'a7'), 'wb-stathint__path').getAttribute('title'), one(row(h, 'a7'), 'wb-stathint__proj').children[1].getAttribute('title')], ['F:\\A\\src\\Core\\CLAUDE.md', 'F:\\A'], 'Tooltips: ganzer Pfad, Ordner des Projekts');
        const act = btn(h, 'hint-restore', { key: 'a7' });
        eq([act.textContent, act.getAttribute('aria-label')], ['Wieder zeigen', 'Wieder zeigen: „CLAUDE.md“ über 200 Zeilen'], '„Wieder zeigen“');
        eq([btn(h, 'hints-restore-all').hidden, btn(h, 'hints-restore-all').textContent, btn(h, 'hints-restore-all').getAttribute('title')], [false, 'Alle wieder zeigen', HINT_TEXTS.tips.restoreAll], 'ab zwei, nur aufgeklappt');
        // jede Regel steht auch ohne ihre Zahlen in der Liste; den Ordner zeigen nur Dateien
        const ids = Object.keys(HL);
        next(h, { seen: ids.map((rule, i) => se({ key: 'r' + i, rule, subject: rule === 'H2' || rule === 'H10' ? 'x' : 'F:\\A\\d\\' + i + '.md' })) });
        click(h, 'hint-more', { list: '#seen' });
        eq(ids.map((rule, i) => text(row(h, 'r' + i), 'wb-stathint__text')), [
          '„MEMORY.md“ nur zum Teil geladen', 'Ausgabe des Hooks „x“ gekürzt', '„2.md“ nur mit dem Anfang geladen', '„3.md“ über Claude Codes Startgrenze',
          'Beschreibungen der Subagenten zusammen zu lang', 'Skills ohne Beschreibung in Claudes Verzeichnis', '„6.md“ über 200 Zeilen',
          '„SKILL.md“ über 500 Zeilen', 'Beim Lesen von „8.md“ die Grenze je Aufruf überschritten',
          'Ergebnis des MCP-Werkzeugs „x“ in eine Datei ausgelagert', 'Antworten über der Preisschwelle des Modells'], 'alle elf Regeln');
        click(h, 'hint-less', { list: '#seen' });
        next(h, { seen: [seen[0]] });
        eq([btn(h, 'hints-restore-all').hidden, text(tog, 'wb-count')], [true, '1'], 'ein Eintrag');
        next(h, {});
        eq([btn(h, 'hints-seen-toggle'), byClass(h.node, 'wb-stathints__panel').length], [null, 0], 'bei 0 fehlt sie');
        next(h, { seen: many(12, {}, 's').map(o => se({ key: o.key, subject: o.subject })) });
        eq([rowsIn(lists(h)[0]).length, vis(one(lists(h)[0], 'wb-stathints__more'))], [10, 'Alle 12 zeigen'], 'Kürzung 10');
        click(h, 'hint-more', { list: '#seen' });
        eq([rowsIn(lists(h)[0]).length, vis(one(lists(h)[0], 'wb-stathints__more'))], [12, 'Weniger zeigen'], 'alle');
        """);

    [Fact]   // „Was geprüft wird“ – echte Tabelle mit den Werten der Nachricht, Quelle, Fuß; zu beim Eintritt; gebaut nur offen
    public void Was_geprueft_wird() => Check("""
        const h = shown({ items: [A7] });
        const tog = btn(h, 'hints-rules-toggle');
        eq([has(tog, 'wb-disc'), vis(tog), tog.getAttribute('aria-expanded'), byClass(h.node, 'wb-stathints__rules').length], [true, 'Was geprüft wird', 'false', 0], 'zu');
        tog.fire('click', { detail: 1 });
        const table = one(h.node, 'wb-stathints__rules');
        eq([tog.getAttribute('aria-controls'), one(h.node, 'wb-stathints__panel').id, table.tagName, table.getAttribute('role'), table.children[0].tagName, has(table.children[0], 'visually-hidden'), table.children[0].textContent],
          ['central-stats-hints-rules', 'central-stats-hints-rules', 'TABLE', 'table', 'CAPTION', true, 'Was geprüft wird'], 'Tabelle mit unsichtbarer Überschrift');
        const ths = walk(table, n => n.tagName === 'TH');
        eq([ths.map(n => n.textContent), ths.every(n => n.getAttribute('scope') === 'col')], [['Stufe', 'Was', 'Grenze oder Empfehlung', 'Gilt für', 'Quelle'], true], 'Köpfe');
        const tb = walk(table, n => n.tagName === 'TBODY')[0];
        eq([tb.children.length, vis(tb.children[0]).startsWith('Warnung„MEMORY.md“ nur zum Teil geladen200 Zeilen oder 25 KBjüngste Sitzung'), walk(tb, n => n.dataset.act === 'hint-source').length], [11, true, 11], 'elf Regeln mit Quelle');
        eq(one(tb.children[0], 'wb-stathint__lvl').className, 'wb-stathint__lvl wb-stathint__lvl--warn', 'Stufe');
        eq(text(h.node, 'wb-stat__foot'), 'Regeln geprüft mit Claude Code 2.1.332 am 30.11.2026. ' + HINT_TEXTS.rulesFoot(null, null), 'Fuß');
        const same = table;
        next(h, { items: [A7], checkedAt: CHECKED + 60000 });
        eq(one(h.node, 'wb-stathints__rules') === same, true, 'nicht neu gebaut');
        next(h, { items: [A7], rules: HRULES.map(r => (r.id === 'H7' ? { ...r, limits: { lines: 300 } } : r)) });
        eq(vis(one(h.node, 'wb-stathints__rules')).includes('Empfehlung: unter 300 Zeilen'), true, 'geänderte Zahl der Nachricht');
        """);

    // ---------- Sicherheit, Wirkung ----------

    [Fact]   // Entwurf, Globale Vorgaben: Claudes Texte nur als Text (Pfad, Name, Hook mit HTML)
    public void Claudes_Texte_nur_als_Text() => Check("""
        const evil = '<img src=x onerror=alert(1)>';
        const h = shown({ projects: [{ dir: 'F--A', cwd: 'F:\\' + evil }], items: [
          it({ key: 'e1', subject: 'F:\\' + evil + '\\CLAUDE.md', folder: evil, n: 300 }),
          it({ key: 'e2', rule: 'H2', level: 'warn', subject: evil + '\u001F' + evil, days: [['2026-10-21', 2]] }),
          it({ key: 'e3', rule: 'H6', n: 1, m: 2, names: [evil] })],
          seen: [se({ key: 'e9', subject: 'F:\\' + evil + '\\x\\' + evil + '.md', cwd: 'F:\\' + evil })] });
        for (const k of ['e1', 'e2', 'e3']) toggle(h, k);
        click(h, 'hints-seen-toggle');
        const tags = new Set(walk(h.node, () => true).map(n => n.tagName));
        eq([tags.has('IMG'), [...tags].filter(t => !['DIV', 'H2', 'H3', 'SPAN', 'P', 'UL', 'LI', 'BUTTON', 'DL', 'DT', 'DD', 'A', 'B'].includes(t))], [false, []], 'nur feste Elemente');
        eq([text(row(h, 'e1'), 'wb-stathint__path'), vis(one(row(h, 'e1'), 'wb-stathint__where'))], ['F:\\' + evil + '\\CLAUDE.md', evil], 'der Pfad steht als Text');
        """);

    // ---------- Seite ----------

    [Fact]   // nach „Überblick“ in drei Umfängen und in der Sprungleiste (flag), nicht bei einer Sitzung; jeder Schlüssel hat Symbol, Wort und Abschnitt
    public void Seite_Platz_nach_Ueberblick_in_drei_Umfaengen() => Page("""
        showStats();
        xstate();
        xhints({ items: [I1, I2] });
        const scopes = [['all', ['overview', 'hints', 'projects', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']],
          [PK, ['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files']]];
        for (const [key, want] of scopes) {
          rowEl(key).fire('click', { detail: 1 });
          eq([shownSections(), jumps().map(b => b.dataset.sec)], [[...want, 'how'], want], key);
        }
        eq([jumpLabels()[1], text(jumps()[1], 'wb-icon') === STATS_SECTION_ICONS.hints, byClass(jumps()[1], 'wb-count').length], ['Hinweise', true, 0], 'Sprungleiste: „Hinweise“ ohne Zahl');
        jumpTo('hints').fire('click', { detail: 1 });
        eq(document.activeElement === hOf('hints'), true, 'Sprung auf „Hinweise“');
        eq(hrows(), ['i1'], 'Projekt: seine Meldungen');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([shownSections().includes('hints'), jumps().some(b => b.dataset.sec === 'hints')], [false, false], 'nicht bei einer Sitzung');
        pageSide();
        eq([shownSections().slice(0, 3), hrows()], [['overview', 'hints', 'sessions'], ['i1', 'i2']], 'Nebeneinander');
        for (const kind of ['all', 'folder', 'side', 'session']) {
          const v = statsView(normalizeStats(xmsg()), { kind, folders: ['c:\\projekte\\alpha'], sessionIds: [RUN] }, { period: 'all', now: clock });
          for (const k of v.sections) eq([typeof STATS_SECTION_ICONS[k] === 'string' && STATS_SECTION_ICONS[k] !== '', typeof STATS_TEXTS.sections[k] === 'string'], [true, true], kind + ': ' + k + ' hat Symbol und Wort');
          eq(v.sections.includes('hints'), kind !== 'session', kind);
        }
        rowEl('all').fire('click', { detail: 1 });
        eq(jumps().every(b => sec(b.dataset.sec) && !sec(b.dataset.sec).hidden && hOf(b.dataset.sec)), true, 'jeder Eintrag der Sprungleiste hat einen gezeigten Abschnitt mit Überschrift');
        onlyAllowed();
        """);

    [Fact]   // Zeitraum ohne Antworten – nur „Hinweise“ (Stand-Meldungen), ohne „So zählt …“, Sprungleiste verborgen; alle anderen leeren Zustände: nichts
    public void Seite_leerer_Zeitraum_zeigt_nur_Hinweise() => Page("""
        showStats({ period: 'today' });
        xstate();
        xhints({ items: [I1, I2, IPB] });
        eq(shownSections().slice(0, 2), ['overview', 'hints'], 'alle Projekte: mit Antworten heute');
        rowEl(BK).fire('click', { detail: 1 });
        eq([xempty.hidden, text(xempty, 'wb-empty__title'), xsections.hidden, shownSections(), xjump.hidden, hrows()],
          [false, 'Keine Antworten in diesem Zeitraum', false, ['hints'], true, ['i2']], 'leerer Zeitraum: nur „Hinweise“ mit dem Stand');
        eq(walk(xsections, n => n.tagName === 'TABLE' && n.dataset.list !== undefined).length, 0, 'keine Ranglisten');
        walk(xempty, n => n.tagName === 'BUTTON')[0].fire('click', { detail: 1 });
        eq([xempty.hidden, shownSections(), hrows()], [true, ['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files', 'how'], ['ipb', 'i2']], '„Zeitraum: Alle“: alles wieder da');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([text(xempty, 'wb-empty__title'), xsections.hidden, xjump.hidden], ['Diese Sitzung ist noch nicht gezählt', true, true], 'nicht gezählte Sitzung');
        rowEl('all').fire('click', { detail: 1 });
        advance(1000);
        xstate({ sessions: [], usage: [], context: [], tools: [], runs: [] });
        eq([xempty.hidden, xsections.hidden, xjump.hidden], [false, true, true], 'noch nichts gezählt');
        advance(1000);
        xstate({ sessions: SS.filter(s => s.cwd === B), usage: USAGE().filter(u => u[0] === 2).map(u => [0, ...u.slice(1)]), context: [], tools: [], runs: [] });
        rowEl(PK).fire('click', { detail: 1 });
        eq([xempty.hidden, xsections.hidden, xjump.hidden], [false, true, true], 'Projekt nicht gezählt');
        onlyAllowed();
        """);

    [Fact]   // eine Sitzung mit leerem Zeitraum zeigt nichts (sie hat den Abschnitt nicht)
    public void Seite_leerer_Zeitraum_einer_Sitzung_ohne_Hinweise() => Page("""
        showStats({ period: 'today' });
        xstate();
        xhints({ items: [I2] });
        rowEl('s:' + G(2)).fire('click', { detail: 1 });
        eq([text(xempty, 'wb-empty__title'), xsections.hidden], ['Keine Antworten in diesem Zeitraum', true], 'nichts unter dem leeren Zustand');
        onlyAllowed();
        """);

    [Fact]   // bei verstecktem Bereich und minimiert nur merken; beim Verlassen schließen offene Zeilen; Wiedereintritt: „wird geprüft“ mit der letzten Höhe
    public void Seite_versteckt_nur_merken_und_Wiedereintritt() => Page("""
        showStats();
        xstate();
        eq(hcard(), HINT_TEXTS.cardChecking, 'vor der ersten Nachricht');
        xhints({ items: [I1] });
        eq(hrows(), ['i1'], 'gezeichnet, sobald sie kommt');
        walk(xsections, n => n.dataset.act === 'hint-open')[0].fire('click', { detail: 1 });
        eq(byClass(xsections, 'wb-stathint__open').length, 1, 'offen');
        sec('hints').offsetHeight = 333;
        document.visibilityState = 'hidden';
        document.fire('visibilitychange');
        let w = writes;
        xhints({ items: [I1, I2] });
        eq(writes - w, 0, 'minimiert: nichts gezeichnet');
        document.visibilityState = 'visible';
        document.fire('visibilitychange');
        eq([hrows(), byClass(xsections, 'wb-stathint__open').length], [['i1', 'i2'], 1], 'wiederhergestellt: der neueste Stand, offene Zeile bleibt offen');
        tabS.fire('click', { detail: 1 });
        eq(byClass(xsections, 'wb-stathint__open').length, 0, 'verlassen: zu');
        w = writes;
        xhints({ items: [I2] });
        eq(writes - w, 0, 'versteckt: nur gemerkt');
        tabX.fire('click', { detail: 1 });
        eq([hcard(), sec('hints').style.getPropertyValue('min-height')], [HINT_TEXTS.cardChecking, '333px'], 'Wiedereintritt: Karte mit der letzten Höhe');
        xhints({ checkedAt: null });
        xhints({ items: [I2], checkedAt: CHECKED + 1000 });
        eq([hrows(), sec('hints').style.getPropertyValue('min-height')], [['i2'], ''], 'neuer Stand');
        onlyAllowed();
        """);

    [Fact]   // der Wiedereintritt gilt auch, wenn „Hinweise“ dabei nicht zu sehen ist (Umfang Sitzung) – was der Host danach schickt, zählt; was davor kam, nicht
    public void Seite_Wiedereintritt_im_Umfang_Sitzung() => Page("""
        showStats();
        xstate();
        xhints({ items: [I1] });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        tabS.fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        xhints({ checkedAt: null });
        xhints({ items: [I1, I2], checkedAt: CHECKED + 1000 });
        rowEl('all').fire('click', { detail: 1 });
        eq(hrows(), ['i1', 'i2'], 'nach dem Wiedereintritt geprüft: gezeigt');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        tabS.fire('click', { detail: 1 });
        xhints({ items: [I2], checkedAt: CHECKED + 2000 });
        tabX.fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        eq([hrows(), hcard()], [[], HINT_TEXTS.cardChecking], 'vor dem Wiedereintritt geprüft: wird neu geprüft');
        xhints({ items: [I2], checkedAt: CHECKED + 3000 });
        eq(hrows(), ['i2'], 'neuer Stand');
        onlyAllowed();
        """);

    [Fact]   // ein wartender Rest (über 200 neue Zeilen) zeichnet nicht weiter, solange der Abschnitt nicht zu sehen ist
    public void Seite_wartender_Rest_ruht_verborgen() => Page("""
        showStats();
        xstate();
        const rest = pre => many(450, { level: 'warn', rule: 'H4', g: 100, window: '200k' }, pre);
        xhints({ items: rest('w') });
        eq(hrows().length, 200, 'zuerst 200');
        document.visibilityState = 'hidden';
        document.fire('visibilitychange');
        advance(10);
        eq(hrows().length, 200, 'minimiert: nichts gezeichnet');
        document.visibilityState = 'visible';
        document.fire('visibilitychange');
        advance(10);
        eq(hrows().length, 450, 'wiederhergestellt: der Rest folgt');
        xhints({ items: rest('v') });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const w = writes;
        advance(10);
        eq(writes - w, 0, 'Umfang Sitzung: nichts gezeichnet');
        rowEl('all').fire('click', { detail: 1 });
        advance(10);
        eq(hrows().length, 450, 'wieder im Umfang Alle: der Rest folgt');
        onlyAllowed();
        """);

    [Fact]   // Auftrag: eine neue Nachricht baut nichts anderes um; Zeitraum, Zählstand („vorläufig“) und „nicht aktiv“ kommen an; Fokus bleibt
    public void Seite_Nachricht_ohne_Nebenwirkung() => Page("""
        showStats();
        xstate();
        xhints({ items: [I1, I2, IP] });
        const others = () => walk(xsections, n => !sec('hints').contains(n));
        const before = others();
        const focus = walk(xsections, n => n.dataset.act === 'hint-open')[1];
        focus.focus();
        let w = writes;
        xhints({ items: [I1, I2, IP] });
        eq(writes - w, 0, 'gleicher Stand: nichts geschrieben');
        xhints({ items: [I1, I2, IP], checkedAt: CHECKED + 60000 });
        eq([text(sec('hints'), 'wb-stathints__checked'), others().every((n, i) => n === before[i]), document.activeElement === focus], ['geprüft um 11:41 Uhr', true, true], 'nur die Uhrzeit');
        // rückt die Zeile mit dem Fokus an eine andere Stelle, bleibt er auf ihr (auch auf der Quelle)
        const second = walk(xsections, n => n.dataset.act === 'hint-open' && n.dataset.key === 'i2')[0];
        second.fire('click', { detail: 1 });
        const source = walk(xsections, n => n.dataset.act === 'hint-source')[0];
        for (const target of [second, source]) {
          target.focus();
          xhints({ items: [I1, I2, IPB] });
          eq([hrows(), document.activeElement === target], [['ipb', 'i2', 'i1'], true], 'Gruppe rückt nach vorn, der Fokus bleibt');
          xhints({ items: [I1, I2, IP] });
          eq([hrows(), document.activeElement === target], [['ip', 'i1', 'i2'], true], 'und zurück');
        }
        second.fire('click', { detail: 1 });
        byId('central-period').children.find(b => b.dataset.value === '7d').fire('click', { detail: 1 });
        eq([hrows(), subOf('hints')], [['i1', 'i2'], HINT_TEXTS.sub('7d')], 'Zeitraum: Vorkommen von vor neun Tagen fehlen');
        byId('central-period').children.find(b => b.dataset.value === 'all').fire('click', { detail: 1 });
        advance(1000);
        xreading({ done: 1, total: 4, percent: 10, paused: false }, true);
        eq(one(sec('hints'), 'wb-statarea__prov').hidden, false, 'erstes Zählen der Übersicht: „vorläufig“');
        advance(1000);
        xreading(null, false);
        eq(one(sec('hints'), 'wb-statarea__prov').hidden, true, 'fertig');
        xhints({ checkedAt: null });
        win.fire('blur');
        eq(hcard(), HINT_TEXTS.cardWaiting, 'nicht aktiv');
        win.fire('focus');
        eq(hcard(), HINT_TEXTS.cardChecking, 'wieder aktiv');
        onlyAllowed();
        """);

    [Fact]   // die Maus über dem Abschnitt hält die Folge; beim Verlassen gilt sie nach der Regel; verborgen kommt kein pointerleave
    public void Seite_Maus_ueber_dem_Abschnitt() => Page("""
        showStats();
        xstate();
        xhints({ items: [I2] });
        sec('hints').fire('pointerenter', { bubbles: false });
        xhints({ items: [I2, IP] });
        const names = () => byClass(sec('hints'), 'wb-stathints__gname').map(n => n.textContent);
        eq(names(), ['Beta', 'Alpha'], 'gehalten');
        sec('hints').fire('pointerleave', { bubbles: false });
        eq(names(), ['Alpha', 'Beta'], 'verlassen: mit Warnung zuerst');
        sec('hints').fire('pointerenter', { bubbles: false });
        tabS.fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        xhints({ items: [I2] });
        xhints({ items: [I2, IP] });
        eq(names(), ['Alpha', 'Beta'], 'Bereich verlassen: die Maus gilt nicht mehr als darüber');
        sec('hints').fire('pointerenter', { bubbles: false });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        xhints({ items: [I2] });
        xhints({ items: [I2, IP] });
        eq(names(), ['Alpha', 'Beta'], 'Abschnitt verborgen: ebenso');
        onlyAllowed();
        """);

    [Fact]   // Auftrag: ein Fehler beim Zeichnen der Hinweise hält den übrigen Bereich nicht auf (feste Zeile im Protokoll)
    public void Seite_Fehler_in_den_Hinweisen_haelt_den_Bereich_nicht_auf() => Page("""
        showStats();
        xstate();
        const create = document.createElement;
        document.createElement = tag => { if (tag === 'li') throw new TypeError('kaputt'); return create(tag); };
        xhints({ items: [I1] });
        advance(1000);
        xstate({ tools: [t(0, D0, 'tool', 'Neu', 1, 100)] });
        document.createElement = create;
        eq([keysOf('tools'), shownSections().slice(0, 3)], [['Neu'], ['overview', 'hints', 'projects']], 'die übrigen Abschnitte zeichnen weiter');
        eq(sent().filter(m => m.type === 'log').map(m => JSON.stringify(m)).some(x => x.includes('Hinweise nicht gezeichnet: TypeError')), true, 'feste Zeile im Protokoll');
        xhints({ items: [I1], checkedAt: CHECKED + 60000 });
        eq(hrows(), ['i1'], 'der nächste Stand zeichnet wieder');
        """);
}
