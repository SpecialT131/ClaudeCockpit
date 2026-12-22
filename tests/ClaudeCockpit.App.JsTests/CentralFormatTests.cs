// CentralFormatTests.cs – Tests für central-format.js
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralFormatTests
{
    private static void Run(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-format.js").Check(Rig + body);

    /// <summary>Zeilen wie vom Host; Zeiten in Ortszeit der Engine gebaut.</summary>
    private const string Rig = """
        const L = (y, mo, d, h = 12, mi = 0) => new Date(y, mo - 1, d, h, mi).getTime();
        const at = (...a) => new Date(L(...a)).toISOString();
        const NOW = L(2026, 11, 20, 15, 5);
        const row = (id, f = {}) => ({ sessionId: id, source: 'past', open: 'notOpen', cwd: 'C:\\Projekte\\Alpha', title: 'Titel ' + id,
          state: 'ended', waitingFor: null, lastActivity: at(2026, 11, 20, 10, 0), pid: null, context: null, model: null,
          effort: null, backgroundId: null, endHint: null, attached: false, ...f });
        const ids = list => list.map(r => r.sessionId);
        const folder = (path, f = {}) => ({ path, name: path.split('\\').pop(), branch: null, lastUsed: at(2026, 11, 19, 10, 0), exists: true, ...f });

        """;

    [Fact]
    public void Zustand_mit_Wort_Klasse_und_Symbol() => Run("""
        const fs = f => { const v = formatState(row('x', f)); return [v.label, v.cls, v.icon]; };
        eq(fs({ source: 'cockpit', state: 'waiting' }), ['wartet', 'waiting', '\uEA8F'], 'wartet');
        eq(fs({ source: 'cockpit', state: 'working' }), ['läuft', 'running', '\uE895'], 'läuft mit Klasse running');
        eq(fs({ source: 'cockpit', state: 'done' }), ['fertig', 'done', '\uE930'], 'fertig');
        eq(fs({ source: 'cockpit', state: 'idle' }), ['ruhig', 'idle', '\uE708'], 'ruhig');
        eq(fs({ sessionId: 'pid:4711', source: 'cockpit', state: 'ended' }), ['beendet', 'ended', '\uE71A'], 'beendet im Cockpit');
        eq(fs({ source: 'past', state: 'ended' }), ['früher', 'past', '\uEA3A'], 'frühere Sitzung heißt „früher“');
        eq(fs({ source: 'terminal', state: 'idle' }), ['ruhig', 'idle', '\uE708'], 'Terminal ruhig');
        eq(fs({ source: 'background', state: 'waiting' }), ['wartet', 'waiting', '\uEA8F'], 'Hintergrund wartet');
        """);

    [Fact]
    public void Unbekannter_Zustand_ergibt_den_Rohtext_als_Label() => Run("""
        const fs = f => { const v = formatState(row('x', f)); return [v.label, v.cls, v.icon]; };
        eq(fs({ source: 'terminal', state: 'compacting' }), ['compacting', 'unknown', '\uE9CE'], 'neuer Wert der CLI');
        eq(fs({ source: 'cockpit', state: 'Working' }), ['Working', 'unknown', '\uE9CE'], 'Schreibweise zählt');
        eq(fs({ source: 'terminal', state: 'constructor' }), ['constructor', 'unknown', '\uE9CE'], 'kein Name aus dem Prototyp');
        eq(fs({ source: 'terminal', state: '' }), ['unbekannt', 'unknown', '\uE9CE'], 'leer');
        eq(fs({ source: 'terminal', state: null }), ['unbekannt', 'unknown', '\uE9CE'], 'fehlt');
        eq(formatState(null).label, 'unbekannt', 'keine Zeile');
        """);

    [Fact]
    public void Marken_Terminal_Hintergrund_Angehaengt() => Run("""
        const mk = f => { const m = formatState(row('x', f)).mark; return m && [m.kind, m.label, m.icon, m.title]; };
        eq(mk({ source: 'terminal', state: 'idle', open: 'elsewhere' }),
          ['terminal', 'Terminal', '\uE756', 'Läuft in einem anderen Programm'], 'Terminal');
        eq(mk({ source: 'background', state: 'working', open: 'backgroundRunning', backgroundId: 'a1b2c3d4' }),
          ['background', 'Hintergrund', '\uE81E', 'Hintergrund-Sitzung'], 'Hintergrund');
        eq(mk({ source: 'cockpit', state: 'working', open: 'inCockpit', attached: true, backgroundId: 'a1b2c3d4' }),
          ['attached', 'Angehängt', '\uE71B', 'Angehängt – ohne Agenten und Sitzungsstand'], 'Angehängt aus dem Feld attached');
        eq(mk({ sessionId: 'pid:4711', source: 'cockpit', state: 'idle', attached: true }),
          ['attached', 'Angehängt', '\uE71B', 'Angehängt – ohne Agenten und Sitzungsstand'], 'pid-Form mit attached');
        eq(mk({ sessionId: 'pid:4711', source: 'cockpit', state: 'working', open: 'inCockpit', attached: false }), null,
          'die Form pid:‹pid› allein ist nicht angehängt');
        eq(mk({ sessionId: 'pid:4711', source: 'cockpit', state: 'idle', endHint: 'no-conversation' }), null, 'Kein Gespräch: nicht angehängt');
        eq(mk({ source: 'cockpit', state: 'working', open: 'inCockpit' }), null, 'Cockpit ohne Marke');
        eq(mk({ source: 'past' }), null, 'früher ohne Marke');
        eq(mk({ source: 'past', state: 'ended', open: 'gone', backgroundId: 'a1b2c3d4' }),
          ['background', 'Hintergrund', '\uE81E', 'Hintergrund-Sitzung'], 'verwaist: weiter Hintergrund');
        """);

    [Fact]
    public void Sortierung_in_einem_Projekt_nach_ZE25() => Run("""
        const rows = [
          row('past-neu', { lastActivity: at(2026, 11, 20, 15, 0) }),
          row('pid:7', { source: 'cockpit', state: 'ended', lastActivity: at(2026, 11, 20, 14, 59) }),
          row('ruhig', { source: 'cockpit', state: 'idle', lastActivity: at(2026, 11, 20, 14, 58) }),
          row('neu-cli', { source: 'terminal', state: 'compacting', lastActivity: at(2026, 11, 20, 14, 57) }),
          row('fertig', { source: 'cockpit', state: 'done', lastActivity: at(2026, 11, 20, 14, 56) }),
          row('laeuft', { source: 'cockpit', state: 'working', lastActivity: at(2026, 11, 20, 14, 55) }),
          row('wartet-alt', { source: 'cockpit', state: 'waiting', lastActivity: at(2026, 11, 20, 9, 0) }),
          row('wartet-neu', { source: 'terminal', state: 'waiting', lastActivity: at(2026, 11, 20, 13, 0) }),
          row('past-alt', { lastActivity: at(2026, 11, 2, 9, 0) }),
          row('past-ohne', { lastActivity: null }),
        ];
        eq(ids(sortSessions(rows)), ['wartet-neu', 'wartet-alt', 'laeuft', 'fertig', 'ruhig', 'neu-cli', 'pid:7', 'past-neu', 'past-alt', 'past-ohne'],
          'wartet, läuft, fertig, ruhig, Unbekanntes, beendet, früher; je die jüngste zuerst, ohne Zeit zuletzt');
        eq(ids(rows).length, 10, 'die Eingabe bleibt unverändert');
        eq(rows[0].sessionId, 'past-neu', 'Reihenfolge der Eingabe unverändert');
        """);

    [Fact]
    public void Projekte_nach_ZE25_mit_Ordnerliste_und_Ordner_unbekannt() => Run("""
        const rows = [
          row('a1', { lastActivity: at(2026, 11, 18, 9, 0) }),
          row('a2', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 11, lastActivity: at(2026, 11, 20, 9, 0) }),
          row('a3', { source: 'cockpit', state: 'done', open: 'inCockpit', pid: 12, cwd: 'c:\\projekte\\alpha\\', lastActivity: at(2026, 11, 20, 14, 0) }),
          row('b1', { cwd: 'D:\\Beta', source: 'cockpit', state: 'working', open: 'inCockpit', pid: 13, lastActivity: at(2026, 11, 20, 8, 0) }),
          row('b2', { cwd: 'D:\\Beta', lastActivity: at(2026, 11, 1, 8, 0) }),
          row('g1', { cwd: 'E:\\Gamma', source: 'terminal', state: 'waiting', open: 'elsewhere', lastActivity: at(2026, 11, 19, 18, 0) }),
          row('g2', { cwd: 'E:\\Gamma', lastActivity: at(2026, 11, 20, 15, 0) }),
          row('e1', { cwd: 'F:\\Epsilon', lastActivity: at(2026, 11, 20, 13, 0) }),
          row('o1', { cwd: null, lastActivity: at(2026, 11, 20, 14, 30) }),
        ];
        const recent = [
          folder('C:\\Projekte\\Alpha', { branch: 'feat/zentrale-7a-1' }),
          folder('G:\\Delta', { lastUsed: at(2026, 11, 19, 10, 0) }),
          folder('H:\\Weg', { exists: false, lastUsed: at(2026, 10, 1, 10, 0) }),
        ];
        const groups = groupByProject(rows, recent, NOW);
        eq(groups.map(g => g.name), ['Gamma', 'Beta', 'Alpha', 'Epsilon', 'Delta', 'Weg', 'Ordner unbekannt'],
          'wartend zuerst, dann laufend, dann nach letzter Aktivität; Ordner unbekannt am Ende');
        const alpha = groups[2];
        eq([alpha.cwd, alpha.branch, alpha.exists, alpha.last], ['C:\\Projekte\\Alpha', 'feat/zentrale-7a-1', true, at(2026, 11, 20, 14, 0)],
          'Pfad, Branch und Name aus der Ordnerliste, letzte Aktivität');
        eq(ids(alpha.sessions), ['a3', 'a2', 'a1'], 'Groß/Klein und „\\“ am Ende zählen nicht; fertig, ruhig, früher');
        eq([groups[0].waiting, groups[0].running, groups[1].waiting, groups[1].running], [1, 0, 0, 1], 'Zähler der Zusammenfassung');
        eq(groups[0].exists, true, 'Projekt nur aus Sitzungen');
        eq([groups[4].sessions.length, groups[4].last], [0, at(2026, 11, 19, 10, 0)], 'Ordner der Liste ohne Sitzung, Zeit aus lastUsed');
        eq(groups[5].exists, false, 'fehlender Ordner der Liste');
        const unknown = groups[6];
        eq([unknown.unknown, unknown.cwd, ids(unknown.sessions)], [true, null, ['o1']], 'Sitzungen ohne Ordner');
        eq(groups.slice(0, 6).every(g => g.key === 'p:' + g.cwd.toLowerCase()), true, 'Schlüssel aus dem Ordner, Groß/Klein egal');
        """);

    [Fact]
    public void Branch_der_Auswahl_geht_vor() => Run("""
        const rows = [row('a1'), row('b1', { cwd: 'D:\\Beta' })];
        const recent = [folder('C:\\Projekte\\Alpha', { branch: 'main' })];
        const branch = sel => groupByProject(rows, recent, NOW, { selected: sel }).map(g => [g.name, g.branch]);
        eq(branch(null), [['Alpha', 'main'], ['Beta', null]], 'ohne Auswahl aus der Ordnerliste');
        eq(branch({ scope: 'project', key: 'd:\\beta', branch: 'dev' }), [['Alpha', 'main'], ['Beta', 'dev']], 'Projekt gewählt');
        eq(branch({ scope: 'session', key: 'a1', branch: 'feat/x' }), [['Alpha', 'feat/x'], ['Beta', null]], 'Sitzung gewählt');
        eq(branch({ scope: 'project', key: 'C:\\Projekte\\Alpha', branch: null }), [['Alpha', 'main'], ['Beta', null]], 'noch ohne Branch');
        """);

    [Fact]
    public void groupByProject_mit_Laeufen() => Run("""
        const rows = [
          row('a1', { lastActivity: at(2026, 11, 18, 9, 0) }),
          row('b1', { cwd: 'D:\\Beta', source: 'cockpit', state: 'waiting', open: 'inCockpit', pid: 13, lastActivity: at(2026, 11, 19, 9, 0) }),
        ];
        const runs = [
          { key: 'r:1', folder: 'C:\\Projekte\\Alpha', started: at(2026, 11, 20, 2, 0), ended: at(2026, 11, 20, 2, 5), state: 'done' },
          { key: 'r:2', folder: 'k:\\kappa\\', started: at(2026, 11, 20, 3, 0), ended: null, state: 'running' },
          { key: 'r:3', folder: null, started: at(2026, 11, 20, 4, 0), ended: null, state: 'running' },
        ];
        const groups = groupByProject(rows, [], NOW, { runs });
        eq(groups.map(g => g.name), ['Beta', 'kappa', 'Alpha'], 'wartend zuerst; danach nach der Zeit samt Läufen; ein laufender Lauf hebt nicht');
        const [beta, kappa, alpha] = groups;
        eq([kappa.sessions.length, kappa.runs.map(r => r.key), kappa.waiting, kappa.running, kappa.cwd, kappa.key],
          [0, ['r:2'], 0, 0, 'k:\\kappa\\', 'p:k:\\kappa'], 'Projekt nur mit Läufen');
        eq([alpha.lastMs, alpha.last, alpha.when, alpha.runs.map(r => r.key)], [L(2026, 11, 20, 2, 5), at(2026, 11, 20, 2, 5), '02:05', ['r:1']],
          'lastMs vom jüngsten Lauf (sein Ende)');
        eq([kappa.lastMs, beta.runs, beta.waiting], [L(2026, 11, 20, 3, 0), [], 1], 'laufend: Beginn; ohne Läufe leere Liste');
        eq(groups.some(g => g.runs.some(r => r.key === 'r:3')), false, 'ein Lauf ohne Ordner gehört zu keinem Projekt');
        const plain = groupByProject(rows, [], NOW);
        eq([plain.map(g => g.name), plain.some(g => Object.prototype.hasOwnProperty.call(g, 'runs')), plain[1].lastMs],
          [['Beta', 'Alpha'], false, L(2026, 11, 18, 9, 0)], 'ohne Option unverändert');
        """);

    [Fact]
    public void groupByProject_mit_ausgeblendeten_und_offenen_Projekten() => Run("""
        const rows = [row('a1'), row('b1', { cwd: 'D:\\Beta', lastActivity: at(2026, 11, 19, 9, 0) }), row('o1', { cwd: null })];
        const hiddenKeys = new Map([['d:\\beta', 'd:/BETA/'], ['k:\\kappa', 'K:\\Kappa\\']]);
        const openKeys = new Set(['c:\\projekte\\alpha']);
        const groups = groupByProject(rows, [], NOW, { hiddenKeys, openKeys, runs: [] });
        eq(groups.map(g => [g.name, g.hidden, g.open]), [['Alpha', false, true], ['Beta', true, false], ['Kappa', true, false], ['Ordner unbekannt', false, false]],
          'Alpha offen, Beta und Kappa ausgeblendet');
        const kappa = groups[2];
        eq(groups.map(p => p.onlyHidden === true), groups.map(p => p === kappa), 'nur Kappa hat keine andere Quelle als die Liste der Ausgeblendeten');
        eq([kappa.key, kappa.cwd, kappa.sessions, kappa.runs, kappa.last, groups[1].cwd], ['p:k:\\kappa', 'K:\\Kappa\\', [], [], null, 'D:\\Beta'],
          'Kappa nur aus seinem Pfad; bei Beta geht der Pfad der Sitzung vor');
        eq(groupByProject(rows, [], NOW).map(g => [g.name, g.hidden, g.open]), [['Alpha', false, false], ['Beta', false, false], ['Ordner unbekannt', false, false]],
          'ohne die Optionen nichts ausgeblendet');
        """);

    [Fact]
    public void Heute_und_Gestern_ueber_Mitternacht_in_Europe_Berlin() => Run("""
        const now = L(2026, 11, 20, 0, 20);
        const rows = [
          row('t2', { lastActivity: at(2026, 11, 19, 23, 50) }),
          row('t1', { lastActivity: at(2026, 11, 20, 0, 10) }),
          row('t3', { lastActivity: at(2026, 11, 18, 12, 0) }),
          row('t3b', { lastActivity: at(2026, 11, 18, 18, 0) }),
          row('t4', { lastActivity: at(2025, 11, 20, 9, 0) }),
          row('t5', { lastActivity: null }),
        ];
        eq(new Date(now).getTimezoneOffset(), -60, 'die Engine rechnet in Europe/Berlin');
        eq(at(2026, 11, 20, 0, 10).slice(0, 10), '2026-11-19', 'in UTC fallen t1 und t2 auf denselben Tag');
        const groups = groupByTime(rows, now);
        eq(groups.map(g => [g.label, ids(g.sessions)]), [['Heute', ['t1']], ['Gestern', ['t2']], ['Mi 18.11.', ['t3b', 't3']],
          ['Do 20.11.25', ['t4']], ['Zeit unbekannt', ['t5']]], 'Tage der Ortszeit, die jüngsten zuerst');
        const utc = groupByTime(rows, now, () => 0);
        eq(utc.slice(0, 2).map(g => [g.label, ids(g.sessions)]), [['Heute', ['t1', 't2']], ['Gestern', ['t3b', 't3']]],
          'mit Zeitzone UTC als Parameter (jetzt 19.11. 23:20 UTC): t1 und t2 beide Heute');
        """);

    [Fact]
    public void Tage_ueber_die_Zeitumstellung_in_Kalendertagen() => Run("""
        const now = L(2026, 3, 30, 0, 30);
        const rows = [row('vorher', { lastActivity: at(2026, 3, 29, 0, 10) })];
        eq(now - L(2026, 3, 29, 0, 10) < 24 * 3600 * 1000, true, 'weniger als 24 Stunden dazwischen');
        eq(groupByTime(rows, now).map(g => g.label), ['Gestern'], 'trotzdem gestern');
        eq(rowTime(at(2026, 3, 29, 0, 10), now), 'gestern', 'Zeit der Zeile');
        const autumn = L(2026, 10, 26, 0, 30);
        eq(groupByTime([row('h', { lastActivity: at(2026, 10, 25, 0, 30) })], autumn).map(g => g.label), ['Gestern'], 'Herbst: 25 Stunden');
        """);

    [Fact]
    public void Suche_trifft_Titel_und_Ordner_nicht_die_Kennung() => Run("""
        const rows = [
          row('0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e', { title: 'Zentrale bauen', cwd: 'C:\\Projekte\\Alpha' }),
          row('1c2d3e4f-5a6b-7c8d-9e0f-1a2b3c4d5e6f', { title: 'Liste testen', cwd: 'D:\\Beta', source: 'background',
            state: 'working', backgroundId: 'a1b2c3d4' }),
          row('2d3e4f5a-6b7c-8d9e-0f1a-2b3c4d5e6f70', { title: null, cwd: 'E:\\Gamma' }),
        ];
        const q = query => ids(filterCentralRows(rows, { query, period: 'all', onlyActive: false }, NOW)).map(id => id.slice(0, 4));
        eq(q('ZENTRALE'), ['0b1c'], 'Titel, Groß/Klein egal');
        eq(q('alpha'), ['0b1c'], 'Ordner');
        eq(q('projekte\\al'), ['0b1c'], 'Teil des Pfads');
        eq(q('gamma'), ['2d3e'], 'Ordner einer Zeile ohne Titel');
        eq(q('0b1c2d3e'), [], 'nicht die Kennung');
        eq(q('a1b2c3d4'), [], 'nicht die Kurzkennung');
        eq(q('  liste '), ['1c2d'], 'Leerraum am Rand zählt nicht');
        eq(q(''), ['0b1c', '1c2d', '2d3e'], 'leer: alle');
        eq(q('   '), ['0b1c', '1c2d', '2d3e'], 'nur Leerraum: alle');
        """);

    [Fact]
    public void Nur_aktive_blendet_fruehere_und_beendete_aus() => Run("""
        const rows = [
          row('past', { source: 'past', state: 'ended' }),
          row('pid:9', { source: 'cockpit', state: 'ended' }),
          row('wartet', { source: 'cockpit', state: 'waiting' }),
          row('laeuft', { source: 'cockpit', state: 'working' }),
          row('fertig', { source: 'cockpit', state: 'done' }),
          row('ruhig', { source: 'cockpit', state: 'idle' }),
          row('term', { source: 'terminal', state: 'idle', open: 'elsewhere' }),
          row('bg', { source: 'background', state: 'working', open: 'backgroundRunning' }),
          row('neu', { source: 'terminal', state: 'compacting' }),
        ];
        eq(ids(filterCentralRows(rows, { query: '', period: 'all', onlyActive: true }, NOW)), ['wartet', 'laeuft', 'fertig', 'ruhig', 'term', 'bg'],
          'nur working, waiting, done, idle aus Cockpit, Terminal und Hintergrund');
        eq(ids(filterCentralRows(rows, { query: '', period: 'all', onlyActive: false }, NOW)).length, 9, 'aus: alle');
        eq(rows.filter(isActiveRow).length, 6, 'isActiveRow wie der Filter');
        """);

    [Fact]
    public void Verwaiste_Hintergrund_Sitzung_steht_wie_eine_fruehere() => Run("""
        const g = row('weg', { source: 'past', state: 'ended', open: 'gone', backgroundId: 'a1b2c3d4', lastActivity: new Date(NOW - 40 * 86400000).toISOString() });
        const s = formatState(g);
        eq([s.label, s.cls, stateRank(g)], ['verwaist', 'past', stateRank(row('alt', { source: 'past', state: 'ended' }))], 'Wort, Klasse und Rang der früheren');
        eq(formatState({ ...g, endedCockpit: true }).label, 'verwaist', 'auch mit einem beendeten Cockpit');
        eq(stateChip(g, NOW).startsWith('Nicht mehr zu öffnen, zuletzt aktiv '), true, 'Chip mit Zeit');
        eq(stateChip({ ...g, lastActivity: null }, NOW), 'Nicht mehr zu öffnen', 'Chip ohne Zeit');
        eq([isOpenRow(g), isActiveRow(g)], [false, false], 'weder offen noch aktiv');
        eq(ids(filterCentralRows([g], { query: '', period: '7d', onlyActive: false }, NOW)), [], 'der Zeitraum blendet sie aus');
        eq(ids(filterCentralRows([g], { query: '', period: 'all', onlyActive: false }, NOW)), ['weg'], 'insgesamt steht sie da');
        """);

    [Fact]
    public void Zeitraum_in_Kalendertagen_nach_lastActivity() => Run("""
        const rows = [
          row('heute', { lastActivity: at(2026, 11, 20, 0, 1) }),
          row('gestern-spaet', { lastActivity: at(2026, 11, 19, 23, 59) }),
          row('vor-6', { lastActivity: at(2026, 11, 14, 0, 5) }),
          row('vor-7', { lastActivity: at(2026, 11, 13, 23, 0) }),
          row('vor-8', { lastActivity: at(2026, 11, 12, 15, 5) }),
          row('vor-29', { lastActivity: at(2026, 10, 22, 8, 0) }),
          row('vor-30', { lastActivity: at(2026, 10, 21, 20, 0) }),
          row('ohne', { lastActivity: null }),
          row('kaputt', { lastActivity: 'gestern' }),
        ];
        const p = period => ids(filterCentralRows(rows, { query: '', period, onlyActive: false }, NOW));
        eq(p('today'), ['heute'], 'Heute: nur der Kalendertag');
        eq(p('7d'), ['heute', 'gestern-spaet', 'vor-6'], '7 Tage: heute und die 6 Tage davor; 8 Tage alte nicht');
        eq(p('30d'), ['heute', 'gestern-spaet', 'vor-6', 'vor-7', 'vor-8', 'vor-29'], '30 Tage');
        eq(p('all'), ids(rows), 'Alle, auch ohne Zeit');
        eq(p('irgendwas'), ids(rows), 'unbekannter Zeitraum wie Alle');
        """);

    [Fact]   // der Zeitraum filtert nur Sitzungen, die nicht offen sind
    public void Zeitraum_laesst_offene_Sitzungen_stehen() => Run("""
        const old = at(2026, 9, 1, 9, 0);
        const rows = [
          row('cockpit-alt', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 4711, lastActivity: old }),
          row('term-alt', { source: 'terminal', state: 'idle', open: 'elsewhere', lastActivity: old }),
          row('bg-alt', { source: 'background', state: 'working', open: 'backgroundRunning', lastActivity: null }),
          row('nach-clear', { source: 'past', state: 'ended', open: 'inCockpit', lastActivity: old }),
          row('frueher-alt', { source: 'past', state: 'ended', open: 'notOpen', lastActivity: old }),
          row('frueher-heute', { source: 'past', state: 'ended', open: 'notOpen', lastActivity: at(2026, 11, 20, 9, 0) }),
        ];
        const p = (period, f = {}) => ids(filterCentralRows(rows, { query: '', period, onlyActive: false, ...f }, NOW));
        eq(p('today'), ['cockpit-alt', 'term-alt', 'bg-alt', 'nach-clear', 'frueher-heute'],
          'offen (open ≠ notOpen oder lebende Quelle) bleibt bei jedem Zeitraum, auch ohne Zeit');
        eq(p('7d', { query: 'frueher' }), ['frueher-heute'], 'die Suche gilt weiter auch für offene Sitzungen');
        eq(rows.map(isOpenRow), [true, true, true, true, false, false], 'isOpenRow');
        eq(typeof globalThis.filterRows, 'undefined', 'der alte Name ist weg (Namensgleichheit mit artifact-format.js)');
        """);

    [Fact]
    public void Frueher_mit_beendetem_Cockpit_heisst_beendet() => Run("""
        const ended = row('e1', { source: 'past', state: 'ended', endedCockpit: true, lastActivity: at(2026, 11, 20, 13, 10) });
        const v = formatState(ended);
        eq([v.label, v.cls, v.icon], ['beendet', 'ended', '\uE71A'], 'Ende-Anzeige offen: beendet');
        eq(stateChip(ended, NOW), 'Beendet um 13:10', 'Chip „Beendet um …“');
        eq(formatState(row('e2', { source: 'past', state: 'ended', endedCockpit: false })).label, 'früher', 'ohne Ende-Anzeige: früher');
        eq(stateRank(ended) < stateRank(row('e3')), true, 'beendet vor früher');
        """);

    [Fact]
    public void Ordner_der_Liste_gefiltert() => Run("""
        const list = [folder('C:\\Projekte\\Alpha'), folder('D:\\Beta'), null, { path: '' }];
        const f = filter => filterFolders(list, filter).map(x => x.path);
        eq(f({ query: '', onlyActive: false }), ['C:\\Projekte\\Alpha', 'D:\\Beta'], 'ohne Filter alle gültigen');
        eq(f({ query: 'BETA', onlyActive: false }), ['D:\\Beta'], 'Suche im Pfad');
        eq(f({ query: '', onlyActive: true }), [], 'Nur aktive: Ordner ohne Sitzung fallen weg');
        """);

    [Fact]
    public void Zeiten_der_Zeilen_und_Chips() => Run("""
        eq(rowTime(at(2026, 11, 20, 14, 2), NOW), '14:02', 'heute');
        eq(rowTime(at(2026, 11, 19, 21, 30), NOW), 'gestern', 'gestern');
        eq(rowTime(at(2026, 11, 17, 21, 30), NOW), '17.11.', 'älter');
        eq(rowTime(at(2025, 11, 17, 21, 30), NOW), '17.11.25', 'anderes Jahr');
        eq([rowTime(null, NOW), rowTime('kaputt', NOW)], ['', ''], 'ungültig');
        eq([whenText(at(2026, 11, 20, 14, 2), NOW), whenText(at(2026, 11, 19, 21, 30), NOW), whenText(at(2026, 11, 17, 21, 30), NOW)],
          ['14:02', 'gestern 21:30', '17.11. 21:30'], 'Zeit für Namen');
        eq([longWhenText(at(2026, 11, 20, 14, 2), NOW), longWhenText(at(2026, 11, 19, 21, 30), NOW), longWhenText(at(2026, 11, 17, 21, 30), NOW)],
          ['heute 14:02', 'gestern 21:30', 'Di 17.11.2026, 21:30'], 'Zuletzt aktiv');
        const chip = f => stateChip(row('x', f), NOW);
        eq(chip({ source: 'cockpit', state: 'waiting', lastActivity: at(2026, 11, 20, 14, 40) }), 'Wartet seit 14:40', 'wartet');
        eq(chip({ source: 'cockpit', state: 'working', lastActivity: at(2026, 11, 20, 14, 2) }), 'Läuft seit 14:02', 'läuft');
        eq(chip({ source: 'cockpit', state: 'done', lastActivity: at(2026, 11, 20, 14, 55) }), 'Fertig um 14:55, noch nicht angesehen', 'fertig');
        eq(chip({ source: 'cockpit', state: 'idle', lastActivity: at(2026, 11, 20, 11, 20) }), 'Ruhig seit 11:20', 'ruhig');
        eq(chip({ sessionId: 'pid:3', source: 'cockpit', state: 'ended', lastActivity: at(2026, 11, 20, 13, 10) }), 'Beendet um 13:10', 'beendet');
        eq(chip({ lastActivity: at(2026, 11, 17, 21, 30) }), 'Früher, zuletzt aktiv Di 17.11.2026, 21:30', 'früher');
        eq(chip({ source: 'terminal', state: 'compacting' }), 'compacting', 'Unbekanntes: Rohtext');
        eq(chip({ source: 'cockpit', state: 'working', lastActivity: null }), 'Läuft', 'ohne Zeit');
        eq([dayLabel(L(2026, 11, 20, 1), NOW), dayLabel(L(2026, 11, 19, 1), NOW), dayLabel(L(2026, 11, 18, 1), NOW)],
          ['Heute', 'Gestern', 'Mi 18.11.'], 'Tagesgruppen');
        """);

    [Fact]
    public void Titel_Ordnername_und_Kontext() => Run("""
        eq(sessionTitle(row('x', { title: 'Plan' })), 'Plan', 'Titel');
        eq(sessionTitle(row('x', { title: null, cwd: 'C:\\Projekte\\Mein Projekt\\' })), 'Mein Projekt', 'sonst Kurzform des Ordners (ZE10)');
        eq(sessionTitle(row('x', { title: '', cwd: null })), 'Sitzung', 'ohne beides');
        eq([folderName('C:\\'), folderName('D:/Daten/Fotos'), folderName('\\\\server\\share\\Projekt'), folderName(null)],
          ['C:\\', 'Fotos', 'Projekt', ''], 'Ordnername');
        eq([folderKey('C:\\Proj\\'), folderKey('c:/proj'), folderKey('C:\\'), folderKey('  '), folderKey(null)],
          ['c:\\proj', 'c:\\proj', 'c:\\', null, null], 'Schlüssel eines Ordners');
        const ctx = f => contextView(row('x', { source: 'cockpit', state: 'working', ...f }));
        eq(ctx({ context: { used: 62000, size: 200000 } }), { percent: 31, level: 'ok' }, '31 %');
        eq(ctx({ context: { used: 170000, size: 200000 } }), { percent: 85, level: 'warn' }, 'ab 80 % warn');
        eq(ctx({ context: { used: 196000, size: 200000 } }), { percent: 98, level: 'high' }, 'ab 95 % high');
        eq(ctx({ context: { used: 1000, size: null } }), null, 'ohne Fenstergröße kein Anteil');
        eq(ctx({ context: null }), null, 'ohne Kontext');
        eq(contextView(row('x', { source: 'terminal', state: 'idle', context: { used: 1, size: 2 } })), null, 'nur Cockpits');
        """);

    // Lage im Rahmen je Zeile und das Nebeneinander in Spaltenfolge.
    [Fact]
    public void Lage_im_Rahmen_und_Nebeneinander() => Run("""
        const fr = { maxColumns: 3, columns: ['c1', 'c2'] };
        const live = (id, f = {}) => row(id, { source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 10, frame: 'none', front: false, column: null, ...f });
        const lage = (f, frame = fr) => { const v = frameLage(live('x', f), frame); return v && [v.kind, v.filled, v.glyph, v.digit, v.word, v.title, v.chip, v.chipIcon]; };
        eq(lage({ frame: 'framed', front: true }), ['front', true, '\uE9A6', '', 'vorn im Rahmen', 'Vorn im Rahmen', 'Vorn im Rahmen', '\uE9A6'], 'vorn im Rahmen: gefüllt');
        eq(lage({ frame: 'framed' }), ['framed', false, '\uE9A6', '', 'im Rahmen', 'Im Rahmen, dahinter', 'Im Rahmen', '\uE9A6'], 'dahinter: umrandet');
        eq(lage({ frame: 'framed', column: 2 }), ['column', true, '', '2', 'nebeneinander, Spalte 2 von 2', 'Nebeneinander, Spalte 2 von 2',
          'Nebeneinander, Spalte 2 von 2', '\uF57C'], 'Spalte: gefüllt mit Ziffer');
        eq(lage({ frame: 'detached' }), ['detached', false, '\uE78B', '', 'gelöst', 'Gelöst – liegt als eigenes Fenster', 'Gelöst', '\uE78B'], 'gelöst: umrandet');
        eq([lage({ frame: 'none' }), lage({}), lage({ frame: 'irgendwas' })], [null, null, null], 'keine Lage ohne framed oder detached');
        eq(lage({ frame: 'framed', column: 1 }, { maxColumns: 3, columns: ['x'] }).slice(0, 2), ['front', true], 'eine Spalte allein ist kein Nebeneinander');
        eq(lage({ frame: 'framed', column: 3 }, { maxColumns: 3, columns: ['a', 'b', 'x'] }).slice(4, 5), ['nebeneinander, Spalte 3 von 3'], 'drei Spalten');
        eq(frameLage(live('x', { sessionId: 'c2', frame: 'framed' }), fr).kind, 'column', 'Spalte auch aus columns über die Kennung');
        const rows = [live('c2', { column: 2, frame: 'framed' }), live('c1', { column: 1, frame: 'framed' }), live('z')];
        const side = sideView(rows, fr);
        eq([side.rows.map(r => r.sessionId), side.count, side.max], [['c1', 'c2'], 2, 3], 'Nebeneinander in Spaltenfolge, Höchstzahl');
        eq([sideView(rows, { maxColumns: 3, columns: ['c1'] }), sideView(rows, null), sideView(rows, { maxColumns: 3, columns: ['c1', 'fehlt'] })],
          [null, null, null], 'erst ab zwei Spalten mit Zeile');
        eq(sideView(rows, { maxColumns: 9, columns: ['c1', 'c2', 'c1'] }).max, 3, 'Höchstzahl höchstens 3, doppelte Kennung zählt einmal');
        """);

    // Wörter der Liste aus dem Textmodul centralList; Deutsch oben bleibt wortgleich.
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void RunEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-format.js").Check(Rig + body);

    [Fact]
    public void Zustaende_englisch_ohne_deutsche_Zeichen() => RunEn("""
        const all = [];
        const noGerman = s => { all.push(s); return !/[äöüÄÖÜß„“]/.test(s); };
        const st = f => formatState(row('x', f));
        const labels = ['waiting', 'working', 'done', 'idle'].map(s => st({ source: 'cockpit', state: s }).label);
        eq(labels, ['waiting', 'running', 'done', 'idle'], 'Zustände');
        eq([st({ sessionId: 'pid:1', source: 'cockpit', state: 'ended' }).label, st({ source: 'past', state: 'ended' }).label,
          st({ source: 'cockpit', open: 'gone', state: 'idle' }).label, st({ source: 'cockpit', state: '' }).label],
          ['ended', 'earlier', 'orphaned', 'unknown'], 'beendet, früher, verwaist, unbekannt');
        const m = f => { const v = st({ state: 'idle', ...f }).mark; return [v.label, v.title]; };
        eq([m({ source: 'cockpit', attached: true }), m({ source: 'terminal' }), m({ source: 'background', open: 'backgroundRunning' })],
          [['Attached', 'Attached – without agents and session state'], ['Terminal', 'Runs in another program'], ['Background', 'Background session']], 'Marken');
        const lage = (f, frame = null) => { const v = frameLage(row('a', { source: 'cockpit', open: 'inCockpit', ...f }), frame); return [v.word, v.title, v.chip]; };
        eq(lage({ frame: 'framed', front: true }), ['at the front of the frame', 'At the front of the frame', 'At the front of the frame'], 'vorn');
        eq(lage({ frame: 'framed' }), ['in the frame', 'In the frame, behind others', 'In the frame'], 'dahinter');
        eq(lage({ frame: 'detached' }), ['detached', 'Detached – lies as its own window', 'Detached'], 'gelöst');
        eq(lage({ frame: 'framed' }, { maxColumns: 3, columns: ['a', 'b'] }),
          ['side by side, column 1 of 2', 'Side by side, column 1 of 2', 'Side by side, column 1 of 2'], 'Spalte');
        const y = at(2026, 11, 19, 21, 30), t = at(2026, 11, 20, 10, 0);
        eq([rowTime(y, NOW), whenText(y, NOW), longWhenText(t, NOW), longWhenText(y, NOW), dayLabel(L(2026, 11, 20), NOW), dayLabel(L(2026, 11, 19), NOW)],
          ['yesterday', 'yesterday 9:30 PM', 'today 10:00 AM', 'yesterday 9:30 PM', 'Today', 'Yesterday'], 'Tage');
        const chip = f => stateChip(row('x', { source: 'cockpit', lastActivity: t, ...f }), NOW);
        eq([chip({ state: 'waiting' }), chip({ state: 'working' }), chip({ state: 'done' }), chip({ state: 'idle' }), chip({ state: 'ended' }),
          chip({ source: 'past', state: 'ended' }), chip({ open: 'gone', state: 'ended', source: 'past' }), chip({ state: 'waiting', lastActivity: null })],
          ['Waiting since 10:00 AM', 'Running since 10:00 AM', 'Done at 10:00 AM, not seen yet', 'Idle since 10:00 AM', 'Ended at 10:00 AM',
            'Earlier, last active today 10:00 AM', 'Can no longer be opened, last active today 10:00 AM', 'Waiting'], 'Chip des Zustands');
        eq([sessionTitle({ sessionId: 'z' }), groupByTime([row('n', { lastActivity: null })], NOW)[0].label, groupByTime([row('n', { lastActivity: t })], NOW)[0].label],
          ['Session', 'Time unknown', 'Today'], 'Ersatztexte');
        eq(all.every(noGerman), true, 'kein deutsches Zeichen');
        """);
}
