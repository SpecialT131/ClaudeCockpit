// CentralStatsTests.Fix1.cs
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsTests
{
    private const string Run = "Das dauert etwas und läuft nur, solange dieser Bereich offen und die Zentrale aktiv ist. Bis dahin sind alle Zahlen vorläufig.";

    [Fact]   // Kasten je Umfang; „am Ende der Tabelle“ nur bei „Alle Projekte“
    public void Erstes_Zaehlen_Kasten_je_Umfang() => Check($$"""
        showStats();
        xstate({ firstPass: true });
        const first = () => text(walk(xsections, n => cls(n, 'wb-stat__first'))[0], 'wb-callout__text');
        eq(first().endsWith('stehen am Ende der Tabelle.'), true, 'Alle Projekte: Satz zu den Projekten am Ende');
        rowEl(PK).fire('click', { detail: 1 });
        eq(first(), 'Die Statistik zählt zum ersten Mal dieses Projekt. {{Run}}', 'Projekt');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(first(), 'Die Statistik zählt zum ersten Mal das Projekt dieser Sitzung. {{Run}}', 'Sitzung');
        onlyAllowed();
        """);

    [Fact]   // die Marke steht nur hinter dem Namen, alle anderen Zellen der Zeile sind leer
    public void Noch_nicht_gezaehlt_nur_einmal_je_Zeile() => Check("""
        showStats();
        state([row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }), row(G(4), { cwd: B, title: 'In Beta' }), row(G(9), { cwd: 'E:\\Neu', title: 'Neu' })],
          { folders: [folder(P), folder(B), folder('E:\\Neu')] });
        xstate({ firstPass: true });
        const tr = trs('projects').find(r => r.dataset.key === 'p:e:\\neu');
        const cols = ['share', 'sessions', 'input', 'write', 'read', 'out', 'cache', 'baselineAvgMax', 'baselineShare', 'contextMax'];
        eq([tr !== undefined, tr ? seen(tr).split('noch nicht gezählt').length - 1 : -1, tr ? cols.map(c => seen(cellOf(tr, c)).trim()) : null],
          [true, 1, cols.map(() => '')], 'genau eine Marke, übrige Zellen ohne Text und ohne Striche');
        eq(tr ? seen(cellOf(tr, 'name')).includes('noch nicht gezählt') : null, true, 'die Marke steht hinter dem Namen');
        onlyAllowed();
        """);

    [Fact]   // Umfangswechsel bei verstecktem Bereich → beim nächsten Zeigen an den Anfang
    public void Umfangswechsel_bei_verstecktem_Bereich_rollt_beim_Zeigen_an_den_Anfang() => Check("""
        showStats();
        xstate();
        xscroll.scrollTop = 480;
        tabS.fire('click', { detail: 1 });
        rowEl(PK).fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        eq(xscroll.scrollTop, 0, 'neuer Umfang: an den Anfang, auch wenn er bei verstecktem Bereich wechselte');
        xscroll.scrollTop = 300;
        tabS.fire('click', { detail: 1 });
        tabX.fire('click', { detail: 1 });
        eq(xscroll.scrollTop, 300, 'ohne Wechsel bleibt die Stelle');
        onlyAllowed();
        """);

    [Fact]   // Marke „vorläufig“ und Kasten folgen den Zahlen im 1-s-Takt, kein Vorlauf
    public void Vorlaeufig_folgt_im_selben_Takt_wie_die_Zahlen() => Check("""
        showStats();
        xstate();
        const first = () => walk(xsections, n => cls(n, 'wb-stat__first')).length;
        xreading({ done: 1, total: 4, percent: 25, paused: false }, true);
        eq([xchips(), first()], [['Alle Projekte', 'Alle Tage'], 0], 'die Zählzeile wechselt sofort, Marke und Kasten noch nicht');
        eq(text(xread, 'wb-statarea__readtext') !== '', true, 'Zählzeile da');
        advance(999);
        eq([xchips().length, first()], [2, 0], 'noch nicht');
        advance(1);
        eq([xchips(), first()], [['Alle Projekte', 'Alle Tage', 'vorläufig'], 1], 'nach einer Sekunde mit den Zahlen');
        xreading(null, false);
        eq([xchips().length, first()], [3, 1], 'Ende: auch das erst im Takt');
        advance(1000);
        eq([xchips().length, first()], [2, 0], 'nach dem Takt weg');
        onlyAllowed();
        """);

    [Fact]   // wird die Tabelle unter dem Zeiger verborgen, gilt die Maus nicht mehr als darüber
    public void Maus_gilt_nach_dem_Verbergen_der_Tabelle_nicht_mehr_als_darueber() => Check("""
        showStats();
        xstate();
        tbl('tools').fire('pointerenter');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });   // Sitzung ohne Zahlen: der Inhalt wird verborgen, kein pointerleave
        rowEl('all').fire('click', { detail: 1 });
        advance(1000);
        const tools = TOOLS().map(r => (r[3] === 'Bash' ? t(0, D0, 'tool', 'Bash', 3, 9000) : r));
        xstate({ tools: [...tools, t(0, D0, 'tool', 'Edit', 1, 20000)] });
        eq(keysOf('tools'), ['Edit', 'Bash', 'Read', 'Grep'], 'nach Verbrauch geordnet, nicht von der alten Maus gehalten');
        onlyAllowed();
        """);

    [Fact]   // Wortlaut in STATS_TEXTS, keine Kopien aus central-artifacts
    public void Wortlaut_in_STATS_TEXTS_und_keine_Kopien() {
        var root = JsModule.Root;
        var view = File.ReadAllText(Path.Combine(root, "central-stats-view.js"));
        var page = File.ReadAllText(Path.Combine(root, "central-stats.js"));
        Assert.DoesNotContain("ARTIFACTS_TEXTS", view, StringComparison.Ordinal);
        var texts = File.ReadAllText(Path.Combine(root, "texts", "central-stats.de.js"));   // Wortlaut im Textmodul
        Assert.Contains("unknownFolder: 'Ordner unbekannt'", texts, StringComparison.Ordinal);
        Assert.DoesNotContain("nach Verbrauch'", view, StringComparison.Ordinal);   // Captions stehen in STATS_TEXTS.captions
        Assert.Contains("captions: Object.freeze({", texts, StringComparison.Ordinal);
        Assert.DoesNotContain("const memberOf = (sel", page, StringComparison.Ordinal);
        Assert.DoesNotContain("const dayOf = ms", page, StringComparison.Ordinal);
        Assert.Contains("artifactsMemberKey", page, StringComparison.Ordinal);
        Assert.DoesNotContain("function changed(", view, StringComparison.Ordinal);
        Assert.DoesNotContain("const signatures", view, StringComparison.Ordinal);
    }
}
