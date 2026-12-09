// StartupTests.cs – Tests für startup.js (createStartup: Terminal erst mit session und config, Ausgabe puffern)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt startup.js) wörtlich in das Gate.
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class StartupTests
{
    /// <summary>Hilfe aus der Vorlage: Startup mit protokollierenden Rückrufen.</summary>
    private const string StartupRig = """
        function startupRig() {
          const calls = [];
          const startup = createStartup({
            build: (session, config) => calls.push(['build', session.cwd, config.fontSize]),
            applyConfig: config => calls.push(['applyConfig', config.fontSize]),
            write: data => calls.push(['write', data]),
          });
          return { calls, startup };
        }
        """;

    private static void Check(string body) => JsModule.Load("startup.js").Check(StartupRig + "\n" + body);

    [Fact]
    public void Terminal_entsteht_erst_mit_session_und_config_genau_einmal() => Check("""
        const { calls, startup } = startupRig();
        startup.config({ fontSize: 14 });
        eq(calls, [], 'nur config: nichts');
        startup.session({ cwd: 'C:\\a' });
        eq(calls, [['build', 'C:\\a', 14]], 'build');
        eq(startup.isBuilt, true, 'gebaut');
        """);

    [Fact]
    public void Session_zuerst_dann_config() => Check("""
        const { calls, startup } = startupRig();
        startup.session({ cwd: 'C:\\a' });
        startup.config({ fontSize: 12 });
        eq(calls, [['build', 'C:\\a', 12]], 'build');
        """);

    [Fact]
    public void Nach_dem_Bau_config_ruft_applyConfig_session_baut_nicht_erneut() => Check("""
        const { calls, startup } = startupRig();
        startup.session({ cwd: 'C:\\a' });
        startup.config({ fontSize: 14 });
        startup.config({ fontSize: 16 });
        startup.session({ cwd: 'C:\\b' });
        eq(calls.slice(1), [['applyConfig', 16]], 'danach');
        """);

    [Fact]
    public void Ausgabe_vor_dem_Bau_wartet_und_kommt_danach_in_Reihenfolge() => Check("""
        const { calls, startup } = startupRig();
        startup.output('a');
        startup.output('b');
        startup.session({ cwd: 'C:\\a' });
        eq(calls, [], 'noch nichts');
        startup.config({ fontSize: 14 });
        startup.output('c');
        eq(calls, [['build', 'C:\\a', 14], ['write', 'a'], ['write', 'b'], ['write', 'c']], 'Reihenfolge');
        """);

    [Fact]
    public void Scheitert_build_gibt_es_keinen_zweiten_Versuch() => Check("""
        // Review Task 9, K4: Ein zweiter Versuch legte ein zweites xterm in denselben Container (term.open lief schon).
        // Der Fehler geht einmal an den Aufrufer (die Bridge protokolliert ihn, main.js zeigt eine Meldung).
        let attempts = 0;
        const applied = [];
        const startup = createStartup({
          build: () => { attempts++; throw new Error('x'); },
          applyConfig: config => applied.push(config), write: () => {},
        });
        startup.session({});
        let threw = false;
        try { startup.config({}); } catch { threw = true; }
        eq([threw, startup.isBuilt, startup.failed], [true, false, true], 'Fehler geht weiter, gescheitert');
        startup.config({ fontSize: 16 });
        startup.session({});
        eq([attempts, startup.isBuilt, applied], [1, false, []], 'kein zweiter Versuch, kein applyConfig');
        """);

    [Fact]
    public void Nach_gescheitertem_Bau_wird_Ausgabe_verworfen() => Check("""
        // Sonst wüchse der Puffer ohne Grenze, während Claude vielleicht schon läuft.
        const written = [];
        const startup = createStartup({ build: () => { throw new Error('x'); }, applyConfig: () => {}, write: d => written.push(d) });
        startup.output('vorher');
        startup.session({});
        try { startup.config({}); } catch { /* erwartet */ }
        startup.output('nachher');
        eq([written, startup.pendingChars], [[], 0], 'nichts geschrieben, nichts gepuffert');
        """);

    [Fact]
    public void Ausgabe_vor_dem_Bau_ist_begrenzt() => Check("""
        // Höchstens maxPendingChars Zeichen warten; ältere Blöcke fallen weg, gemeldet einmal nach dem Bau (dropped).
        const calls = [];
        const startup = createStartup({
          build: () => calls.push('build'), applyConfig: () => {}, write: d => calls.push(d),
          dropped: chars => calls.push(['dropped', chars]),
        }, { maxPendingChars: 10 });
        startup.output('aaaa');
        startup.output('bbbb');
        startup.output('cccc');
        eq(startup.pendingChars, 8, 'der älteste Block ist weg');
        startup.output('x'.repeat(12));
        eq(startup.pendingChars, 0, 'ein zu großer Block passt nie: verworfen');
        startup.output('dd');
        startup.session({});
        startup.config({});
        eq(calls, ['build', 'dd', ['dropped', 24]], 'nur der Rest, dann die Meldung');
        eq(MAX_PENDING_CHARS, 4 * 1024 * 1024, 'Standardgrenze');
        """);
}
