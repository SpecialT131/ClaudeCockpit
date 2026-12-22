// CentralStatsFormatTests.cs – Tests der reinen Regeln des Bereichs „Statistik“ der Zentrale und der Kennzahlen der Sitzungsseite
// Zweck: prüft ohne DOM, was die Seite aus der Übersicht central-stats (HostMessages.CentralStats) macht: Gewichte je Art und Stufe
//        (Haiku über 100 000 Token mit eigenem Satz), unbekannte Modelle in keinem Anteil und doch gezählt, Umfang aus der Auswahl links
//        (Projekt genau sein Ordner, Unterordner als eigenes Projekt, Sitzung nach Kennung, Nebeneinander mit beendeter Spalte,
//        angehängtes Cockpit ohne Kennung), Zeitraum nach Tagen der Ortszeit (Mitternacht, Zeitumstellung, Zeilen mit day null nur in
//        „Alle“), „Aus dem Cache“, Grundlast je Sitzung und im Mittel nach Anfragen, die Ranglisten (Kreuztabelle, Agenten, geschätzte
//        Listen mit eigenem Anteil, MCP-Server mit Werkzeugen, Dateien mit Projekt, Bilder, Reihenfolge), die Zahlenformen aus 4.15, die
//        Kennzahlen der Sitzungsseite und die leeren Zustände aus 4.14. Zeitzone der Engine Europe/Berlin; „jetzt“ ist Montag,
//        23.11.2026, 13:00 Ortszeit.
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralStatsFormatTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-stats-format.js").Check(Rig + body);

    /// <summary>Übersicht wie vom Host (HostMessages.CentralStats), Zeilen von central-state und Projekte des Bands.</summary>
    private const string Rig = """
        const NOW = Date.UTC(2026, 10, 23, 12, 0);   // Montag, 23.11.2026, 13:00 in Berlin
        const G = n => `3d8b2e4a-3f0c-4b2a-9c7d-8e3f4a5b6c${String(n).padStart(2, '0')}`;
        const A = 'C:\\Projekte\\Alpha', AK = 'c:\\projekte\\alpha', DK = 'c:\\projekte\\alpha\\docs';
        const OPUS = 'claude-opus-5-5', HAIKU = 'claude-haiku-5-5', NEU = 'claude-sonnet-6-0-preview';
        const M1 = 1000000;
        const WEIGHTS = { date: '2026-11-24', models: {
          [OPUS]: { name: 'Opus 5.5', in: 4, w5: 5, w1h: 8, read: 0.2, out: 20, long: null },
          [HAIKU]: { name: 'Haiku 5.5', in: 0.1, w5: 0.125, w1h: 0.2, read: 0.01, out: 0.5, long: { in: 0.5, w5: 0.625, w1h: 1, read: 0.05, out: 2.5 } },
        } };
        const CATALOG = [
          { id: OPUS, name: 'Opus 5.5', window: 1000000, efforts: ['low', 'medium', 'high', 'xhigh', 'max'] },
          { id: 'claude-haiku-5-5-20261001', name: 'Haiku 5.5', window: 200000, efforts: ['low', 'high'] },
        ];
        const SESS = [
          { id: G(1), cwd: A, baseline: 20000, baselineDay: '2026-11-20', last: '2026-11-23T11:00:00.000Z' },
          { id: G(2), cwd: 'c:/projekte/ALPHA/', baseline: 30000, baselineDay: '2026-11-21', last: '2026-11-22T20:00:00.000Z' },   // anders geschrieben
          { id: G(3), cwd: 'D:\\Beta', baseline: 10000, baselineDay: '2026-11-23', last: '2026-11-23T09:00:00.000Z' },
          { id: G(4), cwd: 'C:\\Projekte\\Alpha\\docs', baseline: null, baselineDay: null, last: null },                          // Unterordner
          { id: G(5), cwd: null, baseline: null, baselineDay: null, last: null },                                                   // ohne Ordner
        ];
        const T = '2026-11-23';
        const u = (s, day, kind, key, model, answers, t = {}, tier = 0) =>
          [s, day, kind, key, model, tier, answers, t.input ?? 0, t.w5 ?? 0, t.w1h ?? 0, t.read ?? 0, t.out ?? 0];
        const msg = (f = {}) => ({ type: 'central-stats', failed: false, rebuilt: false, firstPass: false, archive: true, recentFrom: '2026-10-14',
          weights: WEIGHTS, catalog: CATALOG, sessions: SESS, usage: [], context: [], tools: [], runs: [], ...f });
        const rows = [
          { sessionId: G(1), cwd: A, title: 'Gestaltung', state: 'working', source: 'cockpit' },
          { sessionId: G(2), cwd: A, title: 'Rahmen', state: 'idle', source: 'cockpit' },
          { sessionId: G(3), cwd: 'D:\\Beta', title: 'Beta-Arbeit', state: 'ended', source: 'cockpit', endedCockpit: true },
          { sessionId: 'pid:4711', cwd: A, title: 'Angehängt', state: 'idle', source: 'terminal', attached: true },
        ];
        const projects = [
          { key: 'p:' + AK, cwd: A, name: 'Alpha', exists: true },
          { key: 'p:d:\\beta', cwd: 'D:\\Beta', name: 'Beta', exists: false },
          { key: 'p:' + DK, cwd: 'C:\\Projekte\\Alpha\\docs', name: 'docs', exists: true },
          { key: 'p:e:\\neu', cwd: 'E:\\Neu', name: 'Neu', exists: true },                                                           // nie gezählt
        ];
        const TITLES = new Map([[G(1), 'Gestaltung'], [G(3).toUpperCase(), 'Beta-Arbeit']]);
        const scopeOf = (key, frame = null) => statsScope(key, { sessions: rows, projects, frame });
        const view = (state, key, f = {}) => statsView(state, scopeOf(key, f.frame ?? null),
          { period: 'all', now: NOW, projects, titles: TITLES, ...f });
        const r3 = x => (x === null || x === undefined ? null : Math.round(x * 1000) / 1000);
        const keys = list => list.map(r => r.key);

        """;

    // ---------- Gewichte ----------

    [Fact]
    public void weightOf_Arten_mal_Satz_und_Tier_1() => Check("""
        const w = row => r3(weightOf(row, normalizeStats(msg()).weights));
        const one = (model, f, tier = 0) => ({ model, tier, input: 0, w5: 0, w1h: 0, read: 0, out: 0, ...f });
        eq([w(one(OPUS, { input: M1 })), w(one(OPUS, { w5: M1 })), w(one(OPUS, { w1h: M1 })), w(one(OPUS, { read: M1 })), w(one(OPUS, { out: M1 }))],
          [4, 5, 8, 0.2, 20], 'je Art der eigene Satz (neu, 5 min, 1 h, lesen, Ausgabe)');
        eq(w(one(OPUS, { input: 2 * M1, w5: M1, read: 10 * M1, out: M1 / 2 })), 8 + 5 + 2 + 10, 'Summe der Arten');
        const all = { input: M1, w5: M1, w1h: M1, read: M1, out: M1 };
        eq(w(one(HAIKU, all)), 0.935, 'Haiku Stufe 0');
        eq(w(one(HAIKU, all, 1)), 4.675, 'Haiku über 100 000 Token: Stufe 1 mit eigenen Sätzen');
        eq(w(one(OPUS, all, 1)), 37.2, 'Stufe 1 ohne eigene Sätze: die normalen');
        eq(weightOf(one(NEU, all), normalizeStats(msg()).weights), null, 'unbekanntes Modell: null, nie geraten');
        eq(r3(weightOf(one(OPUS, { out: M1 }), WEIGHTS)), 20, 'auch mit den Gewichten roh aus der Nachricht');
        eq(weightOf(one('', all), WEIGHTS), null, 'ohne Modell');
        eq(weightOf(one(OPUS, all), { date: null, models: { [OPUS]: { name: 'X', in: 'viel', w5: 1, w1h: 1, read: 1, out: 1 } } }), null, 'kaputte Sätze: unbekannt');
        """);

    [Fact]   // kein Anteil (auch nicht der Bezug) zählt ein unbekanntes Modell; sichtbar bleibt es
    public void unbekanntes_Modell_in_keinem_Anteil_aber_gezaehlt() => Check("""
        const state = normalizeStats(msg({
          usage: [
            u(0, T, 'all', 'main', OPUS, 10, { input: M1, read: M1 }),            // 4 + 0,2 = 4,2
            u(0, T, 'all', 'agent', NEU, 150, { input: 3 * M1, read: 9 * M1 }),   // unbekannt
            u(0, T, 'effort', 'high', OPUS, 10, { input: M1, read: M1 }),
            u(0, T, 'effort', 'high', NEU, 150, { input: 3 * M1, read: 9 * M1 }),
            u(0, T, 'agent', 'Explore', NEU, 150, { input: 3 * M1, read: 9 * M1 }),
          ],
        }));
        const v = view(state, 'all');
        eq(r3(v.overview.total), 4.2, 'Bezug nur aus bekannten Gewichten');
        eq(v.overview.unknown, { answers: 150, ids: [NEU] }, 'Zahl und Kennung der Antworten mit Gewicht unbekannt');
        eq([v.overview.answers, v.overview.agentAnswers], [160, 150], 'Antworten: alle gezählten');
        eq(v.overview.tokens, { input: M1, write: 0, read: M1, out: 0, total: 2 * M1 }, 'Token nach Art ohne das unbekannte Modell');
        eq(v.overview.kinds.map(k => [k.key, r3(k.tokenShare), r3(k.useShare)]),
          [['input', 50, r3(400 / 4.2)], ['write', 0, 0], ['read', 50, r3(20 / 4.2)], ['out', 0, 0]], 'Anteile an Token und Verbrauch ohne das unbekannte');
        eq(v.overview.cache, 50, 'Aus dem Cache ohne das unbekannte');
        const models = v.models.rows;
        eq(models.map(m => [m.key, m.name, m.known, r3(m.share), m.answers, r3(m.answerShare)]),
          [[OPUS, 'Opus 5.5', true, 100, 10, 100], [NEU, NEU, false, null, 150, null]], 'Zeile „Gewicht unbekannt“ mit Kennung, ohne Anteil, am Ende');
        eq([models[1].tokens.total, models[1].cache], [12 * M1, 75], 'Token und „Aus dem Cache“ des unbekannten sind gezählt');
        const project = v.projects.rows[0];
        eq([project.key, r3(project.share), project.partial, project.tokens.total], ['p:' + AK, 100, true, 14 * M1], 'Projekt: teils Gewicht unbekannt, rohe Token mit allen');
        eq(v.agents.rows.map(a => [a.key, a.share, a.partial]), [['Explore', null, false]], 'Agent nur mit unbekanntem Modell: kein Anteil');
        eq(v.agents.share, 0, 'Agenten zusammen ohne das unbekannte');
        eq(v.pair.rows.map(r => [r.key, r.known, r.cells.map(c => [c.key, r3(c.share), c.answers])]),
          [[OPUS, true, [['high', 100, 10]]], [NEU, false, [['high', null, 150]]]], 'Kreuztabelle: beim unbekannten nur die Zahl der Antworten');
        """);

    // ---------- Umfang und Zeitraum ----------

    [Fact]   // 4.2, Schwerpunkt 5: Alle, Projekt, Sitzung, Nebeneinander (mit beendeter Spalte), angehängtes Cockpit ohne Kennung
    public void Umfang_Alle_Projekt_Sitzung_Nebeneinander_angehaengt() => Check("""
        const state = normalizeStats(msg({
          usage: [
            u(0, T, 'all', 'main', OPUS, 2, { input: M1 }),       // 4
            u(1, T, 'all', 'main', OPUS, 1, { out: M1 }),         // 20
            u(2, T, 'all', 'main', OPUS, 1, { input: 2 * M1 }),   // 8
            u(3, T, 'all', 'main', OPUS, 1, { input: M1 }),       // 4
            u(4, T, 'all', 'main', OPUS, 1, { input: M1 }),       // 4
          ],
        }));
        eq(statsScope('p:' + AK, { sessions: rows, projects }), { kind: 'folder', folders: [AK], sessionIds: [], name: 'Alpha', path: A, title: null, count: 1 },
          'statsScope ist der Umfang der Artefakte');
        const all = view(state, 'all');
        eq([all.overview.kind, r3(all.overview.total), all.overview.projects, all.sessions], ['all', 40, 4, null], '„Alle Projekte“');
        eq(keys(all.projects.rows), ['p:' + AK, 'p:d:\\beta', 'p:' + DK, null], 'Projekte nach Anteil; Unterordner und „ohne Ordner“ eigene Zeilen');
        eq(all.projects.rows.map(p => [p.name, r3(p.share), p.sessions]), [['Alpha', 60, 2], ['Beta', 20, 1], ['docs', 10, 1], ['Ordner unbekannt', 10, 1]], 'Namen aus dem Band');
        eq(all.projects.rows[1].missing, true, 'Ordner fehlt (Band)');
        eq(all.sections, ['overview', 'hints', 'projects', 'models', 'agents', 'skills', 'tools', 'mcp', 'files'], 'Abschnitte bei „Alle“');
        const folder = view(state, 'p:' + AK);
        eq([folder.overview.kind, r3(folder.overview.total), r3(folder.overview.wholeShare), folder.projects], ['folder', 24, 60, null], 'Projekt');
        eq(folder.sessions.rows.map(s => [s.key, s.name, s.known, r3(s.share)]),
          [['s:' + G(2), 'Sitzung 3d8b2e4a', false, r3(20 / 24 * 100)], ['s:' + G(1), 'Gestaltung', true, r3(4 / 24 * 100)]],
          'Sitzungen des Projekts; unbekannte Sitzung als Kurzkennung');
        eq(folder.sections, ['overview', 'hints', 'sessions', 'models', 'agents', 'skills', 'tools', 'mcp', 'files'], 'Abschnitte beim Projekt');
        const session = view(state, 's:' + G(1));
        eq([session.overview.kind, r3(session.overview.total), r3(session.overview.projectShare), r3(session.overview.wholeShare), session.sessions],
          ['session', 4, r3(4 / 24 * 100), 10, null], 'Sitzung: Anteil am Projekt und am Ganzen');
        eq(session.sections, ['overview', 'models', 'agents', 'skills', 'tools', 'mcp', 'files'], 'Abschnitte bei einer Sitzung');
        eq(r3(view(state, 's:' + G(1).toUpperCase()).overview.total), 4, 'Kennung ohne Groß/Klein');
        const side = view(state, 'side', { frame: { maxColumns: 3, columns: [G(1), G(3), 'pid:4711'] } });
        eq([side.overview.kind, r3(side.overview.total), r3(side.overview.wholeShare)], ['side', 12, 30], 'Nebeneinander: die Sitzungen der Spalten');
        eq(side.sessions.rows.map(s => [s.key, s.project.name]), [['s:' + G(3), 'Beta'], ['s:' + G(1), 'Alpha']], 'mit Projekt; beendete Spalte zählt, pid nicht');
        const attached = view(state, 's:pid:4711');
        eq([attached.overview.kind, attached.overview.total, attached.empty.kind, attached.empty.action],
          ['attached', 0, 'attached', { id: 'all-projects', label: 'Alle Projekte zeigen' }], 'angehängtes Cockpit: keine Antworten');
        eq(view(state, 'unknown').overview.total, 0, '„Ordner unbekannt“ im Band: kein Umfang');
        """);

    [Fact]   // Projekt = Ordner gleich (ohne Groß/Klein, ohne Schlusstrenner), ohne Unterordner; der Unterordner ist ein Projekt
    public void Projekt_genau_sein_Ordner_ohne_Unterordner() => Check("""
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 1, { input: M1 }), u(1, T, 'all', 'main', OPUS, 1, { input: M1 }), u(3, T, 'all', 'main', OPUS, 3, { out: M1 })],
        }));
        const alpha = view(state, 'p:' + AK);
        eq(keys(alpha.sessions.rows).sort(), ['s:' + G(1), 's:' + G(2)].sort(), 'Alpha: beide Schreibweisen, nicht der Unterordner');
        eq([r3(alpha.overview.total), alpha.overview.answers], [8, 2], 'Summen ohne Unterordner');
        const docs = view(state, 'p:' + DK);
        eq([keys(docs.sessions.rows), r3(docs.overview.total)], [['s:' + G(4)], 20], 'Unterordner als eigenes Projekt');
        eq(keys(view(state, 'all').projects.rows), ['p:' + DK, 'p:' + AK], 'in „Alle“ eigene Zeilen');
        """);

    [Fact]   // Tage der Ortszeit, Mitternacht, Zeitumstellung (25.10. und 29.03.), day null nur in „Alle“
    public void Zeitraum_heute_7_30_alle_und_day_null_nur_in_alle() => Check("""
        const days = ['2026-11-23', '2026-11-17', '2026-11-16', '2026-10-25', '2026-10-24', null];
        const state = normalizeStats(msg({ usage: days.map((d, i) => u(0, d, 'all', 'main', OPUS, 10 ** i, { input: M1 })) }));
        const answers = (period, now = NOW) => view(state, 'all', { period, now }).overview.answers;
        eq([answers('today'), answers('7d'), answers('30d'), answers('all')], [1, 11, 1111, 111111], 'heute | 7 | 30 Tage | alle (Grenzen 6 und 29 Tage davor)');
        eq(answers('30d'), 1111, '30 Tage über die Zeitumstellung am 25.10.: ab dem 25.10.');
        eq(answers('unbekannt'), 111111, 'unbekannter Zeitraum wie „Alle“');
        const midnight = Date.UTC(2026, 10, 23, 23, 30);   // Dienstag, 24.11., 00:30 in Berlin
        eq(answers('today', midnight), 0, 'nach Mitternacht Ortszeit ist der 23.11. nicht mehr heute');
        eq(answers('7d', midnight), 1, 'und die 7 Tage beginnen am 18.11.');
        const spring = normalizeStats(msg({ usage: ['2026-03-30', '2026-03-24', '2026-03-23'].map((d, i) => u(0, d, 'all', 'main', OPUS, 10 ** i, { input: M1 })) }));
        const springNow = Date.UTC(2026, 2, 30, 6, 0);     // Montag, 30.03., 08:00 Sommerzeit (Umstellung am 29.03.)
        eq(view(spring, 'all', { period: '7d', now: springNow }).overview.answers, 11, '7 Tage über die Umstellung: 24.03. drin, 23.03. nicht');
        eq(view(spring, 'all', { period: 'today', now: springNow }).overview.answers, 1, 'heute in Sommerzeit');
        const old = normalizeStats(msg({ usage: [u(0, null, 'all', 'main', OPUS, 5, { input: M1 })] }));
        eq([view(old, 'all', { period: '30d' }).overview.answers, view(old, 'all', { period: 'all' }).overview.answers], [0, 5], 'day null nur in „Alle“');
        """);

    // ---------- Kennzahlen ----------

    [Fact]   // 4.7, Rechenregel: Aus dem Cache = Lesen ÷ (Eingabe + Schreiben 5 min + 1 h + Lesen), genau aus rohen Token
    public void Aus_dem_Cache_genau() => Check("""
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 1, { input: 100, w5: 200, w1h: 100, read: 600, out: 5000 }), u(2, T, 'all', 'main', OPUS, 1, { input: 300 })],
        }));
        eq(view(state, 's:' + G(1)).overview.cache, 60, 'Ausgabe zählt nicht mit');
        eq(view(state, 'all').overview.cache, 600 / 1300 * 100, 'über die Auswahl');
        eq(view(state, 'all').projects.rows.map(p => p.cache), [60, 0], 'je Zeile');
        const none = normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: 500 })] }));
        eq(view(none, 'all').overview.cache, null, 'nichts eingelesen: unbekannt');
        """);

    [Fact]   // Anteil = Grundlast × Anfragen ÷ Summe; Projekt und Alle: Mittel nach Anfragen, Ø und höchstens
    public void Grundlast_Anteil_je_Sitzung_und_Mittel_nach_Anfragen() => Check("""
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 4, { input: M1 }), u(1, T, 'all', 'main', OPUS, 1, { input: M1 }), u(2, T, 'all', 'main', OPUS, 1, { input: M1 })],
          context: [[0, T, 4, 200000, 90000], [1, T, 1, 100000, 100000], [2, T, 2, 10000, 6000]],
        }));
        const s1 = view(state, 's:' + G(1)).overview.baseline;
        eq([s1.value, s1.share, s1.contextMax, s1.window, s1.contextPercent], [20000, 40, 90000, 1000000, 9], 'Sitzung: 20 000 × 4 ÷ 200 000; Fenster aus dem Katalog');
        const alpha = view(state, 'p:' + AK);
        eq([alpha.overview.baseline.share, alpha.overview.baseline.avg, alpha.overview.baseline.max], [(40 * 4 + 30 * 1) / 5, 25000, 30000],
          'Projekt: Mittel nach Anfragen, Ø und höchstens');
        eq(alpha.sessions.rows.map(s => [s.key, s.baseline, s.baselineShare, s.contextMax]),
          [['s:' + G(1), 20000, 40, 90000], ['s:' + G(2), 30000, 30, 100000]], 'je Sitzung');
        const beta = view(state, 's:' + G(3)).overview.baseline;
        eq(beta.share, 100, 'höchstens 100 % (Grundlast × Anfragen über der Summe)');
        const project = view(state, 'all').projects.rows.find(p => p.key === 'p:' + AK);
        eq([project.baseline.avg, project.baseline.max, project.baseline.share, project.contextMax], [25000, 30000, 38, 100000], 'Zeile „Projekte“');
        """);

    [Fact]   // die Grundlast gehört zum Tag der ersten Antwort und gilt in jedem Zeitraum, in dem die Sitzung erscheint
    public void Grundlast_einer_Sitzung_ueber_mehrere_Tage_in_jedem_Zeitraum() => Check("""
        const state = normalizeStats(msg({
          sessions: [{ id: G(1), cwd: A, baseline: 20000, baselineDay: '2026-11-10', last: '2026-11-23T11:00:00.000Z' }],
          usage: [u(0, '2026-11-10', 'all', 'main', OPUS, 1, { input: M1 }), u(0, T, 'all', 'main', OPUS, 3, { input: M1 }), u(0, null, 'all', 'main', OPUS, 2, { input: M1 })],
          context: [[0, '2026-11-10', 1, 20000, 20000], [0, T, 3, 150000, 60000], [0, null, 2, 50000, 30000]],
        }));
        const b = period => { const x = view(state, 's:' + G(1), { period }).overview.baseline; return [x.value, r3(x.share), x.contextMax]; };
        eq(b('today'), [20000, 40, 60000], 'heute: der Tag der Grundlast liegt außerhalb, sie gilt trotzdem');
        eq(b('30d'), [20000, r3(20000 * 4 / 170000 * 100), 60000], '30 Tage');
        eq(b('all'), [20000, r3(20000 * 6 / 220000 * 100), 60000], 'alle, auch mit den zusammengefassten Tagen');
        eq(b('7d'), [20000, 40, 60000], '7 Tage: nur heute');
        eq(view(state, 'all', { period: 'today' }).projects.rows[0].baseline.avg, 20000, 'auch im Projekt');
        """);

    // ---------- Listen ----------

    [Fact]   // Zeilen in der Folge der Modelle, Spalten aus dem Katalog je Modell, unbekannte Stufen danach, „ohne Angabe“ zuletzt
    public void Kreuztabelle_Folge_aus_dem_Katalog_unbekannte_Stufen_danach_ohne_Angabe_zuletzt() => Check("""
        const e = (model, key, answers, t) => u(0, T, 'effort', key, model, answers, t);
        const state = normalizeStats(msg({
          usage: [
            u(0, T, 'all', 'main', OPUS, 9, { out: 4 * M1 }), u(0, T, 'all', 'main', HAIKU, 2, { out: 2 * M1 }), u(0, T, 'all', 'main', NEU, 5, { out: M1 }),
            e(OPUS, 'max', 2, { out: M1 }), e(OPUS, '', 3, { out: M1 }), e(OPUS, 'turbo', 1, { out: M1 }), e(OPUS, 'high', 3, { out: M1 }),
            e(HAIKU, 'low', 2, { out: 2 * M1 }), e(NEU, 'high', 4, { out: M1 }), e(NEU, 'alpha', 1, {}),
          ],
        }));
        const pair = view(state, 'all').pair;
        eq(pair.columns.map(c => [c.key, c.name]), [['low', 'low'], ['high', 'high'], ['max', 'max'], ['alpha', 'alpha'], ['turbo', 'turbo'], ['', 'ohne Angabe']],
          'Katalog (Opus, dann Haiku über das Datum der Kennung), unbekannte nach Name, „ohne Angabe“ zuletzt; nie eine feste Liste');
        eq(pair.rows.map(r => r.key), [OPUS, HAIKU, NEU], 'Zeilen in der Folge von „Modelle“');
        const total = 80 + 1;
        eq(pair.rows[0].cells.map(c => [c.key, c.empty, r3(c.share)]),
          [['low', true, null], ['high', false, r3(20 / total * 100)], ['max', false, r3(20 / total * 100)], ['alpha', true, null], ['turbo', false, r3(20 / total * 100)],
            ['', false, r3(20 / total * 100)]], 'Zellen: Anteil am Verbrauch, leer ohne Antworten');
        eq([r3(pair.rows[0].share), pair.rows[2].known, pair.rows[2].answers, pair.rows[2].cells[1].answers], [r3(80 / total * 100), false, 5, 4],
          'Zusammen; unbekanntes Modell mit der Zahl der Antworten');
        const plain = view(normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })] })), 'all').pair;
        eq([plain.columns, plain.rows.map(r => [r.key, r.share, r.cells])], [[], [[OPUS, 100, []]]], 'ohne Effort-Zeilen keine Spalten');
        """);

    [Fact]   // Agenten genau nach Art, mit Läufen; „Agenten zusammen“ als Anteil am Verbrauch
    public void Agenten_genau_mit_Laeufen_und_Anteil_zusammen() => Check("""
        const state = normalizeStats(msg({
          usage: [
            u(0, T, 'all', 'main', OPUS, 5, { input: 3 * M1 }),      // 12
            u(0, T, 'all', 'agent', OPUS, 7, { input: 2 * M1 }),     // 8
            u(0, T, 'agent', 'Explore', OPUS, 4, { input: M1 }),     // 4
            u(0, T, 'agent', '', OPUS, 3, { input: M1 }),            // 4
            u(2, T, 'agent', 'code-reviewer', NEU, 2, { input: 5 * M1 }),
          ],
          runs: [[0, T, 'Explore', 2], [0, T, '', 1], [2, T, 'code-reviewer', 1], [0, null, 'Explore', 5]],
        }));
        const v = view(state, 'all', { period: '30d' });
        eq(v.agents.rows.map(a => [a.key, a.name, r3(a.share), a.runs, a.answers]),
          [['', 'Agent ohne Art', 20, 1, 3], ['Explore', 'Explore', 20, 2, 4], ['code-reviewer', 'code-reviewer', null, 1, 2]],
          'Gleichstand nach Name, ohne Gewicht ans Ende; Läufe im Zeitraum');
        eq([r3(v.agents.share), v.agents.runs], [40, 4], 'Agenten zusammen: 8 von 20');
        eq(view(state, 'all').agents.rows.find(a => a.key === 'Explore').runs, 7, 'in „Alle“ mit den zusammengefassten Tagen');
        eq(view(state, 's:' + G(1)).agents.rows.map(a => a.key), ['', 'Explore'], 'nur der Umfang');
        eq(view(normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })] })), 'all').agents, { rows: [], share: 0, runs: 0 }, 'ohne Agenten');
        """);

    [Fact]   // geschätzte Listen haben ihren eigenen Anteil (an der Summe der Liste), nie einen am Verbrauch
    public void Geschaetzte_Listen_eigener_Anteil_nie_am_Verbrauch() => Check("""
        const t = (s, kind, key, calls, est, f = {}) => [s, T, kind, key, f.agent ?? 0, calls, est, f.images ?? 0, f.byUser ?? 0];
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })],
          tools: [t(0, 'tool', 'Read', 3, 300), t(0, 'tool', 'Bash', 1, 100, { agent: 1 }), t(0, 'skill', 'review', 2, 900, { byUser: 1 }),
            t(0, 'skill', 'pdf', 1, 50), t(0, 'skill', 'pdf', 3, 150, { byUser: 1 }), t(0, 'file', 'src/a.cs', 3, 300)],
        }));
        const v = view(state, 'all');
        eq(v.tools.rows.map(r => [r.key, r.calls, r.est, r.perCall, r.share]), [['Read', 3, 300, 100, 75], ['Bash', 1, 100, 100, 25]], 'Werkzeuge: Anteil an 400');
        eq([v.tools.est, 'weight' in v.tools.rows[0], 'weight' in v.tools], [400, false, false], 'kein Gewicht, kein Bezug zum Verbrauch');
        eq(v.skills.rows.map(r => [r.key, r.name, r.calls, r.userCalls, r.onlyUser, r3(r.share)]),
          [['review', '/review', 2, 2, true, r3(900 / 1100 * 100)], ['pdf', 'pdf', 4, 3, false, r3(200 / 1100 * 100)]], 'Skills: „/‹Name›“ nur von dir, sonst gemischt');
        eq(v.files.rows.map(r => [r.key.split('\u0000')[1], r.calls, r.share]), [['src/a.cs', 3, 100]], 'Dateien: eigene Liste, eigener Anteil');
        const s3 = view(state, 's:' + G(3));
        eq([s3.tools.rows, s3.tools.est], [[], 0], 'außerhalb des Umfangs nichts');
        """);

    [Fact]   // MCP-Server aus „‹server›/‹werkzeug›“ (Server bis zum letzten „/“), aufklappbar; Anteil der Werkzeuge an allen MCP-Ergebnissen
    public void MCP_Server_mit_Werkzeugen() => Check("""
        const t = (key, calls, est) => [0, T, 'mcp', key, 0, calls, est, 0, 0];
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })],
          tools: [t('context7/resolve', 2, 100), t('context7/docs', 1, 300), t('github/search', 3, 600), t('claude_ai_Claude_Docs/batch', 1, 0), t('nackt', 1, 0)],
        }));
        const mcp = view(state, 'all').mcp;
        eq(mcp.rows.map(r => [r.key, r.calls, r.est, r.share, r.tools]),
          [['github', 3, 600, 60, 1], ['context7', 3, 400, 40, 2], ['claude_ai_Claude_Docs', 1, 0, 0, 1], ['nackt', 1, 0, 0, 1]], 'Server nach Anteil, Gleichstand nach Name');
        eq(mcp.rows[1].children.map(c => [c.key, c.name, c.calls, c.est, c.perCall, c.share]),
          [['context7/docs', 'docs', 1, 300, 300, 30], ['context7/resolve', 'resolve', 2, 100, 50, 10]], 'Werkzeuge bezogen auf alle MCP-Ergebnisse');
        eq(mcp.rows[3].children.map(c => c.name), ['nackt'], 'ohne Trenner: Server und Werkzeug gleich');
        eq(mcp.est, 1000, 'Summe der Liste');
        """);

    [Fact]   // Dateien relativ zum Projekt; Spalte „Projekt“ in „Alle“ und bei Nebeneinander mit mehreren Projekten
    public void Dateien_mit_Projekt_nur_bei_mehreren_Projekten() => Check("""
        const t = (s, key, calls, est) => [s, T, 'file', key, 0, calls, est, 0, 0];
        const state = normalizeStats(msg({
          usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 }), u(2, T, 'all', 'main', OPUS, 1, { out: M1 })],
          tools: [t(0, 'src/a.cs', 2, 400), t(1, 'src/a.cs', 1, 200), t(2, 'src/a.cs', 1, 100), t(0, 'D:\\Andere\\x.md', 1, 300)],
        }));
        const all = view(state, 'all').files;
        eq(all.withProject, true, '„Alle“: mit Projekt');
        eq(all.rows.map(r => [r.name, r.dir, r.path, r.project.name, r.calls, r.est]),
          [['a.cs', 'src', 'src/a.cs', 'Alpha', 3, 600], ['x.md', 'D:\\Andere', 'D:\\Andere\\x.md', 'Alpha', 1, 300], ['a.cs', 'src', 'src/a.cs', 'Beta', 1, 100]],
          'je Projekt und Pfad; Name, Ordner, voller Pfad');
        eq(all.rows[0].project.key, 'p:' + AK, 'Projekt mit Schlüssel');
        eq(view(state, 'p:' + AK).files.withProject, false, 'Projekt: ohne Spalte');
        eq(view(state, 'side', { frame: { columns: [G(1), G(2)] } }).files.withProject, false, 'Nebeneinander in einem Projekt');
        eq(view(state, 'side', { frame: { columns: [G(1), G(3)] } }).files.withProject, true, 'Nebeneinander über zwei Projekte');
        """);

    [Fact]   // Bilder zählen nur als Aufruf, ohne Token; Anteil 0, Vermerk für den Untertitel
    public void Bild_ohne_Token_Anteil_0() => Check("""
        const t = (key, calls, est, images) => [0, T, 'file', key, 0, calls, est, images, 0];
        const state = normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })], tools: [t('bild.png', 2, 0, 2), t('notiz.md', 1, 120, 0)] }));
        const files = view(state, 'all').files;
        eq(files.rows.map(r => [r.name, r.image, r.est, r.perCall, r.share, r.calls]), [['notiz.md', false, 120, 120, 100, 1], ['bild.png', true, null, null, 0, 2]],
          'Bild: Token „–“, Anteil 0, am Ende');
        eq(files.images, true, 'Bilder in der Liste (Satz im Untertitel)');
        eq(view(normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })], tools: [t('notiz.md', 1, 120, 0)] })), 'all').files.images, false, 'ohne Bilder');
        """);

    [Fact]   // nach Anteil absteigend, Gleichstand nach Name, ohne Gewicht ans Ende nach rohen Token, noch nicht gezählte ganz ans Ende
    public void Reihenfolge_Gleichstand_ohne_Gewicht_ungezaehlt() => Check("""
        const S = [
          { id: G(1), cwd: 'C:\\P\\Beta', baseline: null, baselineDay: null, last: null },
          { id: G(2), cwd: 'C:\\P\\alpha', baseline: null, baselineDay: null, last: null },
          { id: G(3), cwd: 'C:\\P\\Gamma', baseline: null, baselineDay: null, last: null },
          { id: G(4), cwd: 'C:\\P\\Delta', baseline: null, baselineDay: null, last: null },
          { id: G(5), cwd: 'C:\\P\\Epsilon', baseline: null, baselineDay: null, last: null },
          { id: G(6), cwd: 'C:\\P\\Zeta', baseline: null, baselineDay: null, last: null },   // gezählt, ohne Antworten
        ];
        const band = [{ key: 'p:c:\\p\\zzz', cwd: 'C:\\P\\Zzz', name: 'Zzz', exists: true }, { key: 'p:c:\\p\\aaa', cwd: 'C:\\P\\Aaa', name: 'Aaa', exists: true },
          { key: 'p:c:\\p\\zeta', cwd: 'C:\\P\\Zeta', name: 'Zeta', exists: true }];
        const state = normalizeStats(msg({
          sessions: S,
          usage: [u(0, T, 'all', 'main', OPUS, 1, { input: 2.5 * M1 }), u(1, T, 'all', 'main', OPUS, 1, { input: 2.5 * M1 }), u(2, T, 'all', 'main', OPUS, 1, { input: 5 * M1 }),
            u(3, T, 'all', 'main', NEU, 1, { input: 500 }), u(4, T, 'all', 'main', NEU, 1, { input: 900 })],
        }));
        const order = (firstPass, f = {}) => statsView(state, statsScope('all', {}), { now: NOW, projects: band, firstPass, ...f }).projects;
        eq(order(false).rows.map(p => p.name), ['Gamma', 'alpha', 'Beta', 'Epsilon', 'Delta'], 'Anteil, Name (ohne Groß/Klein), ohne Gewicht nach Token');
        const first = order(true);
        eq(first.rows.map(p => [p.name, p.pending]), [['Gamma', false], ['alpha', false], ['Beta', false], ['Epsilon', false], ['Delta', false], ['Aaa', true], ['Zzz', true]],
          'beim ersten Zählen die nicht gezählten Projekte des Bands ganz am Ende; gezählte ohne Antworten nicht');
        eq([first.pending, first.rows[5].share, first.rows[5].key], [2, null, 'p:c:\\p\\aaa'], 'Zahl der nicht gezählten');
        eq(order(false).pending, 0, 'nach dem ersten Zählen keine');
        eq(normalizeStats(msg({ sessions: S, firstPass: true })).firstPass, true, 'firstPass aus der Nachricht');
        eq(statsView(normalizeStats(msg({ sessions: S, firstPass: true, usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 })] })), statsScope('all', {}),
          { now: NOW, projects: band }).projects.pending, 2, 'ohne firstPass im Aufruf gilt der Stand der Nachricht');
        // „Projekte ausblenden“, Abnahme 6: ein ausgeblendetes Projekt zählt wie vorher, eines ohne jede andere Quelle kommt nicht dazu
        const veiled = [...band.map(p => ({ ...p, hidden: true })), { key: 'p:k:\\weg', cwd: 'K:\\Weg', name: 'Weg', exists: true, hidden: true, onlyHidden: true }];
        eq(order(true, { projects: veiled }), first, 'Ausgeblendetes ändert die Statistik nicht');
        """);

    // ---------- Zahlen ----------

    [Fact]   // 4.15: Kurzformen mit schmalem Abstand (U+202F) vor der Einheit, ausgeschrieben für Bildschirmleser, Tausendertrenner
    public void statTokens_alle_Stufen_aus_4_15() => Check("""
        const n = s => s.replace(/\u202F/g, '·');
        eq([812, 4100, 38000, 1200000, 212000000, 1650000000].map(x => n(statTokens(x))), ['812', '4,1·k', '38·k', '1,2·M', '212·M', '1,65·Mrd'], 'die Stufen aus 4.15');
        eq([0, 999.4, 999.6, 9949, 9950, 999499, 1000000, 99949999, 99950000, 2000000000].map(x => n(statTokens(x))),
          ['0', '999', '1·k', '9,9·k', '10·k', '999·k', '1·M', '99,9·M', '100·M', '2·Mrd'], 'erst runden, dann die Einheit; ohne „,0“ (Fenster „1 M“)');
        eq([null, undefined, NaN, -5, 'viel'].map(statTokens), ['–', '–', '–', '–', '–'], 'ungültig: Strich');
        eq([1650000000, 212000000, 38000, 4100, 812, 1000000, 1000000000, 1200000].map(statTokensSpoken),
          ['1,65 Milliarden', '212 Millionen', '38 Tausend', '4,1 Tausend', '812', '1 Million', '1 Milliarde', '1,2 Millionen'], 'ausgeschrieben');
        eq([34494, 999, 1234567, 0, 6218, 12.6].map(x => n(statInt(x))), ['34·494', '999', '1·234·567', '0', '6·218', '13'], 'ganze Zahlen mit schmalem Tausendertrenner');
        eq(statInt(null), '–', 'ohne Zahl');
        """);

    [Fact]   // 4.15, C 4.13: ab 10 % ganz, darunter eine Nachkommastelle, unter 0,1 % „< 0,1 %“, null „0 %“, schmaler Abstand vor „%“
    public void statPercent_alle_Stufen() => Check("""
        const n = s => s.replace(/\u202F/g, '·');
        eq([31, 31.4, 9.96, 10, 4.3, 4.25001, 0.1, 0.05, 0, 100, 99.6].map(x => n(statPercent(x))),
          ['31·%', '31·%', '10·%', '10·%', '4,3·%', '4,3·%', '0,1·%', '<·0,1·%', '0·%', '100·%', '100·%'], 'alle Stufen');
        eq([null, undefined, NaN, -1, 'x'].map(statPercent), ['–', '–', '–', '–', '–'], 'ungültig: Strich');
        """);

    // ---------- Sitzung und Zustände ----------

    [Fact]   // über die ganze Sitzung; Fenster des meistgenutzten Modells der Hauptsitzung; ohne Sitzung null
    public void sessionStats_Q_15_und_null_ohne_Sitzung() => Check("""
        const OPUS_D = 'claude-opus-5-5-20261101';
        const W = { date: '2026-11-24', models: { ...WEIGHTS.models, [OPUS_D]: WEIGHTS.models[OPUS] } };
        const t = (kind, calls, agent, day = T) => [0, day, kind, kind + calls, agent, calls, 10, 0, 0];
        const state = normalizeStats(msg({
          weights: W,
          usage: [u(0, T, 'all', 'main', OPUS_D, 3, { input: 100, w5: 50, w1h: 50, read: 1800, out: 10 }), u(0, null, 'all', 'main', OPUS_D, 2, { input: 1000 }),
            u(0, T, 'all', 'main', HAIKU, 4, { out: 20 }), u(0, T, 'all', 'agent', HAIKU, 9, { input: 1000 }),
            u(0, T, 'effort', 'high', OPUS_D, 3, { input: 99999 }), u(0, T, 'agent', 'Explore', HAIKU, 9, { input: 99999 })],
          context: [[0, T, 3, 6000, 2000], [0, null, 2, 7000, 7000]],
          tools: [t('tool', 10, 0), t('tool', 4, 1, null), t('mcp', 2, 0), t('skill', 1, 1), t('file', 7, 0)],
        }));
        eq(sessionStats(state, G(1)), {
          contextMax: 7000, window: 1000000, baseline: 20000, toolCalls: 17, toolCallsInAgents: 5,
          tokens: 100 + 50 + 50 + 1800 + 10 + 1000 + 20 + 1000, cacheShare: 45, model: { id: OPUS_D, name: 'Opus 5.5' },
        }, 'ganze Sitzung; Modell mit den meisten Hauptantworten (5 gegen 4, Agenten zählen nicht), Fenster über das Datum der Kennung');
        eq(sessionStats(state, G(1).toUpperCase()).toolCalls, 17, 'Kennung ohne Groß/Klein');
        eq(sessionStats(state, G(1), [{ id: 'anderes', name: 'X', window: 5, efforts: [] }]).window, null, 'eigener Katalog: Modell unbekannt');
        eq(sessionStats(state, G(9)), null, 'nicht gezählt: null');
        eq([sessionStats(null, G(1)), sessionStats(state, ''), sessionStats(state, 'pid:4711')], [null, null, null], 'ohne Stand, ohne Kennung, angehängt');
        const agentsOnly = normalizeStats(msg({ usage: [u(1, T, 'all', 'agent', NEU, 2, { input: 10, read: 30 })] }));
        eq(sessionStats(agentsOnly, G(2)), { contextMax: null, window: null, baseline: 30000, toolCalls: 0, toolCallsInAgents: 0, tokens: 40, cacheShare: 75, model: null },
          'ohne Hauptantworten: kein Modell, kein Fenster');
        eq(sessionStats(agentsOnly, G(4)), { contextMax: null, window: null, baseline: null, toolCalls: 0, toolCallsInAgents: 0, tokens: 0, cacheShare: null, model: null },
          'gezählt ohne Antworten: Nullen statt null');
        """);

    [Fact]   // 4.14: lädt, angehängt, gescheitert ohne Stand, noch nichts gezählt,
             // Projekt bzw. Sitzung noch nicht gezählt, keine Antworten überhaupt, Auswahl ohne Antworten, Zeitraum ohne Antworten
    public void empty_alle_Faelle_aus_4_14() => Check("""
        const ev = (state, key, f = {}) => view(state, key, f).empty;
        const brief = e => (e === null ? null : [e.kind, e.place, e.title, e.text]);
        eq(brief(ev(null, 'all')), ['loading', 'loading', 'Statistik wird gelesen …', null], 'vor der ersten Übersicht');
        eq(brief(ev(normalizeStats(msg({ sessions: [], failed: true })), 'all')), ['loading', 'loading', 'Statistik wird gelesen …', null], 'gescheitert ohne Stand');
        const before = normalizeStats({ type: 'central-stats', failed: false, rebuilt: false, firstPass: true, archive: false, recentFrom: '2026-10-14',
          weights: { date: '2026-11-24', models: {} }, catalog: [], sessions: [], usage: [], context: [], tools: [], runs: [] });
        eq(brief(ev(before, 'all')), ['notCounted', 'body', 'Noch nichts gezählt', 'Die Statistik zählt gerade; die Zeile oben zeigt, wie weit sie ist.'],
          'leere Übersicht vor dem ersten Zählen');
        eq(brief(ev(before, 'p:' + AK)), ['notCounted', 'body', 'Dieses Projekt ist noch nicht gezählt', 'Es kommt beim Zählen gleich dran; die Zeile oben zeigt, wie weit es ist.'], 'Projekt');
        eq(brief(ev(before, 's:' + G(1))), ['notCounted', 'body', 'Diese Sitzung ist noch nicht gezählt',
          'Die Statistik zählt sie, sobald dieser Bereich offen und die Zentrale aktiv ist – dann steht sie hier.'], 'Sitzung');
        const attached = ev(before, 's:pid:4711');
        eq([attached.kind, attached.place, attached.icon, attached.title, attached.text], ['attached', 'wide', '\uE71B', 'Keine Sitzungskennung',
          'Ein angehängtes Cockpit meldet keine Kennung – ihm lassen sich keine Antworten zuordnen.'], 'angehängt vor allem anderen');
        const done = normalizeStats(msg({ usage: [] }));
        const nothing = ev(done, 'p:' + AK);
        eq([nothing.kind, nothing.place, nothing.icon, nothing.title, nothing.action], ['nothing', 'wide', '\uE9D2', 'Noch keine Antworten', null], 'fertig gezählt, gar keine Antworten');
        const old = normalizeStats(msg({ usage: [u(0, null, 'all', 'main', OPUS, 2, { input: M1 }), u(2, T, 'all', 'main', OPUS, 1, { input: M1 })] }));
        const period = ev(old, 'p:' + AK, { period: '30d' });
        eq([period.kind, period.place, period.title, period.text, period.action, period.status], ['period', 'body', 'Keine Antworten in diesem Zeitraum',
          'In der Auswahl hat Claude in 30 Tagen nicht geantwortet.', { id: 'period-all', label: 'Zeitraum: Alle' }, true], 'Zeitraum ohne Antworten');
        eq(ev(old, 'p:' + AK, { period: 'today' }).text, 'In der Auswahl hat Claude heute nicht geantwortet.', 'heute');
        eq(ev(old, 'p:' + AK), null, '„Alle“ mit den alten Tagen: Inhalt');
        eq(brief(ev(old, 'p:' + DK)), ['scope', 'body', 'Keine Antworten in dieser Auswahl', 'Für diese Auswahl gibt es in Claudes Protokollen keine gezählten Antworten.'],
          'gezählt, aber ohne Antworten');
        eq(ev(old, 'p:e:\\neu').kind, 'notCounted', 'Projekt ohne gezählte Sitzung, auch nach dem ersten Zählen');
        eq(ev(old, 's:' + G(9)).kind, 'notCounted', 'Sitzung nicht in stats.db');
        eq(ev(old, 'side', { frame: { columns: [G(8), G(9)] } }).kind, 'scope', 'Nebeneinander ohne gezählte Sitzung');
        eq(ev(old, 'unknown').kind, 'scope', '„Ordner unbekannt“');
        eq(ev(old, 'all', { period: '30d' }), null, 'Alle mit einer Antwort heute: Inhalt');
        eq(view(old, 'all', { firstPass: true }).firstPass, true, 'firstPass aus dem Aufruf (central-stats-reading)');
        """);

    // ---------- Texte, Symbole, Prüfung der Nachricht ----------

    [Fact]   // Wortlaut mit Zahlen, Quellenzeile mit Datum der Tabelle, Faktoren aus der Tabelle, Codepunkte
    public void Texte_Quellenzeile_Faktoren_und_Symbole() => Check("""
        eq(STATS_TEXTS.source({ date: '2026-11-24', archive: true, period: '30d' }),
          'Aus Claudes Protokollen auf diesem Rechner und den Kopien im Agenten-Archiv, nur gelesen; gewichtet nach der Preisliste der Modelle vom 24.11.2026.', 'mit Archiv');
        eq(STATS_TEXTS.source({ date: '2026-11-24', archive: false, period: 'all' }),
          'Aus Claudes Protokollen auf diesem Rechner, nur gelesen; gewichtet nach der Preisliste der Modelle vom 24.11.2026. '
          + 'Ohne Agenten-Archiv fehlen Sitzungen, deren Protokoll Claude schon entfernt hat – „Alle“ ist darum unvollständig.', 'ohne Archiv, „Alle“');
        eq(STATS_TEXTS.source({ date: '2026-11-24', archive: false, period: '7d' }).endsWith('schon entfernt hat.'), true, 'ohne Archiv, 7 Tage');
        eq(STATS_TEXTS.overviewSub('30d', true), 'Verbrauch der Auswahl in 30 Tagen; alle Anteile beziehen sich darauf (ohne die Antworten mit Gewicht unbekannt).', 'Untertitel');
        eq([STATS_TEXTS.overviewSub('today', false), STATS_TEXTS.overviewSub('all', false)],
          ['Verbrauch der Auswahl heute; alle Anteile beziehen sich darauf.', 'Verbrauch der Auswahl insgesamt; alle Anteile beziehen sich darauf.'], 'Zeitraum im Satz');
        eq([STATS_TEXTS.periodChip('today'), STATS_TEXTS.periodChip('7d'), STATS_TEXTS.periodChip('30d'), STATS_TEXTS.periodChip('all')], ['Heute', '7 Tage', '30 Tage', 'Alle Tage'], 'Chips');
        eq(STATS_TEXTS.readingAll(12, 44, 27), 'Zählt nach … 12 von 44 Projekten, 27\u202F%', 'Zählzeile');
        eq([STATS_TEXTS.unknownTitle(150), STATS_TEXTS.unknownTitle(1)], ['150 Antworten mit Gewicht unbekannt', '1 Antwort mit Gewicht unbekannt'], 'Kasten');
        eq(STATS_TEXTS.band(3, 44), 'Statistik: 3 von 44 Projekten gezählt – sie zählt weiter, sobald die Zentrale aktiv ist.', 'Zeile im Band');
        const how = view(normalizeStats(msg({ usage: [u(0, T, 'all', 'main', OPUS, 1, { out: M1 }), u(0, T, 'all', 'main', HAIKU, 1, { out: M1 })] })), 'all').how;
        eq(how.date, '24.11.2026', 'Datum der Tabelle');
        eq(STATS_TEXTS.howFacts(how)[1], ['Anteil', 'Token je Art mal Gewicht: neue Eingabe 1, Cache schreiben 1,25 (für eine Stunde 2), Cache lesen 0,05 bis 0,1, Ausgabe 5 '
          + '– mal dem Grundpreis des Modells (Opus 5.5 1, Haiku 5.5 0,025). Preisliste der Modelle vom 24.11.2026.'], 'Faktoren und Grundpreise aus der Tabelle, ohne Dollar');
        eq(STATS_TEXTS.howFacts(how).map(f => f[0]), ['Gezählt', 'Anteil', 'Geschätzt (≈)', 'Grundlast', 'Kontext höchstens', 'Zeitraum', 'Quellen'], 'Begriffe 4.13');
        eq([STATS_ICONS.area, STATS_ICONS.models, STATS_ICONS.agents, STATS_ICONS.skills, STATS_ICONS.tools, STATS_ICONS.mcp, STATS_ICONS.files, STATS_ICONS.unknown, STATS_ICONS.image],
          ['\uE9D2', '\uE950', '\uE99A', '\uEA86', '\uE90F', '\uE968', '\uE8A5', '\uE9CE', '\uE91B'], 'Codepunkte 4.16');
        """);

    [Fact]   // Vertrag central-stats: ungültige Zeilen und unbekannte Felder fallen weg, die Stellen der Sitzungen bleiben richtig
    public void normalizeStats_uebergeht_Unbekanntes() => Check("""
        const state = normalizeStats(msg({
          extra: 'egal',
          sessions: [{ id: G(1), cwd: A, baseline: 'viel', last: 5 }, null, { id: '' }, { id: G(3), cwd: 'D:\\Beta', baseline: 10000, baselineDay: 'gestern' }],
          usage: [u(3, T, 'all', 'main', OPUS, 1, { input: M1 }), u(1, T, 'all', 'main', OPUS, 1, { input: M1 }), u(9, T, 'all', 'main', OPUS, 1, {}),
            [0, T, 'quer', 'main', OPUS, 0, 1, 0, 0, 0, 0, 0], [0, T, 'all', 'main', '', 0, 1, 0, 0, 0, 0, 0], 'kaputt', [0, 'Montag', 'all', 'main', OPUS, 0, -3, 7, 0, 0, 0, 0]],
          tools: [[3, T, 'tool', 'Read', 1, 2, 40, 0, 0], [0, T, 'quer', 'X', 0, 1, 1, 0, 0], [0, T, 'tool', '', 0, 1, 1, 0, 0]],
          context: [[3, T, 1, 10, 10], [7, T, 1, 1, 1]], runs: [[3, T, 'Explore', 1], [3, T, 5, 1]],
        }));
        eq(state.sessions.map(s => [s.index, s.id, s.folder, s.baseline, s.baselineDay, s.last]),
          [[0, G(1), AK, null, null, null], [1, G(3), 'd:\\beta', 10000, null, null]], 'Sitzungen ohne Lücken, kaputte Werte als null');
        eq(state.usage.map(r => [r.s, r.day, r.answers, r.input]), [[1, T, 1, M1], [0, null, 0, 7]], 'Zeilen auf die neue Stelle; ungültiger Tag wie null, ungültige Zahl 0');
        eq([state.tools.length, state.tools[0].s, state.tools[0].agent, state.context.length, state.runs.length], [1, 1, true, 1, 1], 'übrige Felder');
        eq([state.failed, state.archive, state.recentFrom, state.weights.date, state.weights.models.size, state.catalog.length], [false, true, '2026-10-14', '2026-11-24', 2, 2], 'Kopf');
        eq(normalizeStats(null).sessions, [], 'ohne Nachricht');
        """);

    [Fact]   // ein Projekt in stats.db ohne Antworten im Zeitraum erscheint beim ersten Zählen weder als Zeile noch als
             // „noch nicht gezählt“ – ausstehend sind nur Projekte des Bands, die stats.db gar nicht kennt
    public void Projekt_ohne_Antworten_im_Zeitraum_beim_ersten_Zaehlen_weder_Zeile_noch_ausstehend() => Check("""
        const state = normalizeStats(msg({ firstPass: true,
          usage: [u(0, T, 'all', 'main', OPUS, 2, { input: M1 }), u(2, '2026-11-01', 'all', 'main', OPUS, 1, { input: M1 })] }));
        const v = view(state, 'all', { period: 'today', firstPass: true });
        eq([keys(v.projects.rows), v.projects.pending, v.projects.rows.filter(r => r.pending).map(r => r.key)],
          [['p:' + AK, 'p:e:\\neu'], 1, ['p:e:\\neu']], 'Beta (in stats.db, heute ohne Antworten) fehlt; ausstehend nur das nie gezählte „Neu“');
        eq(v.overview.projects, 1, 'Zahl der Projekte mit Antworten ohne die ausstehenden');
        """);

    // Zahlen und Texte mit ?lang=en und dem Profil en-US
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";
    private const string GermanRegionEnglishQuery = "?lang=en&dec=%2C&grp=.&dord=dmy&dsep=.&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=AM&pm=PM";
    private const string GermanWithEnglishRegionQuery = "?lang=de&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static JsModule LoadStats(string query) => JsModule.LoadWithQuery(query, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
        "central-stats-format.js", "texts/central-stats.js", "texts/central-talks.js");

    [Fact]   // Deutsch zeichengleich (U+202F, Komma, „Mrd“, „Milliarden“)
    public void Statistik_Zahlen_deutsch_zeichengleich() => LoadStats("").Check("""
        eq([statInt(34494), statPercent(0.05), statPercent(4.3), statPercent(31), statTokens(1.65e9), statTokensSpoken(2e9)],
          ['34\u202F494', '<\u202F0,1\u202F%', '4,3\u202F%', '31\u202F%', '1,65\u202FMrd', '2 Milliarden'], 'deutsche Zahlen');
        eq([statTokens(4100), statTokens(1.2e6), statTokensSpoken(38000), statTokensSpoken(1e6), STATS_TEXTS.sections.mcp], ['4,1\u202Fk', '1,2\u202FM', '38 Tausend', '1 Million', 'MCP-Server'], 'weitere Stufen');
        """);

    [Fact]   // Englisch nach dem Profil der Region; Einheit B; Prozent ohne Trenner
    public void Statistik_Zahlen_englisch() => LoadStats(EnglishQuery).Check("""
        eq([statInt(34494), statPercent(0.05), statPercent(4.3), statPercent(31), statPercent(0), statTokens(1.65e9), statTokens(812), statTokens(4100)],
          ['34,494', '<\u202F0.1%', '4.3%', '31%', '0%', '1.65\u202FB', '812', '4.1\u202Fk'], 'englische Zahlen im Profil en-US');
        eq([statTokensSpoken(1.2e6), statTokensSpoken(1e6), statTokensSpoken(2e9), statTokensSpoken(38000), statInt(null)],
          ['1.2 million', '1 million', '2 billion', '38 thousand', '–'], 'ausgeschrieben');
        """);

    [Fact]   // P-C: Englisch mit dem Profil de-DE gruppiert mit Punkt
    public void Statistik_Zahlen_englisch_mit_Profil_de_DE() => LoadStats(GermanRegionEnglishQuery).Check("""
        eq([statInt(34494), statPercent(4.3), statTokens(1.65e9)], ['34.494', '4,3%', '1,65\u202FB'], 'Profil de-DE');
        """);

    [Fact]   // Deutsch behält U+202F auch bei einer Region mit anderem Gruppentrenner
    public void Statistik_Tausender_deutsch_unabhaengig_von_Region() => LoadStats(GermanWithEnglishRegionQuery).Check("""
        eq([statInt(34494), statInt(1234567), statInt(999)], ['34\u202F494', '1\u202F234\u202F567', '999'], 'deutsche Texte, Profil en-US');
        eq(STATS_TEXTS.captionFirst('Projekte', 10, 2500), 'Projekte, die ersten 10 von 2\u202F500', 'auch in Sätzen');
        """);

    [Fact]   // Englisch ohne Zeichen und Wörter der deutschen Fassung; Zeiträume aus centralTalks
    public void Statistik_englisch_ohne_deutsche_Zeichen() => LoadStats(EnglishQuery).Check("""
        const German = /[äöüÄÖÜß„“]|\b(Statistik|Projekt|Projekte|Sitzung|Sitzungen|Zeitraum|nicht|und|Alle|Antworten|Werkzeuge|Dateien|heute|insgesamt|Tagen|Tage)\b/;
        const flat = o => Object.values(o).flatMap(v => (typeof v === 'string' ? [v] : typeof v === 'function' ? [v({ n: 2, one: false, ids: ['a', 'b'], kind: 'all', all: true, images: true, unknown: true })]
          : v && typeof v === 'object' ? flat(v) : []));
        eq(Object.values(STATS_TEXTS.sections), ['Overview', 'Hints', 'Projects', 'Sessions', 'Models and effort', 'Agents', 'Skills', 'Tools', 'MCP servers', 'Files'], 'Abschnitte');
        eq(['today', '7d', '30d', 'all'].map(STATS_TEXTS.periodIn), ['today', 'in 7 days', 'in 30 days', 'in total'], 'Zeiträume im Satz');
        eq(['today', '7d', '30d', 'all'].map(STATS_TEXTS.periodChip), ['Today', '7 days', '30 days', 'All days'], 'Zeiträume im Chip');
        eq(centralStatsTexts.texts.legend.concat(flat(centralStatsTexts)).map(t => (typeof t === 'string' ? t : JSON.stringify(t))).filter(t => German.test(t)), [], 'kein deutsches Wort im Modul');
        eq([STATS_TEXTS.sideChip(1), STATS_TEXTS.sideChip(2), STATS_TEXTS.mcpTools(1), STATS_TEXTS.mcpTools(3), STATS_TEXTS.projectsPending(1), STATS_TEXTS.projectsPending(4),
            STATS_TEXTS.band(3, 44), STATS_TEXTS.unknownTitle(1), STATS_TEXTS.showAll(250), STATS_TEXTS.readingAll(2, 5, 40)],
          ['Side by side, 1 session', 'Side by side, 2 sessions', '1 tool', '3 tools', '1 project has not been counted yet.', '4 projects have not been counted yet.',
            'Statistics: 3 of 44 projects counted – counting continues as soon as the Hub is active.', '1 answer of unknown weight', 'Show all 250', 'Counting… 2 of 5 projects, 40%'],
          'Einzahl und Mehrzahl');
        eq(STATS_TEXTS.source({ date: '11/24/2026', archive: false, period: 'all' }).includes('"All" is therefore incomplete.'), true, 'Quellenzeile ohne Archiv');
        """);
}
