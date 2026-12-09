// CentralStatsTests.Fix3.cs
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsTests
{
    private const string RawHelpers = """
        const trOf = n => { let x = n; while (x && x.tagName !== 'TR') x = x.parentNode; return x; };
        const rawOf = tr => walk(tr, x => cls(x, 'wb-stattab__raw'))[0] ?? null;
        const rawTxt = n => (n.nodeType === 3 ? n.data : cls(n, 'visually-hidden') ? '' : n.childNodes.map(rawTxt).join(''));
        const rawWant = tr => { const v = c => seen(cellOf(tr, c)).trim(); return 'Token: Neue Eingabe ' + v('input') + ' · Cache schreiben ' + v('write') + ' · Cache lesen ' + v('read') + ' · Ausgabe ' + v('out'); };
        const MORE = () => USAGE().map((r, i) => (i === 0 ? u(0, D0, 'all', 'main', OPUS, 10, { i: 3 * M1, w: M1, r: 10 * M1, o: M1 / 2 }) : r));
        """;

    [Fact]   // Fix 3, Punkt 1: ändern sich die Token einer Zeile, bleibt der Namens-Knopf dasselbe Element mit Fokus; die Rohzeile zeigt die neuen Werte
    public void Namens_Knopf_bleibt_beim_Zaehlen_und_haelt_den_Fokus() => Check($$"""
        {{RawHelpers}}
        showStats();
        xstate();
        for (const list of ['projects', 'sessions']) {
          if (list === 'sessions') rowEl(PK).fire('click', { detail: 1 });
          const key = list === 'projects' ? PK : 's:' + RUN;
          const pick = btn('pick', { key });
          eq(pick !== null, true, list + ': Namens-Knopf da');
          const tr = trOf(pick);
          const raw = rawOf(tr);
          const before = rawTxt(raw);
          eq(before, rawWant(tr), list + ': Rohzeile vorher');
          pick.focus();
          advance(1000);
          xstate({ usage: list === 'projects' ? MORE() : USAGE().map((r, i) => (i === 0 ? u(0, D0, 'all', 'main', OPUS, 10, { i: 5 * M1, w: M1, r: 10 * M1, o: M1 / 2 }) : r)) });
          const pick2 = btn('pick', { key });
          const tr2 = trOf(pick2);
          eq([pick2 === pick, document.activeElement === pick, rawOf(tr2) === raw], [true, true, true], list + ': Knopf, Fokus und Rohzeile bleiben dieselben Elemente');
          eq([rawTxt(raw) !== before, rawTxt(raw)], [true, rawWant(tr2)], list + ': die Rohzeile zeigt die neuen Werte, wie die Zellen');
        }
        onlyAllowed();
        """);

    [Fact]   // Fix 3, Punkt 2: „Ø / höchstens“ in STATS_TEXTS; der Kopf behält allen Text, auch hinter dem Treffer
    public void Kopf_Nobreak_aus_STATS_TEXTS_ohne_Textverlust()
    {
        var root = JsModule.Root;
        var view = File.ReadAllText(Path.Combine(root, "central-stats-view.js"));
        Assert.DoesNotContain("'Ø / höchstens'", view, StringComparison.Ordinal);   // kein Literal mehr in der Ansicht
        Assert.Contains("noBreak: 'Ø / höchstens'", File.ReadAllText(Path.Combine(root, "texts", "central-stats.de.js")), StringComparison.Ordinal);   // Wortlaut im Textmodul
        Assert.Contains("T.noBreak", view, StringComparison.Ordinal);
        Assert.Contains("text.slice(at + ", view, StringComparison.Ordinal);   // Text hinter dem Treffer bleibt
    }

    [Fact]   // Fix 3, Punkt 2: der Kopf der Spalte „Grundlast Ø / höchstens“ liest sich ganz, nur „Ø / höchstens“ ist unumbrechbar
    public void Kopf_Grundlast_liest_sich_ganz() => Check("""
        showStats();
        xstate();
        const th = walk(tbl('projects'), n => n.tagName === 'TH' && n.dataset.col === 'baselineAvgMax')[0];
        eq([th.textContent, walk(th, n => cls(n, 'wb-stattab__nobr')).map(n => n.textContent)], ['Grundlast Ø / höchstens', ['Ø / höchstens']], 'Kopf');
        onlyAllowed();
        """);

    [Fact]   // Fix 3, Punkt 5: verborgen wird der ganze Bereich → die Maus gilt nicht mehr als darüber, die Folge nach Verbrauch gilt wieder
    public void Maus_gilt_nach_dem_Verbergen_des_ganzen_Bereichs_nicht_mehr_als_darueber() => Check("""
        showStats();
        xstate();
        eq(keysOf('tools'), ['Read', 'Bash', 'Grep'], 'Ausgang');
        tbl('tools').fire('pointerenter');
        tabS.fire('click', { detail: 1 });   // der Bereich verschwindet, kein pointerleave
        advance(1000);
        const tools = TOOLS().map(r => (r[3] === 'Bash' ? t(0, D0, 'tool', 'Bash', 3, 9000) : r));
        xstate({ tools: [...tools, t(0, D0, 'tool', 'Edit', 1, 20000)] });
        tabX.fire('click', { detail: 1 });
        eq(keysOf('tools'), ['Edit', 'Bash', 'Read', 'Grep'], 'nach Verbrauch geordnet, nicht von der alten Maus gehalten');
        onlyAllowed();
        """);

    [Fact]   // Fix 3, Punkt 5: das Freigeben der Maus beim Verbergen der Tabelle löst kein zweites Zeichnen aus (je Zeichnen ein Lesen des Fokus)
    public void Freigeben_der_Maus_loest_kein_zweites_Zeichnen_aus() => Check("""
        showStats();
        xstate();
        let reads = 0;
        let cur = document.activeElement;
        Object.defineProperty(document, 'activeElement', { configurable: true, get() { reads++; return cur; }, set(v) { cur = v; } });
        const measure = hover => {
          if (hover) tbl('tools').fire('pointerenter');
          reads = 0;
          rowEl('s:' + G(3)).fire('click', { detail: 1 });   // Sitzung ohne Zahlen: der Inhalt wird verborgen, kein pointerleave
          const n = reads;
          rowEl('all').fire('click', { detail: 1 });
          advance(1000);
          return n;
        };
        const without = measure(false);
        const withHover = measure(true);
        eq(without > 0, true, 'Zählung funktioniert');
        eq(withHover, without, 'mit der Maus über der Tabelle genau so viele Zeichnungen wie ohne');
        onlyAllowed();
        """);

    [Fact]   // Fix 3, Punkt 7: Zeilen mit Gewicht unbekannt tragen die Rohzeile (Modelle), mit denselben Zahlen wie die Spalten
    public void Rohzeile_bei_Gewicht_unbekannt() => Check($$"""
        {{RawHelpers}}
        showStats();
        xstate({ usage: [...USAGE(), u(1, D1, 'all', 'main', NEU, 150, { i: 3 * M1, r: 9 * M1 }), u(1, D1, 'effort', 'high', NEU, 150, { i: 3 * M1, r: 9 * M1 })] });
        const tr = trs('models').find(r => r.dataset.key === NEU);
        eq(tr !== undefined, true, 'Zeile da');
        eq([walk(tr, x => cls(x, 'wb-stattab__raw')).length, rawTxt(rawOf(tr)), cell('models', NEU, 'share')], [1, rawWant(tr), 'Gewicht unbekannt'], 'Rohzeile mit Zahlen, Marke statt Anteil');
        onlyAllowed();
        """);

    [Fact]   // Fix 3, Punkt 7: Kindzeilen der MCP-Server (geschätzte Liste) tragen keine Rohzeile und keine Token-Spalten
    public void Kindzeilen_der_MCP_Server_ohne_Rohzeile() => Check("""
        showStats();
        xstate();
        btn('mcp', { key: 'context7' }).fire('click', { detail: 1 });
        const child = trs('mcp').find(r => r.dataset.key === 'context7/docs');
        eq(child !== undefined, true, 'Kindzeile da');
        eq([walk(tbl('mcp'), n => cls(n, 'wb-stattab__raw') || cls(n, 'wb-stattab__c-tok')).length, tbl('mcp').className.includes('--r')], [0, false], 'keine Rohzeile, keine Token-Spalten');
        onlyAllowed();
        """);

    [Fact]   // gibt das Zeichnen selbst die Maus frei (die Tabelle unter dem Zeiger verschwindet), ordnet ein
             // Zeichnen danach die übrigen Listen nach Verbrauch – auch wenn danach keine neuen Daten kommen
    public void Freigeben_mitten_im_Zeichnen_ordnet_danach_nach_Verbrauch() => Check("""
        showStats();
        xstate();
        eq(keysOf('skills'), ['review', 'design'], 'Ausgang');
        tbl('tools').fire('pointerenter');
        advance(1000);
        const rest = TOOLS().filter(r => r[2] !== 'tool').map(r => (r[2] === 'skill' && r[3] === 'design' && r[0] === 0 ? t(0, D0, 'skill', 'design', 3, 9000) : r));
        xstate({ tools: rest });
        advance(1000);
        eq(tbl('tools'), null, 'die Tabelle unter dem Zeiger ist weg');
        eq(keysOf('skills'), ['design', 'review'], 'danach nach Verbrauch, nicht mehr gehalten');
        onlyAllowed();
        """);
}
