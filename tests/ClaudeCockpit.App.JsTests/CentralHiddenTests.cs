// CentralHiddenTests.cs – Tests für central-hidden.js
// Zweck: Ein Projekt bleibt ausgeblendet,
//        solange dort keine Sitzung offen ist und weder eine Sitzung noch der Eintrag der Ordnerliste echt später liegt als hiddenAt; Läufe
//        automatischer Aufgaben zählen nur, wenn sie im Cockpit offen sind; vor der ersten Liste der Läufe zählen nur offene Sitzungen.
//        Reine Funktionen ohne Fenster; Zeiten in UTC.
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralHiddenTests
{
    private static void Run(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-hidden.js", "central-runs.js").Check(Rig + body);

    private const string Rig = """
        const at = time => '2026-12-22T' + time + 'Z';
        const PROJ = 'C:\\Proj', KEY = 'c:\\proj';
        const HIDDEN = [{ path: PROJ, hiddenAt: at('10:00:00.000') }];
        const row = (time, f = {}) => ({ sessionId: 's1', source: 'past', open: 'notOpen', cwd: PROJ, title: 'x', state: 'ended', lastActivity: at(time), ...f });
        const run = (id, f = {}) => ({ sessionId: id, taskId: 't1', runId: 'r1', name: 'Nachtbericht', folder: PROJ, started: at('11:00:00.000'),
          ended: at('11:05:00.000'), state: 'done', seen: true, ...f });
        const vis = f => projectVisibility({ hidden: HIDDEN, sessions: [], runs: [], folders: [], ...f });
        const keys = v => [[...v.hiddenKeys.keys()], [...v.openKeys]];
        """;

    [Fact]   // derselbe Augenblick holt nichts zurück
    public void Nur_eine_echt_spaetere_Sitzung_holt_das_Projekt_zurueck() => Run("""
        eq(keys(vis({ sessions: [row('09:59:00.000')] })), [[KEY], []], 'früher');
        eq(keys(vis({ sessions: [row('10:00:00.000')] })), [[KEY], []], 'gleich');
        eq(keys(vis({ sessions: [row('10:00:00.001')] })), [[], []], 'später');
        eq(keys(vis({ sessions: [row('09:00:00.000'), row('11:00:00.000', { sessionId: 's2' })] })), [[], []], 'die jüngste entscheidet');
        eq(keys(vis({ sessions: [row('11:00:00.000', { cwd: 'C:\\Anderes' })] })), [[KEY], []], 'ein anderes Projekt zählt nicht');
        eq(keys(vis({ sessions: [row('11:00:00.000', { lastActivity: null })] })), [[KEY], []], 'ohne Zeit');
        """);

    [Fact]
    public void Schreibweise_des_Ordners_zaehlt_nicht() => Run("""
        eq(keys(vis({ sessions: [row('11:00:00.000', { cwd: 'c:/proj/' })] })), [[], []], 'andere Schreibweise ist dasselbe Projekt');
        const v = projectVisibility({ hidden: [{ path: 'c:/PROJ/', hiddenAt: at('10:00:00.000') }], sessions: [row('09:00:00.000')], runs: [], folders: [] });
        eq([v.hiddenKeys.has(KEY), v.hiddenKeys.get(KEY)], [true, 'c:/PROJ/'], 'Schlüssel zum Vergleich, dazu der Pfad aus der Liste');
        """);

    [Fact]
    public void Offene_Sitzung_holt_das_Projekt_zurueck_und_steht_in_openKeys() => Run("""
        eq(keys(vis({ sessions: [row('09:00:00.000', { open: 'inCockpit', source: 'cockpit', state: 'waiting' })] })), [[], [KEY]], 'im Cockpit');
        eq(keys(vis({ sessions: [row('09:00:00.000', { open: 'elsewhere', source: 'terminal', state: 'idle' })] })), [[], [KEY]], 'in einem anderen Programm');
        eq(keys(vis({ sessions: [row('09:00:00.000', { open: 'gone', source: 'past' })] })), [[KEY], []], 'verwaist ist nicht offen');
        eq(keys(projectVisibility({ hidden: [], sessions: [row('09:00:00.000', { open: 'inCockpit', source: 'cockpit' })], runs: null, folders: [] })),
          [[], [KEY]], 'openKeys auch ohne ausgeblendete Projekte');
        """);

    [Fact]
    public void Laeufe_holen_nichts_zurueck_ausser_im_Cockpit_geoeffnet() => Run("""
        const past = mergeTaskRuns({ sessions: [row('11:05:00.000', { sessionId: 'L1' })], runs: [run('l1')], tasks: null });
        eq(keys(vis(past)), [[KEY], []], 'nächtlicher Lauf nach dem Ausblenden');
        const working = mergeTaskRuns({ sessions: [], runs: [run('l1', { state: 'running', ended: null })], tasks: null });
        eq(keys(vis(working)), [[KEY], []], 'ein laufender Lauf ohne Terminal');
        const live = mergeTaskRuns({ sessions: [row('11:05:00.000', { sessionId: 'l1', source: 'cockpit', open: 'inCockpit', state: 'waiting' })],
          runs: [run('l1')], tasks: null });
        eq(keys(vis(live)), [[], [KEY]], 'im Cockpit fortgesetzt');
        """);

    [Fact]
    public void Vor_der_ersten_Liste_der_Laeufe_zaehlen_nur_offene_Sitzungen() => Run("""
        eq(keys(vis({ runs: null, sessions: [row('11:00:00.000')] })), [[KEY], []], 'die Sitzung kann ein Lauf sein');
        eq(keys(vis({ runs: null, sessions: [row('11:00:00.000', { open: 'inCockpit', source: 'cockpit', state: 'idle' })] })), [[], [KEY]], 'offen');
        """);

    [Fact]
    public void Ordnerliste_zaehlt_mit_lastUsed() => Run("""
        const folders = time => [{ path: 'c:/proj', name: 'Proj', lastUsed: at(time) }];
        eq(keys(vis({ folders: folders('11:00:00.000') })), [[], []], 'später benutzt');
        eq(keys(vis({ folders: folders('10:00:00.000') })), [[KEY], []], 'gleichzeitig');
        eq(keys(vis({ folders: folders('11:00:00.000'), runs: null })), [[KEY], []], 'vor der ersten Liste der Läufe');
        """);

    [Fact]
    public void Unbrauchbare_Eintraege_blenden_nichts_aus() => Run("""
        for (const hidden of [undefined, null, 'x', {}, [null, 7, {}, { path: PROJ }, { path: '', hiddenAt: at('10:00:00.000') }, { path: PROJ, hiddenAt: 'gestern' }]]) {
          eq(keys(projectVisibility({ hidden, sessions: [row('09:00:00.000')], runs: [], folders: [] })), [[], []], 'nichts: ' + JSON.stringify(hidden));
        }
        eq(keys(projectVisibility()), [[], []], 'ohne Angaben');
        eq(keys(vis({ sessions: [null, 7, { cwd: PROJ }], folders: [null, {}] })), [[KEY], []], 'kaputte Zeilen stören nicht');
        """);

    [Fact]   // Nicht lesbar und nie gelesen: unbekannt wie vor der ersten Liste; sonst gelten die zuletzt gelesenen Läufe
    public void Nicht_lesbare_Laeufe_gelten_als_unbekannt() => Run("""
        eq(knownRuns(undefined, null), null, 'noch keine Liste');
        eq(knownRuns([], null), [], 'gelesen und leer');
        eq(knownRuns([], 'unreadable'), null, 'nie gelesen');
        eq(knownRuns([1], 'unreadable'), [1], 'zuletzt gelesene Läufe');
        """);
}
