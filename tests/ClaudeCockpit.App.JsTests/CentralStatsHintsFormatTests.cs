// CentralStatsHintsFormatTests.cs – Tests der reinen Regeln und Texte der Hinweise in der Statistik
// Zweck: prüft ohne DOM, was die Seite aus der Nachricht central-stats-hints macht: Prüfen der Nachricht (wirft nie), Sätze, Kurzsätze und
//        Einzelheiten je Regel samt Einzahl/Mehrzahl und Fenstern, Umfang (alle, Projekt, Nebeneinander, Sitzung), Zeitraum mit null-Tagen,
//        Gruppenfolge und Kürzung, „gesehen“ (Aufstieg, offene Handlungen, Liste mit „trifft derzeit zu“, Waisen, erster Durchgang),
//        Zustände und Leisten, die Tabelle „Was geprüft wird“ mit Werten aus der Nachricht. „Jetzt“ ist Montag, 30.11.2026, 13:00 Ortszeit
//        (Europe/Berlin). Zahlen mit U+202F schreibt der Test mit „_“ (nb()).
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralStatsHintsFormatTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-stats-hints-format.js").Check(Rig + body);

    private const string Rig = """
        const NOW = Date.UTC(2026, 10, 30, 12, 0);               // Montag, 30.11.2026, 13:00 in Berlin
        const CHECKED = Date.UTC(2026, 10, 30, 20, 40);          // 21:40 Ortszeit
        const nb = s => s.replace(/(\d)_(?=\d{3})/g, '$1\u202F');
        const L = {
          H1: { lines: 200, chars: 25000 }, H2: { chars: 10000, preview: 2000 }, H3: { min: 40000, mid: 150000, max: 200000 },
          H4: { min: 40000, mid: 150000, max: 200000 }, H5: { tokens: 15000 }, H6: { percent: 1 }, H7: { lines: 200 }, H8: { lines: 500 },
          H9: { tokens: 25000, kb: 256 }, H10: { tokens: 25000, chars: 50000 }, H15: { tokens: 100000 },
        };
        const SC = { H1: 'state', H2: 'period', H3: 'period', H4: 'state', H5: 'state', H6: 'state', H7: 'state', H8: 'disk', H9: 'period', H10: 'period', H15: 'period' };
        const LV = { H1: 'warn', H2: 'warn', H3: 'warn', H4: 'warn', H5: 'warn' };
        const RULES = Object.keys(L).map(id => ({ id, level: LV[id] ?? 'info', scope: SC[id], source: 'https://code.claude.com/docs/en/memory',
          checkedOn: '2026-11-30', checkedVersion: '2.1.332', limits: L[id] }));
        const it = o => ({ key: 'k', p: 0, rule: 'H7', level: 'info', subject: '', name: null, folder: null, at: '2026-11-30', days: null, n: null, m: null,
          g: null, unit: null, window: null, model: null, disk: false, names: [], more: 0, also: null, ...o });
        const se = o => ({ key: 'k', p: 0, dir: 'F--A', cwd: 'F:\\A', rule: 'H7', level: 'info', subject: 'F:\\A\\CLAUDE.md', name: null, at: '2026-11-27', gone: false, ...o });
        const msg = (f = {}) => ({ type: 'central-stats-hints', checkedAt: CHECKED, failed: false, list: 'ok', ack: 0, recentFrom: '2026-10-22', rules: RULES,
          models: [{ name: 'Haiku 5.5', limit: 100000 }], projects: [{ dir: 'F--A', cwd: 'F:\\A' }, { dir: 'F--B', cwd: null }, { dir: 'F--C', cwd: 'F:\\C' }],
          items: [], seen: [], firstPass: false, ...f });
        const st = f => normalizeHints(msg(f));
        const ALL = { kind: 'all' }, FOLDER = { kind: 'folder', folders: ['f:\\a'] }, SIDE = { kind: 'side', folders: ['f:\\a', 'f:\\c'] };
        const view = (f, scope = ALL, ctx = {}) => hintsView(st(f), scope, { period: 'all', now: NOW, ...ctx });
        const keys = g => g.items.map(i => i.key);
        const A7 = it({ key: 'a1', rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 231, at: '2026-11-20' });
        const A4 = it({ key: 'a2', rule: 'H4', level: 'warn', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: 'big', model: 'Opus 4.6', disk: true,
          also: { rule: 'H7', n: 1432, disk: true } });
        const B6 = it({ key: 'b1', p: 1, rule: 'H6', n: 12, m: 41, names: ['a', 'b'], more: 10, at: '2026-11-29' });
        const G8 = it({ key: 'g1', p: -1, rule: 'H8', subject: 'C:\\U\\.claude\\skills\\x\\SKILL.md', name: 'x', n: 620 });
        """;

    [Fact]   // Sätze und Kurzsätze je Regel: wörtlich nach 5, Einzahl und Mehrzahl, ohne Zahl, alle Einheiten
    public void Saetze_und_Kurzsaetze_je_Regel()
    {
        Check("""
            const s = st();
            const day = (n, d = '2026-11-30') => [[null, 0], [d, n]];
            const sent = (o, period = '30d') => hintSentence(it(o), s, period);
            const shortOf = o => hintShort(it(o), s);
            // H1
            eq(sent({ rule: 'H1', n: 231, unit: 'lines' }), nb('„MEMORY.md“ mit 231 Zeilen nur zum Teil geladen (Grenze 200 Zeilen oder 25 KB)'), 'H1 Zeilen');
            eq(sent({ rule: 'H1', n: 1, unit: 'lines' }), nb('„MEMORY.md“ mit 1 Zeile nur zum Teil geladen (Grenze 200 Zeilen oder 25 KB)'), 'H1 Einzahl');
            eq(sent({ rule: 'H1', n: 26000, unit: 'chars' }), nb('„MEMORY.md“ mit 26_000 Zeichen nur zum Teil geladen (Grenze 200 Zeilen oder 25 KB)'), 'H1 Zeichen');
            eq(sent({ rule: 'H1' }), nb('„MEMORY.md“ nur zum Teil geladen (Grenze 200 Zeilen oder 25 KB)'), 'H1 ohne Zahl');
            eq(sent({ rule: 'H1', n: 5, unit: 'token' }), nb('„MEMORY.md“ nur zum Teil geladen (Grenze 200 Zeilen oder 25 KB)'), 'H1 fremde Einheit: Zahl entfällt');
            eq(shortOf({ rule: 'H1' }), '„MEMORY.md“ nur zum Teil geladen', 'H1 Kurzsatz');
            // H2 (Hook mit und ohne Ereignis im Namen)
            eq(sent({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: day(64) }), nb('Ausgabe des Hooks „start.ps1 (SessionStart)“ in 30 Tagen 64-mal gekürzt (Grenze 10_000 Zeichen)'), 'H2');
            eq(sent({ rule: 'H2', subject: 'SessionStart\u001FSessionStart:startup', days: day(1) }, 'today'), nb('Ausgabe des Hooks „SessionStart:startup“ heute einmal gekürzt (Grenze 10_000 Zeichen)'), 'H2 einmal');
            eq(shortOf({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1' }), 'Ausgabe des Hooks „start.ps1 (SessionStart)“ gekürzt', 'H2 Kurzsatz');
            // H3
            eq(sent({ rule: 'H3', subject: 'F:\\A\\docs\\X.md', days: day(7) }, '7d'), nb('„X.md“ in 7 Tagen 7-mal nur mit dem Anfang geladen (Grenze je nach Kontextfenster 40_000 bis 200_000 Zeichen)'), 'H3');
            eq(shortOf({ rule: 'H3', subject: 'F:\\A\\docs\\X.md' }), '„X.md“ nur mit dem Anfang geladen', 'H3 Kurzsatz');
            // H4 (Fenster)
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: 'big' }), nb('„CLAUDE.md“ hat 212_000 Zeichen, mehr als Claude Codes Grenze von 200_000 Zeichen'), 'H4 big');
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 45000, g: 40000, window: '200k' }), nb('„CLAUDE.md“ hat 45_000 Zeichen, mehr als Claude Codes Grenze von 40_000 Zeichen'), 'H4 200k');
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: 'unknown' }), nb('„CLAUDE.md“ hat 212_000 Zeichen, mehr als Claude Codes höchste dokumentierte Grenze von 200_000 Zeichen'), 'H4 unbekannt');
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, window: 'unknown' }), nb('„CLAUDE.md“ hat 212_000 Zeichen, mehr als Claude Codes höchste dokumentierte Grenze von 200_000 Zeichen'), 'H4 unbekannt ohne g: Grenze der Regel');
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, window: 'big' }), null, 'H4 ohne Grenze: kein Satz');
            eq(shortOf({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md' }), '„CLAUDE.md“ über Claude Codes Startgrenze', 'H4 Kurzsatz');
            // H5, H6
            eq(sent({ rule: 'H5', n: 16000, m: 12 }), nb('Namen und Beschreibungen von 12 Subagenten haben zusammen mindestens 16_000 Token, mehr als Claude Codes Grenze von 15_000'), 'H5');
            eq(sent({ rule: 'H5', n: 16000, m: 1 }).startsWith('Namen und Beschreibungen von 1 Subagent haben'), true, 'H5 Einzahl');
            eq(shortOf({ rule: 'H5' }), 'Beschreibungen der Subagenten zusammen zu lang', 'H5 Kurzsatz');
            eq(sent({ rule: 'H6', n: 12, m: 41 }), '12 von 41 Skills stehen ohne Beschreibung in Claudes Verzeichnis', 'H6');
            eq(sent({ rule: 'H6', n: 1, m: 41 }), '1 von 41 Skills steht ohne Beschreibung in Claudes Verzeichnis', 'H6 Einzahl');
            eq(shortOf({ rule: 'H6' }), 'Skills ohne Beschreibung in Claudes Verzeichnis', 'H6 Kurzsatz');
            // H7, H8
            eq(sent({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 231 }), '„CLAUDE.md“ hat 231 Zeilen (Empfehlung: unter 200)', 'H7');
            eq(shortOf({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md' }), '„CLAUDE.md“ über 200 Zeilen', 'H7 Kurzsatz');
            eq(sent({ rule: 'H8', name: 'x', n: 620 }), '„SKILL.md“ des Skills „x“ hat 620 Zeilen (Empfehlung: unter 500)', 'H8');
            eq(sent({ rule: 'H8', n: 620 }), '„SKILL.md“ hat 620 Zeilen (Empfehlung: unter 500)', 'H8 ohne Namen');
            eq(shortOf({ rule: 'H8', name: 'x' }), '„SKILL.md“ des Skills „x“ über 500 Zeilen', 'H8 Kurzsatz');
            // H9
            eq(sent({ rule: 'H9', subject: 'F:\\A\\big.log', days: day(3), n: 35464, g: 25000, unit: 'token' }), nb('Beim Lesen von „big.log“ in 30 Tagen 3-mal die Grenze je Aufruf überschritten (zuletzt 35_464 Token, Grenze 25_000)'), 'H9 Token');
            eq(sent({ rule: 'H9', subject: 'F:\\A\\big.log', days: day(2), n: 300, g: 256, unit: 'kb' }), 'Beim Lesen von „big.log“ in 30 Tagen 2-mal die Grenze je Aufruf überschritten (zuletzt 300 KB, Grenze 256 KB)', 'H9 KB');
            eq(sent({ rule: 'H9', subject: 'F:\\A\\big.log', days: day(1) }), 'Beim Lesen von „big.log“ in 30 Tagen einmal die Grenze je Aufruf überschritten', 'H9 ohne Zahl');
            eq(shortOf({ rule: 'H9', subject: 'F:\\A\\big.log' }), 'Beim Lesen von „big.log“ die Grenze je Aufruf überschritten', 'H9 Kurzsatz');
            // H10
            eq(sent({ rule: 'H10', subject: 'db/query', days: day(5) }), 'Ergebnis des MCP-Werkzeugs „query“ (Server „db“) in 30 Tagen 5-mal in eine Datei ausgelagert', 'H10');
            eq(shortOf({ rule: 'H10', subject: 'db/query' }), 'Ergebnis des MCP-Werkzeugs „query“ (Server „db“) in eine Datei ausgelagert', 'H10 Kurzsatz');
            // H15
            eq(sent({ rule: 'H15', name: 'Haiku 5.5', subject: 'claude-haiku-5-5', days: day(3) }), nb('3 Antworten mit Haiku 5.5 in 30 Tagen über 100_000 Token Prompt (dafür gilt ein höherer Preis)'), 'H15');
            eq(sent({ rule: 'H15', name: 'Haiku 5.5', subject: 'claude-haiku-5-5', days: day(1) }, 'all').startsWith('1 Antwort mit Haiku 5.5 insgesamt'), true, 'H15 Einzahl');
            eq(shortOf({ rule: 'H15', name: 'Haiku 5.5' }), nb('Antworten mit Haiku 5.5 über 100_000 Token Prompt'), 'H15 Kurzsatz');
            // die Zahl des Modells kommt aus der Nachricht
            const s2 = st({ models: [{ name: 'Haiku 5.5', limit: 150000 }] });
            eq(hintSentence(it({ rule: 'H15', name: 'Haiku 5.5', days: day(3) }), s2, '30d').includes(nb('über 150_000 Token')), true, 'H15 Modellgrenze aus models');
            // Grenzen kommen aus der Nachricht
            const s3 = st({ rules: RULES.map(r => (r.id === 'H7' ? { ...r, limits: { lines: 300 } } : r)) });
            eq(hintSentence(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 400 }), s3, 'all'), '„CLAUDE.md“ hat 400 Zeilen (Empfehlung: unter 300)', 'H7 Grenze 300');
            // unbekannte Regel, fehlende Zahl: nie raten
            eq(hintSentence(it({ rule: 'H99', n: 3 }), s, 'all'), null, 'unbekannte Regel');
            const s4 = st({ rules: RULES.map(r => (r.id === 'H7' ? { ...r, limits: {} } : r)) });
            eq(hintSentence(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 400 }), s4, 'all'), null, 'H7 ohne Grenze');
            eq(hintShort(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md' }), s4), null, 'H7 ohne Grenze: kein Kurzsatz');
            eq(hintSentence(null, s, 'all'), null, 'null');
            """);
    }

    [Fact]   // Einzelheiten (Aufgeklappt, 2): Gegenstand, Dazu, Gesehen, Warum, Was tun, Quelle, Regel geprüft mit …
    public void Einzelheiten_je_Regel()
    {
        Check("""
            const s = st();
            const f4 = hintFacts(A4, null, s);
            eq([f4.label, f4.value, f4.isPath], ['Datei', 'F:\\A\\CLAUDE.md', true], 'H4 Gegenstand');
            eq(f4.also, nb('„CLAUDE.md“ hat auf der Platte mindestens 1_432 Zeilen (Empfehlung: unter 200)'), 'Dazu (SH13)');
            eq(f4.note, nb('Seither geändert – auf der Platte mindestens 212_000 Zeichen'), 'Zusatz SH9');
            eq(f4.source, { text: 'code.claude.com/docs/en/memory', url: 'https://code.claude.com/docs/en/memory' }, 'Quelle');
            eq(f4.checked, 'Regel geprüft mit Claude Code 2.1.332 am 30.11.2026.', 'Regel geprüft');
            eq(f4.why.includes(nb('200_000 Zeichen gelten bei Opus 4.6 mit einem Kontextfenster von 1 Million Token.')), true, 'H4 Warum big');
            eq(f4.why.includes('(gelesen in Claude Code 2.1.332)'), true, 'H4 Warum: Version');
            eq(f4.todo, 'Mit /memory Kontext freimachen, Regeln mit „paths“ verwenden und kürzen, was nicht in jeder Sitzung gebraucht wird.', 'H4 Was tun');
            // Fenster
            const why = o => hintFacts({ ...A4, ...o }, null, s).why;
            eq(why({ window: '200k', g: 40000 }).includes(nb('40_000 Zeichen gelten bei einem Kontextfenster von 200_000 Token.')), true, '200k');
            eq(why({ window: '1m', g: 150000 }).includes(nb('150_000 Zeichen gelten bei einem Kontextfenster von 1 Million Token.')), true, '1m');
            eq(why({ window: 'unknown', g: 200000 }).includes('Modell oder Kontextfenster der Sitzung sind nicht sicher bekannt; darum gilt hier die höchste Grenze, die die Doku nennt.'), true, 'unknown');
            // Aufstieg (OW1)
            eq(hintFacts(A4, se({ level: 'info', at: '2026-11-12' }), s).seen, 'Am 12.11.2026 als Hinweis gesehen; inzwischen ist daraus eine Warnung geworden.', 'Aufstieg');
            eq(hintFacts(A4, null, s).seen, null, 'ohne Aufstieg');
            // Gegenstände
            eq(hintFacts(it({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 1]] }), null, s).label, 'Hook', 'Hook');
            eq(hintFacts(it({ rule: 'H10', subject: 'db/query', days: [[null, 1]] }), null, s).label, 'Werkzeug', 'Werkzeug');
            eq(hintFacts(it({ rule: 'H15', name: 'Haiku 5.5', days: [[null, 1]] }), null, s).label, 'Modell', 'Modell');
            eq(hintFacts(B6, null, s).label, null, 'H6 ohne Gegenstand');
            eq(hintFacts(B6, null, s).names, ['a', 'b'], 'H6 Namen');
            eq(hintFacts(B6, null, s).more, 10, 'H6 weitere');
            eq(hintFacts(it({ rule: 'H5', n: 16000 }), null, s).label, null, 'H5 ohne Gegenstand');
            // Warum je Regel mit Zahlen aus der Nachricht
            eq(hintFacts(it({ rule: 'H1' }), null, s).why, nb('Claude Code lädt beim Start die ersten 200 Zeilen oder 25 KB (25_000 Zeichen), je nachdem, was zuerst erreicht ist. Was darüber liegt, fällt beim nächsten Laden weg; Einträge am Ende fehlen Claude.'), 'H1 Warum');
            eq(hintFacts(it({ rule: 'H9', subject: 'F:\\A\\x', days: [[null, 1]] }), null, s).why.includes('lehnt ganze Dateien über 256 KB ab'), true, 'H9 Warum');
            eq(hintFacts(it({ rule: 'H6', n: 1, m: 2 }), null, s).why.includes(`füllen`), true, 'H6 Warum');
            const s5 = st({ rules: RULES.map(r => (r.id === 'H7' ? { ...r, limits: { lines: 250 }, checkedVersion: '2.2.0', checkedOn: '2026-12-02' } : r)) });
            const f7 = hintFacts(A7, null, s5);
            eq(f7.why.startsWith('Anthropic empfiehlt, jede CLAUDE.md unter 250 Zeilen'), true, 'geänderte Zahl, geänderter Text');
            eq(f7.checked, 'Regel geprüft mit Claude Code 2.2.0 am 02.12.2026.', 'geänderte Version');
            eq(hintFacts(it({ rule: 'H99' }), null, s), null, 'unbekannte Regel');
            """);
    }

    [Fact]   // normalizeHints wirft nie, verwirft Ungültiges, begrenzt die Listen
    public void Nachricht_pruefen()
    {
        Check("""
            for (const bad of [undefined, null, 5, 'x', [], {}, { items: 3, seen: 'x', rules: 4, projects: {} }]) {
              const n = normalizeHints(bad);
              eq([n.checkedAt, n.failed, n.list, n.ack, n.items.length, n.seen.length, n.rules.size, n.firstPass], [null, false, 'ok', 0, 0, 0, 0, false], 'leer ' + JSON.stringify(bad));
            }
            const n = st({ failed: true, ack: 7, list: 'newer', firstPass: true });
            eq([n.checkedAt, n.failed, n.list, n.ack, n.firstPass], [CHECKED, true, 'newer', 7, true], 'Felder');
            eq(st({ list: 'unbekannt' }).list, 'ok', 'unbekannter Zustand der Liste');
            eq(st({ checkedAt: -1 }).checkedAt, null, 'checkedAt ungültig');
            eq(st({ checkedAt: null }).checkedAt, null, 'checkedAt null');
            eq(n.rules.get('H7').limits, { lines: 200 }, 'Regel mit Zahlen');
            // Ungültiges und Doppeltes fällt weg
            const m = st({ items: [A7, A7, it({ key: '' }), it({ key: 'x', level: 'rot' }), it({ key: 'y', p: 'a' }), { nichts: 1 }, null, it({ key: 'z', unit: 'furlong', window: 'wide', n: -3 })] });
            eq(m.items.map(i => i.key), ['a1', 'z'], 'Meldungen');
            eq([m.items[1].unit, m.items[1].window, m.items[1].n], [null, null, null], 'unbekannte Einheit und Fenster, negative Zahl');
            eq(st({ items: [it({ key: 'd', days: [[null, 61], ['2026-11-30', 3], ['kaputt', 2], ['2026-11-29', -1], 'x'] })] }).items[0].days, [[null, 61], ['2026-11-30', 3]], 'Tage');
            eq(st({ items: [it({ key: 'k'.repeat(4097) })] }).items.length, 0, 'Schlüssel zu lang');
            eq(st({ items: Array.from({ length: 6000 }, (_, i) => it({ key: 'k' + i })) }).items.length, 5000, 'höchstens 5000 Meldungen');
            eq(st({ seen: Array.from({ length: 6000 }, (_, i) => se({ key: 'k' + i })) }).seen.length, 5000, 'höchstens 5000 gesehene');
            eq(st({ seen: [se({ key: 'a' }), se({ key: 'a' }), se({ key: 'b', level: 'x' })] }).seen.map(e => e.key), ['a'], 'gesehene');
            eq(st({ rules: [RULES[0], { ...RULES[0] }, { id: 'X', level: 'warn', scope: 'weird' }] }).rules.size, 1, 'Regeln');
            eq(st({ items: [it({ key: 'w', also: { rule: 'H7', n: 3, disk: true } }), it({ key: 'v', also: { rule: 'H7' } })] }).items.map(i => i.also), [{ rule: 'H7', n: 3, disk: true }, null], 'also');
            eq(st({ models: [{ name: 'A', limit: 5 }, { name: '', limit: 5 }, { name: 'B', limit: 0 }] }).models, [{ name: 'A', limit: 5 }], 'Modelle');
            """);
    }

    [Fact]   // Umfang: alle (mit „Alle Projekte“ oben), Projekt, Nebeneinander, Sitzung
    public void Umfang_und_Gruppen()
    {
        Check("""
            const items = [A7, A4, B6, G8];
            const projects = [{ key: 'p:f:\\a', cwd: 'F:\\A', name: 'Alpha' }];
            const v = view({ items }, ALL, { projects });
            eq(v.status, 'ok', 'Status');
            eq(v.groups.map(g => [g.key, g.name, g.all]), [['all', 'Alle Projekte', true], ['f:\\a', 'Alpha', false], ['dir:f--b', 'F--B', false]], 'Gruppen: alle zuerst, Warnung vor ohne');
            eq(keys(v.groups[1]), ['a2', 'a1'], 'Warnung vor Hinweis');
            eq([v.warnings, v.infos, v.summary], [1, 3, '1 Warnung, 3 Hinweise'], 'Zahlen');
            eq(v.groups[0].summary, '1 Hinweis, aus Claudes Benutzerordner', 'Gruppe „Alle Projekte“');
            eq(v.groups[1].folder, 'F:\\A', 'Ordner der Gruppe');
            eq(v.others, 0, 'kein „andere“ in alle');
            // Projekt: eine Gruppe, die anderen als Zeile mit Zahl
            const f = view({ items }, FOLDER, { projects });
            eq(f.groups.map(g => g.key), ['f:\\a'], 'Projekt');
            eq([f.warnings, f.infos, f.others], [1, 1, 1], 'Projekt: Zahlen und Zeile für alle Projekte');
            eq(HINT_TEXTS.others(1), '1 Hinweis gilt für alle Projekte.', 'Einzahl');
            eq(HINT_TEXTS.others(3), '3 Hinweise gelten für alle Projekte.', 'Mehrzahl');
            // Nebeneinander: nur die Auswahl, keine Gruppe „Alle Projekte“
            const items2 = [A7, it({ key: 'c1', p: 2, rule: 'H7', subject: 'F:\\C\\CLAUDE.md', n: 300 }), B6, G8];
            const s = view({ items: items2 }, SIDE, { projects });
            eq(s.groups.map(g => g.key), ['f:\\a', 'f:\\c'], 'Nebeneinander');
            eq([s.others, s.infos], [1, 2], 'Nebeneinander: Zahlen');
            // Sitzung: nichts
            const sess = view({ items }, { kind: 'session', sessionIds: ['x'] });
            eq([sess.visible, sess.groups.length, sess.warnings], [false, 0, 0], 'Sitzung');
            // zwei Projektordner mit demselben Ordner: eine Gruppe
            const twin = view({ projects: [{ dir: 'F--A', cwd: 'F:\\A' }, { dir: 'F--A2', cwd: 'f:/a/' }], items: [A7, it({ key: 'a3', p: 1, rule: 'H7', subject: 'F:\\A\\x\\CLAUDE.md', n: 250 })] });
            eq(twin.groups.length, 1, 'gleicher Ordner: eine Gruppe');
            eq(twin.groups[0].items.length, 2, 'beide Meldungen');
            // Meldung eines unbekannten Projekts oder unbekannter Regel fällt weg
            eq(view({ items: [it({ key: 'q', p: 9 }), it({ key: 'r', rule: 'H99' })] }).groups.length, 0, 'unbekannt');
            """);
    }

    [Fact]   // Zeitraum: nur Regeln mit scope period, Summe der Tage, null-Tage nur in „alle“, 0 → weg
    public void Zeitraum()
    {
        Check("""
            const H2 = it({ key: 'h2', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 61], ['2026-11-30', 3], ['2026-11-10', 2]] });
            const H2old = it({ key: 'h2o', rule: 'H2', level: 'warn', subject: 'Stop\u001Fx', days: [[null, 5]] });
            const H9n = it({ key: 'h9', rule: 'H9', subject: 'F:\\A\\x.log', days: [['2026-11-10', 1]] });
            const items = [H2, H2old, H9n, A7];
            const counts = period => { const v = view({ items }, ALL, { period }); return v.groups.flatMap(g => g.items).map(i => [i.key, i.count]); };
            eq(counts('today'), [['h2', 3], ['a1', null]], 'heute');
            eq(counts('7d'), [['h2', 3], ['a1', null]], '7 Tage');
            eq(counts('30d'), [['h2', 5], ['h9', 1], ['a1', null]], '30 Tage');
            eq(counts('all'), [['h2', 66], ['h2o', 5], ['h9', 1], ['a1', null]], 'alle');
            eq(view({ items }, ALL, { period: '30d' }).groups[0].items[0].sentence, nb('Ausgabe des Hooks „start.ps1 (SessionStart)“ in 30 Tagen 5-mal gekürzt (Grenze 10_000 Zeichen)'), 'Satz mit Summe');
            eq(view({ items: [A7] }, ALL, { period: 'today' }).groups[0].items.length, 1, 'Stand-Meldung folgt dem Zeitraum nicht');
            eq(HINT_TEXTS.sub('7d'), 'Wo Claude Code belegbar etwas gekürzt, weggelassen oder ausgelagert hat und wo eine Datei über einer Vorgabe von Anthropic liegt. Vorkommen zählen in 7 Tagen, Dateien nach ihrem jüngsten Stand.', 'Untertitel');
            // ohne Tage keine Meldung einer Zeitraum-Regel
            eq(view({ items: [it({ key: 'n', rule: 'H2', subject: 'a\u001Fb', days: null })] }).groups.length, 0, 'ohne Tage');
            // Datum der Zeile
            const g = view({ items: [H2, A7, G8] }, ALL, { period: 'all' });
            const when = key => g.groups.flatMap(x => x.items).find(i => i.key === key).when;
            eq([when('h2'), when('a1'), when('g1')], ['zuletzt 30.11.2026', 'Sitzung vom 20.11.2026', 'auf der Platte'], 'Datum');
            """);
    }

    [Fact]   // Reihenfolge und Kürzung (5 / 10, Warnungen nie), zehn Gruppen, geöffnete Zeilen
    public void Reihenfolge_und_Kuerzung()
    {
        Check("""
            const many = (n, extra = {}) => Array.from({ length: n }, (_, i) => it({ key: 'i' + i, rule: 'H7', subject: `F:\\A\\d${String(i).padStart(2, '0')}\\CLAUDE.md`, n: 300 + i,
              at: `2026-11-${String(10 + i).padStart(2, '0')}`, ...extra }));
            const v = view({ items: many(8) });
            const g = v.groups[0];
            eq([g.items.length, g.shown, g.more], [8, 5, 3], '8 Hinweise: 5 gezeigt');
            eq(keys(g).slice(0, 3), ['i7', 'i6', 'i5'], 'neu zuerst');
            eq(view({ items: many(8) }, FOLDER).groups[0].shown, 8, 'Projekt: 10 Zeilen');
            eq(view({ items: many(12) }, FOLDER).groups[0].more, 2, 'Projekt: Rest');
            // „Alle ‹n› zeigen“
            eq(view({ items: many(12) }, ALL, { shown: new Map([['f:\\a', 200]]) }).groups[0].more, 0, 'Alle zeigen');
            eq(HINT_TEXTS.buttons.showAll(12), 'Alle 12 zeigen', 'Knopf');
            // Warnungen nie gekürzt
            const w = [...many(7, { level: 'warn', rule: 'H4', g: 200000, window: 'unknown' }).map((x, i) => ({ ...x, key: 'w' + i })), ...many(2).map((x, i) => ({ ...x, key: 'n' + i }))];
            const vw = view({ items: w }).groups[0];
            eq([vw.warnings, vw.shown, vw.more], [7, 7, 2], 'sieben Warnungen bleiben');
            eq(vw.items.slice(0, 7).every(i => i.warn), true, 'Warnungen zuerst');
            // gleiches Datum: nach Gegenstand
            const same = view({ items: [A7, { ...A7, key: 'a0', subject: 'F:\\A\\a\\CLAUDE.md' }].map(x => ({ ...x, at: '2026-11-20' })) }).groups[0];
            eq(keys(same), ['a0', 'a1'], 'Gleichstand nach Gegenstand');
            // zehn Gruppen
            const projects = Array.from({ length: 12 }, (_, i) => ({ dir: 'P' + i, cwd: `F:\\P${String(i).padStart(2, '0')}` }));
            const items = projects.map((_, i) => it({ key: 'p' + i, p: i, rule: 'H7', subject: `F:\\P${String(i).padStart(2, '0')}\\CLAUDE.md`, n: 300 }));
            const ten = view({ projects, items });
            eq([ten.groups.length, ten.restGroups], [10, 2], 'zehn Gruppen');
            eq(HINT_TEXTS.buttons.moreProjects(2), '2 weitere Projekte zeigen', 'Knopf Projekte');
            eq(HINT_TEXTS.buttons.moreProjects(1), '1 weiteres Projekt zeigen', 'Knopf Einzahl');
            eq(view({ projects, items }, ALL, { allGroups: true }).restGroups, 0, 'alle zeigen');
            const withWarn = items.map((x, i) => (i === 11 ? { ...x, rule: 'H4', level: 'warn', g: 200000, window: 'unknown' } : x));
            const vww = view({ projects, items: withWarn });
            eq([vww.groups.length, vww.restGroups, vww.groups[0].name], [11, 1, 'P11'], 'Gruppe mit Warnung immer, zuerst');
            // aufgeklappt
            eq(view({ items: [A7] }, ALL, { open: new Set(['a1']) }).groups[0].items[0].open, true, 'offen');
            eq(view({ items: [A7] }).groups[0].items[0].open, false, 'zu');
            eq(view({ items: [A7, A4] }).groups[0].items[0].note, nb('Seither geändert – auf der Platte mindestens 212_000 Zeichen'), 'Zusatz in der Zeile');
            """);
    }

    [Fact]   // „gesehen“: ausgeblendet, Aufstieg, offene Handlungen mit ack
    public void Gesehen_und_offene_Handlungen()
    {
        Check("""
            const items = [A7, A4];
            const shownKeys = f => view(f).groups.flatMap(g => keys(g));
            eq(shownKeys({ items }), ['a2', 'a1'], 'ohne gesehen');
            eq(shownKeys({ items, seen: [se({ key: 'a1' })] }), ['a2'], 'Hinweis gesehen: weg');
            eq(shownKeys({ items, seen: [se({ key: 'a2', rule: 'H4', level: 'warn' })] }), ['a1'], 'Warnung gesehen: weg');
            // Aufstieg: gesehen als Hinweis, jetzt Warnung → erscheint einmal neu, nicht in der Liste
            const up = view({ items, seen: [se({ key: 'a2', rule: 'H4', level: 'info', at: '2026-11-12' })] });
            const row = up.groups[0].items[0];
            eq([row.key, row.warn, row.rose && row.rose.at], ['a2', true, '2026-11-12'], 'Aufstieg');
            eq(up.seen.length, 0, 'nach Aufstieg nicht in der Liste');
            // eine Warnung, die niedriger wiederkommt, bleibt ausgeblendet (Stufe nicht höher)
            eq(shownKeys({ items: [A7], seen: [se({ key: 'a1', level: 'warn' })] }), [], 'gesehene Stufe höher');
            // offene Handlungen blenden sofort aus und fallen mit ack
            const seenAct = n => [{ n, action: 'seen', items: [{ key: 'a1', level: 'info' }] }];
            eq(view({ items, ack: 5 }, ALL, { pending: seenAct(6) }).groups[0].items.map(i => i.key), ['a2'], 'pending blendet aus');
            eq(view({ items, ack: 6 }, ALL, { pending: seenAct(6) }).groups[0].items.map(i => i.key), ['a2', 'a1'], 'ack ≥ n: der Host gilt');
            eq(view({ items, ack: 5 }, ALL, { pending: seenAct(6) }).seen.map(e => [e.key, e.applies, e.level]), [['a1', true, 'info']], 'pending: in der Liste');
            // offenes „Wieder zeigen“
            const restore = [{ n: 9, action: 'restore', items: [{ key: 'a1', level: 'info' }] }];
            const f = { items, seen: [se({ key: 'a1' })], ack: 8 };
            eq(view(f, ALL, { pending: restore }).groups[0].items.map(i => i.key), ['a2', 'a1'], 'pending: wieder zeigen');
            eq(view(f, ALL, { pending: restore }).seen.length, 0, 'pending: weg aus der Liste');
            eq(view({ ...f, ack: 9 }, ALL, { pending: restore }).groups[0].items.map(i => i.key), ['a2'], 'bestätigt: Host gilt');
            // Reihenfolge der Handlungen nach n
            const both = [{ n: 11, action: 'restore', items: [{ key: 'a1', level: 'info' }] }, { n: 10, action: 'seen', items: [{ key: 'a1', level: 'info' }] }];
            eq(view({ items, ack: 0 }, ALL, { pending: both }).groups[0].items.map(i => i.key), ['a2', 'a1'], 'erst gesehen, dann wieder zeigen');
            eq(view({ items, ack: 0 }, ALL, { pending: [null, { n: 'x' }, { n: 1, action: 'x' }, { n: 1, action: 'seen', items: [null, { key: 'zz', level: 'info' }] }] }).groups[0].items.length, 2, 'Müll in pending');
            // eine gesehene Meldung, die verschwindet und wiederkommt, bleibt ausgeblendet
            eq(shownKeys({ items: [], seen: [se({ key: 'a1' })] }), [], 'verschwunden');
            eq(shownKeys({ items: [A7], seen: [se({ key: 'a1' })] }), [], 'wiedergekommen');
            """);
    }

    [Fact]   // Liste „Gesehene Hinweise“: trifft derzeit zu / nicht zu / wird geprüft, Waisen am Ende, Umfang, erster Durchgang
    public void Gesehene_Liste()
    {
        Check("""
            const items = [A7, it({ key: 'h2', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', days: [['2026-11-10', 2]] })];
            const seen = [
              se({ key: 'a1', at: '2026-11-27' }),
              se({ key: 'x1', rule: 'H7', subject: 'F:\\A\\weg\\CLAUDE.md', at: '2026-11-25' }),
              se({ key: 'h2', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', at: '2026-11-24' }),
              se({ key: 'g0', p: -1, dir: '', cwd: null, rule: 'H8', subject: 'z', name: 'z', at: '2026-10-31' }),
              se({ key: 'gone', p: -1, dir: 'F--Weg', cwd: 'F:\\Weg', rule: 'H9', subject: 'F:\\Weg\\y.md', at: '2026-11-01', gone: true }),
              se({ key: 'unbekannt', rule: 'H99' }),
            ];
            const v = view({ items, seen }, ALL, { period: '7d' });
            eq(v.seen.map(e => e.key), ['g0', 'a1', 'x1', 'h2', 'gone'], 'Folge: Alle Projekte, Projekt, neu zuerst, Waisen am Ende');
            const by = k => v.seen.find(e => e.key === k);
            eq([by('a1').applies, by('x1').applies, by('h2').applies, by('gone').applies], [true, false, false, false], 'trifft derzeit zu / nicht zu');
            eq([by('gone').gone, by('a1').gone], [true, false], 'Projekt nicht mehr vorhanden');
            eq(by('h2').appliesNote, 'in 7 Tagen nicht vorgekommen', 'Zeitraum-Regel: Tooltip');
            eq(by('x1').appliesNote, null, 'Stand-Regel: kein Tooltip');
            eq(by('a1').short, '„CLAUDE.md“ über 200 Zeilen', 'Kurzsatz');
            eq(by('g0').project, { key: 'all', name: 'Alle Projekte', folder: null, all: true }, 'Projekt „Alle Projekte“');
            eq(by('a1').project.name, 'A', 'Name des Projekts aus dem Ordner');
            eq(by('a1').at, '2026-11-27', 'gesehen am');
            // erster Durchgang: nichts als „nicht mehr vorhanden“ oder „trifft derzeit nicht zu“ zeigen (W4)
            const fp = view({ items, seen, firstPass: true }, ALL, { period: '7d' });
            const fby = k => fp.seen.find(e => e.key === k);
            eq([fby('a1').applies, fby('x1').applies, fby('h2').applies, fby('gone').applies, fby('gone').gone], [true, null, null, null, false], 'firstPass: wird geprüft');
            eq(fp.seen.map(e => e.key), ['g0', 'a1', 'x1', 'h2', 'gone'], 'firstPass: Folge bleibt');
            // Umfang
            eq(view({ items, seen }, FOLDER).seen.map(e => e.key), ['a1', 'x1', 'h2'], 'Projekt: nur seine Einträge');
            eq(view({ items, seen }, FOLDER).seen.every(e => !e.project.all), true, 'Projekt ohne Alle-Projekte-Einträge');
            // Kürzung 10
            const lots = Array.from({ length: 13 }, (_, i) => se({ key: 's' + i, subject: `F:\\A\\${i}\\CLAUDE.md`, at: `2026-10-${String(10 + i)}` }));
            const vl = view({ seen: lots });
            eq([vl.seen.length, vl.seenShown, vl.seenMore], [13, 10, 3], 'Kürzung 10');
            eq(view({ seen: lots }, ALL, { seenShown: 200 }).seenMore, 0, 'alle zeigen');
            // Einträge eines unbekannten Projekts tragen dir und cwd des Eintrags
            const un = view({ seen: [se({ key: 'u', p: -1, dir: 'F--Neu', cwd: 'F:\\Neu' })] }).seen[0];
            eq([un.project.name, un.project.key, un.gone], ['Neu', 'f:\\neu', false], 'unbekanntes Projekt');
            """);
    }

    [Fact]   // Zustände: wird geprüft, wartet auf Live, nicht prüfbar, vorläufig, leer, Leisten
    public void Zustaende()
    {
        Check("""
            const v = (f, ctx) => view({ items: [A7], ...f }, ALL, ctx);
            const c = v({ checkedAt: null });
            eq([c.status, c.empty.text, c.summary, c.groups.length, c.checked], ['checking', 'Die Hinweise werden geprüft …', 'wird geprüft …', 0, null], 'wird geprüft');
            eq(v({ checkedAt: null }, { active: false }).empty.text, 'Die Hinweise werden geprüft, sobald die Zentrale aktiv ist.', 'nicht in Live');
            eq(v({ checkedAt: null }, { active: false }).status, 'waiting', 'waiting');
            const f = v({ checkedAt: null, failed: true });
            eq([f.status, f.empty.text], ['failed', 'Die Hinweise lassen sich gerade nicht prüfen.'], 'nicht prüfbar');
            // nach der Prüfung bleibt der Stand, auch bei failed
            const ok = v({ failed: true });
            eq([ok.status, ok.groups.length, ok.checked], ['ok', 1, 'geprüft um 21:40 Uhr'], 'letzter Stand bleibt');
            eq(view({ checkedAt: CHECKED - 24 * 3600 * 1000 * 1 }, ALL, { now: NOW }).checked, 'geprüft am 29.11. um 21:40 Uhr', 'früherer Tag');
            // inaktiv, aber geprüft: Meldungen bleiben
            eq(v({}, { active: false }).status, 'ok', 'inaktiv nach Prüfung');
            // vorläufig
            eq([v({ firstPass: true }).provisional, v({}).provisional, c.provisional], [true, false, false], 'vorläufig');
            // leer
            eq(view({}).empty.text, 'Keine Hinweise zu den geprüften Punkten.', 'leer');
            eq(view({ firstPass: true }).empty.text, 'Bisher keine Hinweise zu den geprüften Punkten; es wird noch gezählt.', 'leer beim ersten Zählen');
            eq(view({ items: [A7], seen: [se({ key: 'a1' })] }).empty.text, 'Keine weiteren Hinweise zu den geprüften Punkten. 1 gesehener Hinweis trifft derzeit zu.', 'gesehene treffen zu (1)');
            eq(view({ items: [A7, B6], seen: [se({ key: 'a1' }), se({ key: 'b1', p: 1, dir: 'F--B', cwd: null, rule: 'H6' })] }).empty.text, 'Keine weiteren Hinweise zu den geprüften Punkten. 2 gesehene Hinweise treffen derzeit zu.', 'gesehene treffen zu (2)');
            eq(view({ items: [A7] }).empty, null, 'mit Meldungen: nicht leer');
            // Leisten
            eq(view({ list: 'ok' }).bar, null, 'keine Leiste');
            eq([view({ list: 'newer' }).bar, view({ list: 'newer' }).locked], ['newer', true], 'neuere Fassung');
            eq([view({ list: 'unreadable' }).bar, view({ list: 'unreadable' }).locked], ['unreadable', false], 'unlesbar');
            eq(view({ list: 'saveFailed' }).bar, 'saveFailed', 'Speichern misslungen');
            eq(HINT_TEXTS.bars.newer.title, 'Die Liste der gesehenen Hinweise stammt von einer neueren Fassung des Cockpits.', 'Titel neuer');
            eq(HINT_TEXTS.bars.newer.text, 'Diese Zentrale liest sie nur. Nach einem Update lassen sich Hinweise wieder als gesehen markieren.', 'Text neuer');
            eq(HINT_TEXTS.bars.unreadable.title, 'Die Liste der gesehenen Hinweise war unlesbar.', 'Titel unlesbar');
            eq(HINT_TEXTS.bars.unreadable.text, 'Sie liegt jetzt als „hints-seen.json.defekt“ daneben, und die Liste beginnt leer. Schon gesehene Hinweise stehen darum wieder hier.', 'Text unlesbar');
            eq(HINT_TEXTS.bars.saveFailed.title, 'Das ließ sich nicht speichern.', 'Titel Speichern');
            eq(HINT_TEXTS.bars.saveFailed.text, 'Die Liste der gesehenen Hinweise ist unverändert. Einzelheiten stehen im Protokoll der Zentrale.', 'Text Speichern');
            // Zahlen in der Überschrift
            eq([HINT_TEXTS.counts(1, 0), HINT_TEXTS.counts(2, 6), HINT_TEXTS.counts(0, 1), HINT_TEXTS.counts(0, 0)], ['1 Warnung', '2 Warnungen, 6 Hinweise', '1 Hinweis', ''], 'Zahlen');
            // Sitzungsumfang: auch in „wird geprüft“ keine Gruppen
            eq(hintsView(st({ checkedAt: null }), { kind: 'session' }, {}).groups.length, 0, 'Sitzung');
            // der Zustand ohne Nachricht
            eq(hintsView(undefined, ALL, { period: 'all' }).status, 'checking', 'ohne Nachricht');
            """);
    }

    [Fact]   // „Was geprüft wird“: 11 Regeln, Werte aus der Nachricht, Fuß; nie „in Ordnung“
    public void Was_geprueft_wird()
    {
        Check("""
            const v = view({});
            eq(v.rules.rows.map(r => r.id), ['H1', 'H2', 'H3', 'H4', 'H5', 'H6', 'H7', 'H8', 'H9', 'H10', 'H15'], '11 Regeln, H4 einmal');
            const row = id => v.rules.rows.find(r => r.id === id);
            eq([row('H1').levelText, row('H1').what, row('H1').limit, row('H1').applies], ['Warnung', '„MEMORY.md“ nur zum Teil geladen', '200 Zeilen oder 25 KB', 'jüngste Sitzung'], 'H1');
            eq([row('H2').what, row('H2').limit, row('H2').applies], ['Ausgabe eines Hooks gekürzt', nb('10_000 Zeichen'), 'Zeitraum'], 'H2');
            eq(row('H3').limit, nb('je nach Kontextfenster 40_000 bis 200_000 Zeichen'), 'H3');
            eq([row('H4').what, row('H4').applies], ['Anweisungsdatei über Claude Codes Startgrenze', 'jüngste Sitzung'], 'H4');
            eq(row('H5').limit, nb('15_000 Token'), 'H5');
            eq(row('H6').limit, '1\u202F% des Kontextfensters', 'H6');
            eq([row('H7').levelText, row('H7').limit], ['Hinweis', 'Empfehlung: unter 200 Zeilen'], 'H7');
            eq([row('H8').limit, row('H8').applies], ['Empfehlung: unter 500 Zeilen', 'Dateien auf der Platte'], 'H8');
            eq(row('H9').limit, nb('25_000 Token oder 256 KB'), 'H9');
            eq(row('H10').limit, nb('25_000 Token oder 50_000 Zeichen'), 'H10');
            eq(row('H15').limit, nb('Haiku 5.5: 100_000 Token Prompt'), 'H15');
            eq(row('H1').source, { text: 'code.claude.com/docs/en/memory', url: 'https://code.claude.com/docs/en/memory' }, 'Quelle');
            eq(v.rules.foot, 'Regeln geprüft mit Claude Code 2.1.332 am 30.11.2026. Keine Meldung heißt nur: Zu diesen Punkten ist nichts belegt. Nicht geprüft wird, wie groß der Grundkontext ist – dafür nennt Anthropic keine Zahl.', 'Fuß');
            // geänderte Zahl in der Nachricht → geänderter Text; unbekannte Regel und fehlende Zahl: Zeile fällt weg
            const w = view({ rules: RULES.filter(r => r.id !== 'H3').map(r => (r.id === 'H5' ? { ...r, limits: { tokens: 20000 } } : r.id === 'H7' ? { ...r, limits: {} } : r)),
              models: [{ name: 'Haiku 5.5', limit: 100000 }, { name: 'Neu 1', limit: 50000 }] });
            eq(w.rules.rows.map(r => r.id), ['H1', 'H2', 'H4', 'H5', 'H6', 'H8', 'H9', 'H10', 'H15'], 'ohne H3 und H7');
            eq(w.rules.rows.find(r => r.id === 'H5').limit, nb('20_000 Token'), 'H5 neue Zahl');
            eq(w.rules.rows.find(r => r.id === 'H15').limit, nb('Haiku 5.5: 100_000 Token Prompt; Neu 1: 50_000 Token Prompt'), 'H15 mehrere Modelle');
            // gemischte Versionen: kein Satz „geprüft mit“
            const mixed = view({ rules: RULES.map(r => (r.id === 'H2' ? { ...r, checkedVersion: '2.2.0' } : r)) });
            eq(mixed.rules.foot.startsWith('Keine Meldung heißt nur'), true, 'gemischte Versionen');
            // nie „in Ordnung“ in irgendeinem Text
            const texts = [];
            const walk = x => { if (typeof x === 'string') texts.push(x); else if (x && typeof x === 'object' && !(x instanceof Map) && !(x instanceof Set)) Object.values(x).forEach(walk); };
            walk(HINT_TEXTS);
            for (const vv of [v, w, view({ items: [A7, A4, B6, G8] }), view({}), view({ checkedAt: null }), view({ items: [A7], seen: [se({ key: 'a1' })] })]) walk(vv);
            for (const sample of [HINT_TEXTS.emptySeen(3), HINT_TEXTS.counts(1, 1), HINT_TEXTS.sub('all'), HINT_TEXTS.others(2)]) texts.push(sample);
            eq(texts.filter(t => /in Ordnung|Ordnung/.test(t)), [], 'nie „in Ordnung“');
            eq(texts.length > 100, true, 'Texte geprüft');
            """);
    }

    [Fact]
    public void Warum_Was_tun_und_Quelle_je_Regel_vollstaendig()
    {
        Check("""
            const SRC = { H1: 'code.claude.com/docs/en/memory', H2: 'code.claude.com/docs/en/hooks', H3: 'code.claude.com/docs/en/memory', H4: 'code.claude.com/docs/en/memory',
              H5: 'code.claude.com/docs/en/sub-agents', H6: 'code.claude.com/docs/en/skills', H7: 'code.claude.com/docs/en/memory', H8: 'code.claude.com/docs/en/skills',
              H9: 'code.claude.com/docs/en/tools-reference', H10: 'code.claude.com/docs/en/mcp', H15: 'platform.claude.com/docs/en/about-claude/pricing' };
            const s = st({ rules: RULES.map(r => ({ ...r, source: 'https://' + SRC[r.id] })) });
            const P4 = 'Claude Code warnt beim Start und in /status selbst, wenn eine Anweisungsdatei zu lang ist. Gezählt wird der geladene Text ohne Kopfdaten (Frontmatter) und HTML-Kommentare. ';
            const S4 = 'Die Doku nennt die Zahl für Dateien auf Abruf; das Programm nutzt sie auch beim Start (gelesen in Claude Code 2.1.332).';
            const T4 = 'Mit /memory Kontext freimachen, Regeln mit „paths“ verwenden und kürzen, was nicht in jeder Sitzung gebraucht wird.';
            const cases = [
              ['H1', it({ rule: 'H1' }),
                'Claude Code lädt beim Start die ersten 200 Zeilen oder 25 KB (25_000 Zeichen), je nachdem, was zuerst erreicht ist. Was darüber liegt, fällt beim nächsten Laden weg; Einträge am Ende fehlen Claude.',
                'Je Eintrag eine Zeile behalten, Einzelheiten in Themendateien verschieben, veraltete Einträge zusammenlegen oder streichen.'],
              ['H2', it({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 1]] }),
                'Ist die Ausgabe länger als 10_000 Zeichen, speichert Claude Code sie in einer Datei im Sitzungsordner. Claude bekommt den Pfad und eine Vorschau der ersten bis zu 2_000 Zeichen und wird nicht aufgefordert, die Datei zu lesen. Die Grenze lässt sich nicht einstellen.',
                'Die Ausgabe des Hooks kürzen: Was Claude immer sehen muss, innerhalb der 10_000 Zeichen halten.'],
              ['H3', it({ rule: 'H3', subject: 'F:\\A\\X.md', days: [[null, 2]] }),
                'Von einer zu großen Anweisungsdatei, die Claude Code auf Abruf lädt, bekommt Claude nur den Anfang. Er endet mit dem Hinweis, den Rest mit „Read“ zu lesen; spätere Anweisungen fehlen Claude bis dahin. Grenze: 40_000 Zeichen bei 200_000 Token Kontextfenster; bei 1 Million Token 150_000, für Opus 4.6 und Sonnet 4.6 200_000.',
                'Die Datei kürzen oder einen Teil in eine oder mehrere Regeldateien verschieben.'],
              ['H4', A4, P4 + '200_000 Zeichen gelten bei Opus 4.6 mit einem Kontextfenster von 1 Million Token. ' + S4, T4],
              ['H4', { ...A4, window: '200k', g: 40000 }, P4 + '40_000 Zeichen gelten bei einem Kontextfenster von 200_000 Token. ' + S4, T4],
              ['H4', { ...A4, window: '1m', g: 150000 }, P4 + '150_000 Zeichen gelten bei einem Kontextfenster von 1 Million Token. ' + S4, T4],
              ['H4', { ...A4, window: 'unknown', g: 200000 }, P4 + 'Modell oder Kontextfenster der Sitzung sind nicht sicher bekannt; darum gilt hier die höchste Grenze, die die Doku nennt. ' + S4, T4],
              ['H4', { ...A4, model: null }, P4 + S4, T4],   // K-4: ohne Modell kein Rahmensatz
              ['H5', it({ rule: 'H5', n: 16000, m: 3 }),
                'Claude Code warnt beim Start selbst, wenn die Beschreibungen der Subagenten zusammen über 15_000 Token liegen; die eingebauten zählen nicht. Gerechnet wird wie in Claude Code: Zeichen geteilt durch 4. Geladen werden trotzdem alle Agenten.',
                'Das Feld „description“ kürzen und Agentendateien entfernen, die nicht mehr gebraucht werden.'],
              ['H6', B6,
                'Zwei Gründe sind möglich: Das Verzeichnis ist voll (es darf 1\u202F% des Kontextfensters füllen; dann lässt Claude Code zuerst die Beschreibungen der am seltensten aufgerufenen Skills weg), oder der Skill steht auf „name-only“. Claude kann solche Skills weiter aufrufen, wählt sie aber seltener von selbst.',
                'Einzelheiten zeigen /skill-doctor und /doctor. Ungenutzte Skills auf „off“ oder „name-only“ stellen, Beschreibungen kürzen oder „skillListingBudgetFraction“ erhöhen (kostet Kontext).'],
              ['H7', A7,
                'Anthropic empfiehlt, jede CLAUDE.md unter 200 Zeilen zu halten. Längere Dateien brauchen mehr Kontext, und Claude hält sich womöglich weniger genau daran.',
                'Teile in Regeln mit „paths“ oder in Skills verschieben und streichen, was sich ableiten lässt (/doctor prüft das). Importe mit @ sparen nichts: Sie werden mitgeladen.'],
              ['H8', G8,
                'Anthropic empfiehlt, SKILL.md unter 500 Zeilen zu halten. Gezählt wird der Text ohne Kopfdaten (Frontmatter).',
                'Ausführliches Nachschlagematerial in eigene Dateien verschieben.'],
              ['H9', it({ rule: 'H9', subject: 'F:\\A\\x.log', days: [[null, 1]] }),
                'Ein Aufruf von „Read“ liefert höchstens 25_000 Token (oder den Wert aus CLAUDE_CODE_FILE_READ_MAX_OUTPUT_TOKENS) und lehnt ganze Dateien über 256 KB ab. Größere Dateien liest Claude in Teilen.',
                'Gezielt suchen lassen („Grep“) oder in Teilen lesen lassen („offset“ und „limit“).'],
              ['H10', it({ rule: 'H10', subject: 'db/query', days: [[null, 1]] }),
                'Über der Grenze speichert Claude Code das Ergebnis in einer Datei; Claude bekommt ihren Pfad statt des Inhalts. Laut Doku liegt die Grenze bei 25_000 Token (MAX_MCP_OUTPUT_TOKENS) oder 50_000 Zeichen; manche Werkzeuge haben eine eigene.',
                'Weniger Zeilen, weniger Felder oder einen kürzeren Zeitraum abfragen lassen. Die Token-Grenze setzt MAX_MCP_OUTPUT_TOKENS.'],
              ['H15', it({ rule: 'H15', name: 'Haiku 5.5', days: [[null, 3]] }),
                'Der Preis von Haiku 5.5 hängt von der Länge des Prompts ab: Anfragen über 100_000 Token kosten mehr; Cache lesen und Cache schreiben zählen mit. Ob das Kontingent eines Abos genauso rechnet, ist nicht belegt.',
                'Den Kontext klein halten oder ein anderes Modell wählen.'],
            ];
            const texts = [];
            cases.forEach(([id, item, why, todo], i) => {
              const f = hintFacts(item, null, s);
              eq(f.why, nb(why), `${id} (${i}) Warum`);
              eq(f.todo, nb(todo), `${id} (${i}) Was tun`);
              eq(f.source, { text: SRC[id], url: 'https://' + SRC[id] }, `${id} (${i}) Quelle`);
              for (const k of ['why', 'todo', 'note', 'also', 'seen', 'checked']) if (typeof f[k] === 'string') texts.push(f[k]);
            });
            // Quelle ohne „https://“: nur Anzeige, kein Link; ohne Quelle null
            const plain = st({ rules: RULES.map(r => (r.id === 'H7' ? { ...r, source: 'code.claude.com/docs/en/memory' } : r.id === 'H8' ? { ...r, source: null } : r)) });
            eq(hintFacts(A7, null, plain).source, { text: 'code.claude.com/docs/en/memory', url: null }, 'Quelle ohne Link');
            eq(hintFacts(G8, null, plain).source, null, 'ohne Quelle');
            // „nie in Ordnung“ auch in den Einzelheiten (why, todo, note, also)
            eq(texts.filter(t => /Ordnung/.test(t)), [], 'nie „in Ordnung“ in den Einzelheiten');
            eq(texts.length >= 3 * cases.length, true, 'Texte der Einzelheiten geprüft');
            """);
    }

    [Fact]   // offene Handlung „gesehen“ mit niedrigerer Stufe blendet eine inzwischen höhere Stufe nie aus
    public void Offene_Handlung_gegen_Aufstieg()
    {
        Check("""
            const items = [A7, A4];
            // (a) Handlung „als Hinweis gesehen“ auf eine Meldung, die jetzt Warnung ist: Zeile bleibt, trägt rose
            const up = view({ items }, ALL, { pending: [{ n: 1, action: 'seen', items: [{ key: 'a2', level: 'info' }] }] });
            const rows = up.groups[0].items;
            eq(keys(up.groups[0]), ['a2', 'a1'], 'Warnung bleibt sichtbar');
            eq([rows[0].warn, rows[0].rose !== null, rows[0].rose && rows[0].rose.level], [true, true, 'info'], 'Zeile trägt rose');
            eq(up.seen.length, 0, 'nicht in der Liste, sie steht oben als Meldung');
            // (b) vorhandener gesehener Eintrag Warnung + offene Handlung Hinweis: bleibt Warnung, Zeile bleibt weg
            const keep = view({ items, seen: [se({ key: 'a2', rule: 'H4', level: 'warn' })] }, ALL,
              { pending: [{ n: 1, action: 'seen', items: [{ key: 'a2', level: 'info' }] }] });
            eq(keys(keep.groups[0]), ['a1'], 'Warnung bleibt ausgeblendet');
            eq(keep.seen.map(e => [e.key, e.level]), [['a2', 'warn']], 'Eintrag bleibt Warnung');
            // (c) Handlung „als Warnung gesehen“ auf eine Warnung blendet aus und merkt die Warnung
            const w = view({ items }, ALL, { pending: [{ n: 1, action: 'seen', items: [{ key: 'a2', level: 'warn' }] }] });
            eq([keys(w.groups[0]), w.seen.map(e => e.level)], [['a1'], ['warn']], 'Warnung gesehen');
            """);
    }

    [Fact]   // hintFacts, hintSentence und hintShort nehmen auch eine Zeile der Ansicht
    public void Zeile_der_Ansicht_wie_Meldung()
    {
        Check("""
            const H2x = it({ key: 'h2', rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 61], ['2026-11-30', 3]] });
            const f = { items: [A4, B6, H2x, A7] };
            const state = st(f);
            const v = view(f, ALL, { period: '30d' });
            const row = key => v.groups.flatMap(g => g.items).find(i => i.key === key);
            // H4 (Fenster, Modell, also, disk), H6 (Namen), H7: gleiches Ergebnis wie mit der Rohmeldung
            for (const [key, raw] of [['a2', A4], ['b1', B6], ['a1', A7]]) {
              eq(hintFacts(row(key), null, state), hintFacts(raw, null, state), `Einzelheiten ${key}`);
              eq(hintSentence(row(key), state, '30d'), hintSentence(raw, state, '30d'), `Satz ${key}`);
              eq(hintShort(row(key), state), hintShort(raw, state), `Kurzsatz ${key}`);
              eq(hintSentence(row(key), state, '30d'), row(key).sentence, `Satz ${key} = Zeile`);
            }
            eq(hintFacts(row('a2'), null, state).why.includes(nb('200_000 Zeichen gelten bei Opus 4.6')), true, 'H4: Rahmen im Warum');
            eq(hintFacts(row('b1'), null, state).names, ['a', 'b'], 'H6: Namen');
            // H2: die Summe des Zeitraums (3), nicht die aller Tage (64)
            const s2 = hintSentence(row('h2'), state, '30d');
            eq([s2.includes('3-mal'), s2.includes('64-mal'), s2 === row('h2').sentence], [true, false, true], 'H2 Satz mit Summe des Zeitraums');
            eq(hintShort(row('h2'), state), 'Ausgabe des Hooks „start.ps1 (SessionStart)“ gekürzt', 'H2 Kurzsatz');
            eq(hintFacts(row('h2'), null, state).label, 'Hook', 'H2 Einzelheiten');
            // die Rohmeldung der Nachricht rechnet weiter mit der Summe aller Tage
            eq(hintSentence(state.items[2], state, 'all').includes('64-mal'), true, 'Rohmeldung: alle Tage');
            """);
    }

    [Fact]
    public void H15_ohne_Modell_in_der_Preisliste()
    {
        Check("""
            const noModels = st({ models: [] });
            const other = st({ models: [{ name: 'Andere 1', limit: 50000 }] });
            const item = it({ key: 'm', rule: 'H15', name: 'Haiku 5.5', days: [['2026-11-30', 3]] });
            for (const [label, s] of [['ohne models', noModels], ['anderes Modell', other]]) {
              eq(hintSentence(item, s, '30d'), null, `Satz ${label}`);
              eq(hintShort(item, s), null, `Kurzsatz ${label}`);
              eq(hintFacts(item, null, s).why, null, `Warum ${label}`);
            }
            eq(view({ items: [item] }, ALL, { period: '30d' }).groups.length, 1, 'mit Modell: Meldung da');
            eq(hintsView(noModels, ALL, { period: '30d', now: NOW }).groups.length, 0, 'ohne Modell: Meldung fällt weg');
            const withItem = st({ models: [], items: [item] });
            eq(hintsView(withItem, ALL, { period: '30d', now: NOW }).groups.length, 0, 'ohne Modell in der Ansicht: fällt weg');
            // die Tabelle darf ohne models die Zahl der Regel nennen
            eq(hintsView(noModels, ALL, { now: NOW }).rules.rows.find(r => r.id === 'H15').limit, nb('100_000 Token Prompt'), 'Tabelle ohne models');
            """);
    }

    [Fact]   // gesehener Eintrag ohne bildbaren Kurzsatz bleibt in der Liste (Text der Tabelle), nur unbekannte Regel fällt weg
    public void Gesehene_ohne_Kurzsatz_bleiben_in_der_Liste()
    {
        Check("""
            const seen = [
              se({ key: 'm1', rule: 'H15', subject: 'claude-haiku-5-5', name: 'Haiku 5.5', at: '2026-11-27' }),
              se({ key: 'e1', rule: 'H7', subject: '', at: '2026-11-26' }),
              se({ key: 'u1', rule: 'H99', subject: 'x' }),
              se({ key: 'r1', rule: 'H9', subject: 'F:\\A\\x.log', at: '2026-11-25' }),
            ];
            const v = hintsView(st({ models: [], seen, rules: RULES.filter(r => r.id !== 'H9') }), ALL, { now: NOW });
            eq(v.seen.map(e => e.key), ['m1', 'e1', 'r1'], 'unbekannte Regelkennung fällt weg, die anderen bleiben');
            const by = k => v.seen.find(e => e.key === k);
            eq(by('m1').short, 'Antworten über der Preisschwelle des Modells – Haiku 5.5', 'Zahl fehlt: Text der Tabelle mit Namen');
            eq(by('e1').short, '„CLAUDE.md“ oder „CLAUDE.local.md“ zu lang', 'ohne Namen: nur der Text der Tabelle');
            eq(by('r1').short, 'Grenze je Leseaufruf überschritten', 'Regel nicht in der Nachricht');
            eq([by('m1').applies, by('r1').applies, by('r1').appliesNote], [false, false, null], 'trifft derzeit nicht zu');
            // mit Zahl: der gewöhnliche Kurzsatz
            const ok = hintsView(st({ seen: [se({ key: 'k', subject: 'F:\\A\\CLAUDE.md' })] }), ALL, { now: NOW });
            eq(ok.seen[0].short, '„CLAUDE.md“ über 200 Zeilen', 'gewöhnlicher Kurzsatz');
            // der erste Durchgang: kein „trifft nicht zu“
            eq(hintsView(st({ models: [], seen, firstPass: true }), ALL, { now: NOW }).seen.find(e => e.key === 'm1').applies, null, 'erster Durchgang');
            """);
    }

    [Fact]
    public void Dazu_mit_und_ohne_Platte()
    {
        Check("""
            const s = st();
            const tricky = it({ rule: 'H4', level: 'warn', subject: 'F:\\A\\Das hat Plan.md', n: 212000, g: 200000, window: 'big', model: 'Opus 4.6' });
            eq(hintFacts({ ...tricky, also: { rule: 'H7', n: 300, disk: true } }, null, s).also, nb('„Das hat Plan.md“ hat auf der Platte mindestens 300 Zeilen (Empfehlung: unter 200)'), 'Name mit „ hat “ bleibt heil');
            eq(hintFacts({ ...tricky, also: { rule: 'H7', n: 300, disk: false } }, null, s).also, '„Das hat Plan.md“ hat 300 Zeilen (Empfehlung: unter 200)', 'ohne disk');
            eq(hintFacts(tricky, null, s).also, null, 'ohne Zusatz');
            eq(hintFacts({ ...tricky, also: { rule: 'H4', n: 250000, disk: true } }, null, s).also.startsWith(nb('„Das hat Plan.md“ hat auf der Platte mindestens 250_000 Zeichen, mehr als')), true, 'H4 als Zusatz mit disk');
            eq(hintFacts({ ...tricky, also: { rule: 'H4', n: 250000, disk: false } }, null, s).also.startsWith(nb('„Das hat Plan.md“ hat 250_000 Zeichen, mehr als')), true, 'H4 als Zusatz ohne disk');
            // der Satz der Meldung selbst trägt den Zusatz nie
            eq(hintSentence({ ...tricky, disk: true }, s, 'all').includes('auf der Platte'), false, 'Satz ohne Platte');
            """);
    }

    [Fact]   // Zeitzone als Funktion, Tagesgrenze, „geprüft“ über Mitternacht, kein Zeitraum ohne now
    public void Zeitgrenzen()
    {
        Check("""
            const count = (days, period, now, tz) => {
              const g = view({ items: [it({ key: 'h', rule: 'H2', subject: 'a\u001Fb', days })] }, ALL, { period, now, tz }).groups[0];
              return g ? g.items[0].count : 0;
            };
            // westlich von UTC (UTC−5): 23:30 Ortszeit am 30.11. ist am 01.12. 04:30 UTC
            const west = Date.UTC(2026, 11, 1, 4, 30), tzW = () => 300;
            const dW = [['2026-11-23', 8], ['2026-11-24', 4], ['2026-11-30', 3]];
            eq([count(dW, 'today', west, tzW), count(dW, '7d', west, tzW), count(dW, '30d', west, tzW)], [3, 7, 15], 'westlich: heute, 7 Tage, 30 Tage');
            eq(count(dW, 'today', west), 0, 'ohne Zeitzone-Funktion (Berlin): schon der nächste Tag');
            // östlich (UTC+10): 00:30 Ortszeit am 01.12. ist am 30.11. 14:30 UTC
            const east = Date.UTC(2026, 10, 30, 14, 30), tzE = () => -600;
            const dE = [['2026-11-24', 9], ['2026-11-25', 4], ['2026-11-30', 3], ['2026-12-01', 2]];
            eq([count(dE, 'today', east, tzE), count(dE, '7d', east, tzE), count(dE, '30d', east, tzE)], [2, 9, 18], 'östlich: heute, 7 Tage, 30 Tage');
            eq(count(dE, 'today', east), 5, 'ohne Zeitzone-Funktion (Berlin): noch der 30.11.');
            // „geprüft“ über Mitternacht (Berlin, UTC+1): jetzt 01.12. 00:10
            const now = Date.UTC(2026, 10, 30, 23, 10);
            const chk = (at, tz) => view({ checkedAt: at }, ALL, { now, tz }).checked;
            const tzB = () => -60, tzU = () => 0;
            eq(chk(Date.UTC(2026, 10, 30, 21, 50), tzB), 'geprüft am 30.11. um 22:50 Uhr', 'gestern');
            eq(chk(Date.UTC(2026, 10, 30, 23, 5), tzB), 'geprüft um 00:05 Uhr', 'heute nach Mitternacht');
            eq(chk(Date.UTC(2026, 10, 30, 23, 5), tzU), 'geprüft um 23:05 Uhr', 'andere Zeitzone: Uhrzeit und Tag folgen ihr');
            eq(chk(Date.UTC(2026, 10, 30, 21, 50), tzU), 'geprüft um 21:50 Uhr', 'andere Zeitzone: derselbe Tag');
            eq(HINT_TEXTS.checked(Date.UTC(2026, 10, 30, 21, 50), now, tzB), 'geprüft am 30.11. um 22:50 Uhr', 'checked() mit Zeitzone-Funktion');
            // ohne gültiges now: keine Zeitraum-Regel mit begrenztem Zeitraum (nie raten), „alle“ und Stand-Regeln bleiben
            const days = [[null, 60], ['2026-11-30', 3]];
            for (const bad of [undefined, NaN, null]) {
              for (const period of ['today', '7d', '30d']) eq(count(days, period, bad), 0, `ohne now: ${period} fällt weg`);
              eq(count(days, 'all', bad), 63, 'ohne now: alle');
            }
            eq(view({ items: [A7] }, ALL, { period: '7d', now: undefined }).groups[0].items.length, 1, 'ohne now: Stand-Regel bleibt');
            """);
    }

    [Fact]   // Grenzfälle der Texte, Kürzung im Nebeneinander, Einzahl, Dazu ohne disk
    public void Grenzfaelle_der_Texte()
    {
        Check("""
            const s = st();
            const sent = (o, p = '30d') => hintSentence(it(o), s, p);
            const one = [['2026-11-30', 1]];
            // (a) Grenze von H1 ohne volle Tausender: Zeichen statt KB
            const s1 = st({ rules: RULES.map(r => (r.id === 'H1' ? { ...r, limits: { lines: 200, chars: 25500 } } : r)) });
            eq(hintSentence(it({ rule: 'H1' }), s1, 'all'), nb('„MEMORY.md“ nur zum Teil geladen (Grenze 200 Zeilen oder 25_500 Zeichen)'), 'H1 Satz ohne KB');
            eq(hintFacts(it({ rule: 'H1' }), null, s1).why.startsWith(nb('Claude Code lädt beim Start die ersten 200 Zeilen oder 25_500 Zeichen, je nachdem')), true, 'H1 Warum ohne KB');
            eq(hintsView(s1, ALL, { now: NOW }).rules.rows[0].limit, nb('200 Zeilen oder 25_500 Zeichen'), 'H1 Tabelle ohne KB');
            // (b) Hook ohne Ereignis, MCP-Werkzeug ohne Server
            eq(sent({ rule: 'H2', subject: 'start.ps1', days: one }), nb('Ausgabe des Hooks „start.ps1“ in 30 Tagen einmal gekürzt (Grenze 10_000 Zeichen)'), 'Hook ohne Ereignis');
            eq(sent({ rule: 'H2', subject: 'Stop\u001F', days: one }), null, 'Hook ohne Namen');
            eq(sent({ rule: 'H10', subject: 'query', days: one }), 'Ergebnis des MCP-Werkzeugs „query“ in 30 Tagen einmal in eine Datei ausgelagert', 'MCP ohne „/“');
            eq(sent({ rule: 'H10', subject: '/query', days: one }), 'Ergebnis des MCP-Werkzeugs „query“ in 30 Tagen einmal in eine Datei ausgelagert', 'MCP mit leerem Server');
            eq(sent({ rule: 'H10', subject: 'db/', days: one }), null, 'MCP ohne Werkzeug');
            eq(hintShort(it({ rule: 'H10', subject: 'query' }), s), 'Ergebnis des MCP-Werkzeugs „query“ in eine Datei ausgelagert', 'MCP Kurzsatz ohne Server');
            // (c) H4 mit Fenster 1m
            eq(sent({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 160000, g: 150000, window: '1m' }), nb('„CLAUDE.md“ hat 160_000 Zeichen, mehr als Claude Codes Grenze von 150_000 Zeichen'), 'H4 1m');
            // (d) Kürzung im Nebeneinander: fünf je Gruppe, im Projekt zehn
            const many = Array.from({ length: 12 }, (_, i) => it({ key: 'i' + i, rule: 'H7', subject: `F:\\A\\d${String(i).padStart(2, '0')}\\CLAUDE.md`, n: 300 + i, at: `2026-11-${String(10 + i).padStart(2, '0')}` }));
            const sd = view({ items: many }, SIDE).groups[0];
            eq([sd.items.length, sd.shown, sd.more], [12, 5, 7], 'Nebeneinander: 5 gezeigt');
            const fd = view({ items: many }, FOLDER).groups[0];
            eq([fd.shown, fd.more], [10, 2], 'Projekt: 10 gezeigt');
            // (f) Einzahl „einmal“ bei H3 und H10
            eq(sent({ rule: 'H3', subject: 'F:\\A\\X.md', days: one }), nb('„X.md“ in 30 Tagen einmal nur mit dem Anfang geladen (Grenze je nach Kontextfenster 40_000 bis 200_000 Zeichen)'), 'H3 einmal');
            eq(sent({ rule: 'H3', subject: 'F:\\A\\X.md', days: [['2026-11-30', 2]] }).includes('2-mal'), true, 'H3 zweimal');
            eq(sent({ rule: 'H10', subject: 'db/query', days: [['2026-11-30', 2]] }).includes('2-mal'), true, 'H10 zweimal');
            // (g) Dazu ohne disk
            eq(hintFacts(it({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: 'big', also: { rule: 'H7', n: 300, disk: false } }), null, s).also,
              '„CLAUDE.md“ hat 300 Zeilen (Empfehlung: unter 200)', 'Dazu ohne disk');
            """);
    }

    [Fact]   // Texte der Knöpfe, Tooltips, Ansagen wörtlich
    public void Texte_der_Knoepfe_und_Ansagen()
    {
        Check("""
            const B = HINT_TEXTS.buttons, T = HINT_TEXTS.tips, N = HINT_TEXTS.announce;
            eq([B.seen, B.seenAll, B.restore, B.restoreAll, B.copyPath, B.copied, B.showLess, B.showOthers],
               ['Gesehen', 'Alle gezeigten als gesehen', 'Wieder zeigen', 'Alle wieder zeigen', 'Pfad kopieren', 'Kopiert', 'Weniger zeigen', 'Alle Projekte zeigen'], 'Knöpfe');
            eq(T.seenInfo, 'Ausblenden; kommt wieder, falls daraus eine Warnung wird', 'Tooltip Hinweis');
            eq(T.seenWarn, 'Ausblenden; steht dann unter „Gesehene Hinweise“', 'Tooltip Warnung');
            eq(T.seenAll, 'Markiert die sichtbaren Zeilen dieses Umfangs als gesehen', 'Tooltip alle gezeigten');
            eq(T.restoreAll, 'Gilt für die Einträge dieses Umfangs', 'Tooltip alle wieder zeigen');
            eq(T.locked, 'Gesperrt: Die Liste der gesehenen Hinweise stammt von einer neueren Fassung des Cockpits.', 'Tooltip gesperrt');
            eq([HINT_TEXTS.aria.seen('X'), HINT_TEXTS.aria.restore('X')], ['Gesehen: X', 'Wieder zeigen: X'], 'aria-label');
            eq([N.seen, N.seenLast, N.seenMany(3), N.restored, N.restoredLater, N.restoredMany(2), N.copied],
               ['Als gesehen markiert.', 'Als gesehen markiert. Keine Hinweise mehr danach.', '3 als gesehen markiert.', 'Wird wieder gezeigt.', 'Wird wieder gezeigt, sobald es zutrifft.', '2 werden wieder gezeigt, sobald sie zutreffen.', 'Kopiert'], 'Ansagen');
            eq([HINT_TEXTS.title, HINT_TEXTS.seenTitle, HINT_TEXTS.rulesTitle, HINT_TEXTS.gone, HINT_TEXTS.appliesNow, HINT_TEXTS.appliesNot, HINT_TEXTS.appliesChecking],
               ['Hinweise', 'Gesehene Hinweise', 'Was geprüft wird', 'Projekt nicht mehr vorhanden', 'trifft derzeit zu', 'trifft derzeit nicht zu', 'wird geprüft …'], 'Überschriften');
            eq(HINT_TEXTS.seenOn('27.11.2026'), 'gesehen am 27.11.2026', 'gesehen am');
            eq(HINT_TEXTS.provisionalTitle, 'Noch nicht alle Protokolle der Auswahl sind gezählt; es können Hinweise dazukommen.', 'vorläufig');
            """);
    }

    // ---------- Texte aus texts/central-stats-hints.js, Formate über format.js ----------

    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";
    private const string DeWithEnUs = "?lang=de&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void CheckQuery(string query, string body) =>
        JsModule.LoadWithQuery(query, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-stats-hints-format.js", "texts/central-stats-hints.js")
            .Check(Rig + body);

    [Fact]   // Uhrzeit und Tag der Prüfung folgen dem Profil; Deutsch bleibt gleich
    public void Geprueft_um_englisch()
    {
        const string body = """
            const EARLIER = Date.UTC(2026, 10, 29, 22, 58);          // 29.11. 23:58 Ortszeit
            const at = ms => hintsView(st({ checkedAt: ms }), ALL, { period: 'all', now: NOW }).checked;
            return [at(CHECKED), at(EARLIER), at(Date.UTC(2026, 10, 30, 14, 30))];
            """;
        Check("eq((() => {" + body + "})(), ['geprüft um 21:40 Uhr', 'geprüft am 29.11. um 23:58 Uhr', 'geprüft um 15:30 Uhr'], 'de');");
        CheckQuery(EnUs, "eq((() => {" + body + "})(), ['checked at 9:40 PM', 'checked on 11/29 at 11:58 PM', 'checked at 3:30 PM'], 'en-US');");
    }

    [Fact]   // „gesehen am“, „Regel geprüft am“ und Aufstieg: Datum über format.js, nie aus dem ISO-Text geschnitten
    public void Datumsangaben_folgen_dem_Profil()
    {
        const string body = """
            const s = st();
            const f = hintFacts(A4, se({ level: 'info', at: '2026-11-12' }), s);
            return [HINT_TEXTS.seenOn(shownDate('2026-10-12')), f.seen, f.checked];
            """;
        Check("eq((() => {" + body + "})(), ['gesehen am 12.10.2026', 'Am 12.11.2026 als Hinweis gesehen; inzwischen ist daraus eine Warnung geworden.', 'Regel geprüft mit Claude Code 2.1.332 am 30.11.2026.'], 'de');");
        CheckQuery(EnUs, "eq((() => {" + body + "})(), ['seen on 10/12/2026', 'Seen as a hint on 11/12/2026; it has since become a warning.', 'Rule checked with Claude Code 2.1.332 on 11/30/2026.'], 'en-US');");
    }

    private const string EnglishRig = """
        const s = st();
        const day = (n, d = '2026-11-30') => [[null, 0], [d, n]];
        const CASES = [
          it({ rule: 'H1', n: 231, unit: 'lines' }),
          it({ rule: 'H1', n: 26000, unit: 'chars' }),
          it({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: day(1) }),
          it({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: day(64) }),
          it({ rule: 'H3', subject: 'F:\\A\\CLAUDE.md', days: day(3) }),
          ...['200k', '1m', 'big', 'unknown'].map(w => it({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', n: 212000, g: 200000, window: w, model: 'Opus 4.6', disk: w === 'big',
            also: { rule: 'H7', n: 1432, disk: true } })),
          it({ rule: 'H5', n: 16000, m: 1 }), it({ rule: 'H5', n: 16000, m: 12 }), it({ rule: 'H5', n: 16000 }),
          it({ rule: 'H6', n: 1, m: 41, names: ['a', 'b'], more: 10 }), it({ rule: 'H6', n: 12, m: 41, names: ['a', 'b'], more: 10 }),
          it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 231, disk: true }),
          it({ rule: 'H8', subject: 'F:\\A\\skills\\x\\SKILL.md', name: 'x', n: 620 }), it({ rule: 'H8', n: 620 }),
          it({ rule: 'H9', subject: 'F:\\A\\x.log', days: day(2), n: 30000, g: 25000, unit: 'token' }),
          it({ rule: 'H9', subject: 'F:\\A\\x.log', days: day(1), n: 300, g: 256, unit: 'kb' }),
          it({ rule: 'H10', subject: 'db/query', days: day(3) }), it({ rule: 'H10', subject: 'query', days: day(1) }),
          it({ rule: 'H15', name: 'Haiku 5.5', days: day(3) }), it({ rule: 'H15', name: 'Haiku 5.5', days: day(1) }),
        ];
        const GERMAN = /[äöüÄÖÜß„“]|\b(Zeile|Zeilen|Zeichen|Datei|Hinweis|Hinweise|Warnung|Warnungen|nicht|und|oder|mit|nur|Grenze|geladen|gekürzt|gesehen|Projekt|Projekte|Werkzeug|Modell|Antwort|Antworten|einmal|heute|insgesamt|Tagen|Kontextfenster)\b/;
        const strings = o => Object.values(o).flatMap(v => (typeof v === 'string' ? [v] : Array.isArray(v) ? v.flatMap(x => (typeof x === 'string' ? [x] : [])) : v && typeof v === 'object' ? strings(v) : []));
        """;

    [Fact]   // Alle elf Regeln und alle festen Texte auf Englisch, ohne deutsche Zeichen und Wörter
    public void Hinweise_englisch_ohne_deutsche_Zeichen()
    {
        CheckQuery(EnUs, EnglishRig + """
            const texts = [];
            for (const item of CASES) {
              const f = hintFacts(item, null, s);
              texts.push(hintSentence(item, s, '30d'), hintShort(item, s), f.label, f.why, f.todo, f.also, f.note, f.checked);
            }
            for (const [i, m] of ['lines', 'chars'].entries()) texts.push(hintFacts(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 231 + i, unit: m, disk: true }), null, s).note);
            const v = hintsView(st({ items: CASES.map((c, i) => ({ ...c, key: 'k' + i })) }), ALL, { period: '7d', now: NOW });
            texts.push(v.checked, v.summary, v.sub, ...v.rules.rows.flatMap(r => [r.levelText, r.what, r.limit, r.applies]), v.rules.foot);
            const T = { ...HINT_TEXTS, counts: HINT_TEXTS.counts(1, 2) + HINT_TEXTS.counts(2, 1), emptySeen: HINT_TEXTS.emptySeen(1) + HINT_TEXTS.emptySeen(3),
              others: HINT_TEXTS.others(1) + HINT_TEXTS.others(2), names: HINT_TEXTS.names(['a', 'b'], 3), sub: HINT_TEXTS.sub('7d'), checked: undefined,
              seenOn: HINT_TEXTS.seenOn('x'), appliesNotPeriod: HINT_TEXTS.appliesNotPeriod('7d'), groupAllSum: HINT_TEXTS.groupAllSum('x'),
              when: undefined, aria: undefined, announce: undefined, buttons: undefined, rulesFoot: undefined };
            texts.push(...strings(T), HINT_TEXTS.when.period('x'), HINT_TEXTS.when.state('x'), HINT_TEXTS.when.disk, HINT_TEXTS.aria.seen('x'), HINT_TEXTS.aria.restore('x'),
              ...strings({ ...HINT_TEXTS.announce, many: undefined }), HINT_TEXTS.announce.seenMany(2), HINT_TEXTS.announce.restoredMany(2),
              ...strings({ ...HINT_TEXTS.buttons, showAll: undefined, moreProjects: undefined }), HINT_TEXTS.buttons.showAll(5), HINT_TEXTS.buttons.moreProjects(1), HINT_TEXTS.buttons.moreProjects(3),
              HINT_TEXTS.rulesFoot('2.1.332', '11/30/2026'), HINT_TEXTS.rulesFoot(null, null));
            const flat = texts.filter(t => typeof t === 'string');
            eq(flat.length > 150, true, 'genug Texte geprüft: ' + flat.length);
            eq(flat.filter(t => GERMAN.test(t)), [], 'kein deutsches Zeichen oder Wort');
            eq(hintSentence(CASES[0], s, '30d'), '"MEMORY.md" with 231 lines only partly loaded (limit 200 lines or 25 KB)', 'H1 Satz');
            eq(hintSentence(CASES[3], s, '30d'), 'Output of the hook "start.ps1 (SessionStart)" truncated 64 times in 7 days (limit 10,000 characters)'.replace('in 7 days', 'in 30 days'), 'H2 Satz');
            """);
    }

    [Fact]   // P-C: Tausender in den Hinweisen nach dem Profil der Region (auch das feste Fenster von 200 000 Token); Deutsch behält U+202F
    public void Hinweise_Tausender_englisch()
    {
        const string body = """
            const f = o => hintFacts({ ...A4, ...o }, null, st());
            return [f({ window: '200k', g: 40000 }).why, f({ window: 'big' }).why, hintFacts(it({ rule: 'H3' }), null, st()).why,
              hintSentence(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', n: 12345 }), st(), 'all')];
            """;
        CheckQuery(EnUs, "const r = (() => {" + body + "})();"
            + "eq(r[0].includes('40,000 characters'), true, '200k: Zeichen'); eq(r[0].includes('context window of 200,000 tokens'), true, 'WINDOW_200K im Profil en-US'); eq(r[2].includes('a 200,000-token context window'), true, 'H3: Fenster');"
            + "eq(r[1].includes('200,000 characters'), true, 'big'); eq(r[2].includes('with 1 million tokens 150,000'), true, 'H3 Warum');"
            + "eq(r[3], '\"CLAUDE.md\" has 12,345 lines (recommended: under 200)', 'H7 Satz');"
            + "eq(r.join('').includes('\\u202F'), false, 'kein U+202F im englischen Text');");
        CheckQuery(DeWithEnUs, "const r = (() => {" + body + "})();"
            + "eq(r[0].includes('40\\u202F000 Zeichen gelten bei einem Kontextfenster von 200\\u202F000 Token'), true, 'Deutsch behält U+202F bei Region en-US');"
            + "eq(r[3], '„CLAUDE.md“ hat 12\\u202F345 Zeilen (Empfehlung: unter 200)', 'H7 Satz deutsch');");
    }

    [Fact]   // Der Fakt „Datei“ bleibt ein Pfad, wenn die Beschriftung englisch ist (Auswahl nach key, nie nach dem Wort)
    public void isPath_nach_key_unter_Englisch()
    {
        CheckQuery(EnUs, """
            const f = hintFacts(A7, null, st());
            eq([f.label, f.value, f.isPath], ['File', 'F:\\A\\CLAUDE.md', true], 'H7: Datei ist Pfad');
            const h = hintFacts(it({ rule: 'H2', subject: 'SessionStart\u001Fstart.ps1', days: [[null, 1]] }), null, st());
            eq([h.label, h.isPath], ['Hook', false], 'H2: Hook ist kein Pfad');
            const t = hintFacts(it({ rule: 'H10', subject: 'db/query', days: [[null, 1]] }), null, st());
            eq([t.label, t.value, t.isPath], ['Tool', 'query', false], 'H10: Werkzeug ist kein Pfad');
            eq(hintFacts(it({ rule: 'H15', name: 'Haiku 5.5', days: [[null, 1]] }), null, st()).label, 'Model', 'H15');
            """);
    }

    [Fact]
    public void Zusatz_Seither_geaendert_deutsch_wortgleich_bei_Einzahl()
    {
        const string body = """
            const s = st();
            const note = o => hintFacts(it({ rule: 'H7', subject: 'F:\\A\\CLAUDE.md', disk: true, ...o }), null, s).note;
            return [note({ n: 1 }), note({ n: 1432 }), hintFacts(it({ rule: 'H4', subject: 'F:\\A\\CLAUDE.md', disk: true, n: 1, g: 200000, window: 'big', model: 'Opus 4.6' }), null, s).note];
            """;
        Check("eq((() => {" + body + "})(), ['Seither geändert – auf der Platte mindestens 1 Zeilen', 'Seither geändert – auf der Platte mindestens 1\u202F432 Zeilen', 'Seither geändert – auf der Platte mindestens 1 Zeichen'], 'de wie vor E3');");
        CheckQuery(EnUs, "eq((() => {" + body + "})(), ['Changed since then – at least 1 line on disk', 'Changed since then – at least 1,432 lines on disk', 'Changed since then – at least 1 character on disk'], 'en');");
    }
}
