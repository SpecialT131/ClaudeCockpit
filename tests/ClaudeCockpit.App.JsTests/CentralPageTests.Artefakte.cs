// CentralPageTests.Artefakte.cs – Teil der Tests der Seite der Zentrale: Kurzform „Artefakte“ der Detailseite, Artefakt-Links aus Texten
//                                 und „Kennung kopieren“
// Zweck: prüft im Schein-DOM, dass „Alle Projekte“, die Projektseite und die Seite einer Sitzung nach den Tabellen und vor der Kurzform
//        „Aufgaben“ die höchstens drei jüngsten Artefakte ihres Umfangs und Zeitraums zeigen (ohne gelöschte, „Willkommen“ ohne
//        Kurzform), dass ein Titel das Artefakt im Bereich „Artefakte“ wählt (Fokus auf seine Zeile) und „Alle ‹n› Artefakte zeigen“
//        den Bereich wechselt; dass jeder Artefakt-Link aus „Letzte Nachrichten“ als open-link an den Host geht; und dass „Kennung kopieren“ ↔ „Kopiert“ die Breite hält,
//        mit Status neben dem Knopf. Zeitzone der Engine Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10 Ortszeit.
// Stand: 2026-11-24

namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    private static void CheckArt(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-artifacts-format.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + CentralArtifactsTests.Rig + ArtRig + body);

    private static void CheckArtWithMarkdown(string body)
    {
        var js = JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
            "central-artifacts-format.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        js.Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + CentralArtifactsTests.Rig + ArtRig + body);
    }

    private const string ArtRig = """
        const digest = () => one(view(), 'wb-artdigest') ?? null;
        const drows = () => (digest() ? byClass(digest(), 'wb-artdigest__row').map(r => [text(r, 'wb-artdigest__title'), text(r, 'wb-artdigest__meta')]) : null);
        const dhead = () => { const h = byId('central-h-artifacts'); return h ? text(h, 'wb-h2__text') : null; };
        const slots = () => view().children.map(n => n.className).filter(c => c.startsWith('wb-slot'));

        """;

    [Fact]   // Kurzform auf „Alle Projekte“, Projektseite und Seite der Sitzung, vor „Aufgaben“; keine auf „Willkommen“
    public void Kurzform_Artefakte_auf_Alle_Projekte_Projektseite_und_Sitzung_vor_Aufgaben() => CheckArt("""
        open();
        config();
        projects();
        eq([view().dataset.view, digest()], ['all', null], 'vor dem ersten central-artifacts kein Abschnitt');
        astate(ARTS());
        eq([dhead(), drows()], ['Artefakte', [['Zentrale – Mockup', 'Alpha · geändert 11:55'], ['Farbpalette Werkbank', 'Alpha · von dir verlinkt 11:53'],
          ['Ohne Ordner', 'Ordner unbekannt · neu 07:00']]], 'Alle Projekte: die drei jüngsten mit Projekt, ohne gelöschte');
        eq([act('artifacts-all').textContent, digest().tagName, digest().getAttribute('aria-labelledby'), byId('central-h-artifacts').tagName],
          ['Alle 4 Artefakte zeigen', 'UL', 'central-h-artifacts', 'H2'], 'Textknopf mit Zahl, Liste unter h2');
        eq(slots().slice(-2), ['wb-slot wb-slot--artifacts', 'wb-slot wb-slot--tasks'], 'nach den Tabellen, vor der Kurzform „Aufgaben“ (G4 a)');
        eq(byClass(digest(), 'wb-artdigest__icon').map(n => [n.textContent, n.getAttribute('aria-hidden')]),
          [['\uE7C3', 'true'], ['\uE7C3', 'true'], ['\uE70B', 'true']], 'Symbol der Art (4.13), nur fürs Auge');
        rowEl(PK).fire('click', { detail: 1 });
        eq([view().dataset.view, dhead(), drows(), act('artifacts-all').textContent],
          ['project', 'Artefakte in diesem Projekt', [['Zentrale – Mockup', 'geändert 11:55'], ['Farbpalette Werkbank', 'von dir verlinkt 11:53']],
            'Im Bereich „Artefakte“ zeigen'], 'Projektseite: nur seine, ohne Projektnamen; alle gezeigt → „Im Bereich „Artefakte“ zeigen“ (UX-K6)');
        const t0 = walk(digest(), n => n.tagName === 'BUTTON' && n.dataset.act === 'artifact-show')[0];
        eq([t0.getAttribute('aria-describedby') !== null, byId(t0.getAttribute('aria-describedby')) === byClass(digest(), 'wb-artdigest__meta')[0]], [true, true],
          'der Titelknopf nennt Bezug und Zeit über aria-describedby (UX-K6)');
        eq(slots().slice(-2), ['wb-slot wb-slot--artifacts', 'wb-slot wb-slot--tasks'], 'Projektseite: vor „Aufgaben“');
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq([view().dataset.view, dhead(), drows(), act('artifacts-all').textContent],
          ['session', 'Artefakte dieser Sitzung', [['Farbpalette Werkbank', 'von dir verlinkt 11:53']], 'Im Bereich „Artefakte“ zeigen'],
          'Seite der Sitzung (gleiche Regel): genau ihre Bezüge; bei einem einzigen „Im Bereich „Artefakte“ zeigen“');
        eq(slots().slice(-1), ['wb-slot wb-slot--artifacts'], 'am Ende der Seite der Sitzung (wie im Mockup)');
        rowEl('s:' + G(2)).fire('click', { detail: 1 });
        eq(drows(), [['Zentrale – Mockup', 'geändert 11:55'], ['Farbpalette Werkbank', 'geändert 08:25']], 'Sitzung mit zwei Artefakten');
        rowEl('all').fire('click', { detail: 1 });
        eq(act('artifacts-all').textContent, 'Alle 4 Artefakte zeigen', 'drei von vier gezeigt: „Alle 4 …“');
        byId('central-period').children.find(b => b.dataset.value === 'today').fire('click', {});
        eq([drows().length, act('artifacts-all').textContent], [3, 'Im Bereich „Artefakte“ zeigen'],
          'Zeitraum wirkt (Beta-Notizen von gestern fällt weg); alle drei gezeigt');
        astate(ARTS().map(a => ({ ...a, deleted: true })));
        eq(digest(), null, 'nur gelöschte: kein Abschnitt');
        state([], { folders: [] });
        astate(ARTS());
        eq([view().dataset.view, digest()], ['welcome', null], '„Willkommen“ ohne Kurzform');
        onlyAllowed();
        """);

    [Fact]   // 4.15: Titel wählt das Artefakt im Bereich „Artefakte“ (Fokus auf seine Zeile); „Alle ‹n› Artefakte zeigen“ wechselt den Bereich
    public void Kurzform_Titel_waehlt_das_Artefakt_und_Alle_zeigen_wechselt_den_Bereich() => CheckArt("""
        open();
        config();
        projects();
        astate(ARTS());
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const selects = count('central-select');
        const title = walk(digest(), n => n.tagName === 'BUTTON' && n.dataset.act === 'artifact-show')[0];
        eq([title.className, title.dataset.key, title.getAttribute('title')], ['wb-linkbtn wb-artdigest__title', 'k-farb', 'Farbpalette Werkbank'], 'Titel als Textknopf');
        title.focus();
        title.fire('click', { detail: 1 });
        eq([last('central-area'), paneA.hidden, arow('a:k-farb').getAttribute('aria-selected'), document.activeElement === arow('a:k-farb'), count('central-select') - selects],
          [{ type: 'central-area', area: 'artifacts' }, false, 'true', true, 0], 'Bereich „Artefakte“, das Artefakt gewählt, Fokus auf seiner Zeile, Auswahl links bleibt');
        tabS.fire('click', { detail: 1 });
        rowEl(PK).fire('click', { detail: 1 });
        const all = act('artifacts-all');
        all.focus();
        press(all, 'Enter');
        press(all, 'Enter', { repeat: true });
        eq([last('central-area').area, paneA.hidden, document.activeElement === tabA, count('central-area')], ['artifacts', false, true, 3],
          '„Alle 2 Artefakte zeigen“: Bereich gewechselt, Fokus auf dem Reiter, gehalten einmal');
        tabS.fire('click', { detail: 1 });
        const more = astate(ARTS().map(a => (a.key === 'k-mock' ? { ...a, title: 'Mockup, neu' } : a)));
        eq(drows()[0][0], 'Mockup, neu', 'ein neuer Stand von central-artifacts zeichnet die Kurzform nach');
        onlyAllowed();
        """);

    [Fact]   // jeder Artefakt-Link aus „Letzte Nachrichten“ geht als open-link an den Host – auch bei eingeschalteter Anzeige,
             // auch bekannt, unbekannt oder gelöscht; kein Satz, kein Knopf „Im Bereich zeigen“
    public void Link_aus_Letzte_Nachrichten_geht_immer_als_open_link() => CheckArtWithMarkdown("""
        open({ markdownit });
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        projects();
        astate(ARTS());
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        act('messages').fire('click', { detail: 1 });
        host('central-messages', { sessionId: RUN, error: null, items: [{ role: 'assistant', at: iso(0),
          text: 'Siehe [Farben](https://claude.ai/artifact/k-farb), [Mockup](https://claude.ai/artifact/k-mock/?x=1), [X](https://claude.ai/artifact/unbekannt) und [W](https://claude.ai/artifact/k-weg).' }] });
        const links = walk(view(), n => n.className && n.className.split(' ').includes('md-link'));
        const before = sent().length;
        for (const l of links) l.fire('click', { detail: 1 });
        press(links[0], 'Enter');
        eq([sent().slice(before).filter(m => m.type !== 'log'), toastTexts().length, byClass(toasts, 'banner__action').length],
          [[{ type: 'open-link', uri: 'https://claude.ai/artifact/k-farb' }, { type: 'open-link', uri: 'https://claude.ai/artifact/k-mock/?x=1' },
            { type: 'open-link', uri: 'https://claude.ai/artifact/unbekannt' }, { type: 'open-link', uri: 'https://claude.ai/artifact/k-weg' },
            { type: 'open-link', uri: 'https://claude.ai/artifact/k-farb' }], 0, 0],
          'jeder Link: open-link mit der Adresse, wie sie im Text steht; keine Meldung, kein Knopf');
        config({}, { sidebar: { artifactsInApp: false, tasksMcp: false } });
        const again = sent().length;
        links[0].fire('click', { detail: 1 });
        eq(sent().slice(again).map(m => m.type), ['open-link'], 'Anzeige aus: ebenso');
        onlyAllowed();
        """);

    [Fact]   // kein Satz inAppHint, kein Hinweis zu Links, kein Banner „Im Bereich zeigen“ im Quelltext der Seite
    public void Kein_Satz_inAppHint_und_kein_Banner_Im_Bereich_zeigen()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "ClaudeCockpit.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var js = Path.Combine(dir, "src", "ClaudeCockpit.App", "wwwroot", "js");
        var all = string.Concat(new[] { "central-page.js", "central-artifacts-format.js", "central-artifacts-detail.js", "central-artifacts-view.js", "central-artifacts.js" }
            .Select(f => File.ReadAllText(Path.Combine(js, f))));
        foreach (var gone in new[] { "inAppHint", "INAPP_HINT_ID", "artifactLinkHint", "artifactKeyOfLink", "noView", "artifact-period-all", "Die Zentrale hat noch keine Anzeige" })
            Assert.DoesNotContain(gone, all, StringComparison.Ordinal);
        var page = File.ReadAllText(Path.Combine(js, "central-page.js"));
        Assert.DoesNotContain("bannerBar.show('info', hint", page, StringComparison.Ordinal);
    }

    [Fact]   // ein Artefakt hinter der Seitengrenze von 200 Zeilen wird gezeichnet und bekommt den Fokus (hier über die Kurzform)
    public void Kurzform_Titel_hinter_der_Seitengrenze_zeichnet_die_Zeile() => CheckArt("""
        open();
        config({ artifactsSort: 'name' }, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        projects();
        const many = [];
        for (let i = 0; i < 450; i++) many.push(art('n' + String(i).padStart(3, '0'), { title: 'Viele ' + String(i).padStart(3, '0') }));
        many[449] = art('n449', { title: 'Viele 449', refs: [aref(RUN, 'updated', loc(21, '12:00'))] });   // das jüngste, nach dem Namen das letzte
        astate(many);
        tabA.fire('click', { detail: 1 });
        eq(arow('a:n449'), null, 'nach dem Namen liegt es hinter der Grenze');
        tabS.fire('click', { detail: 1 });
        rowEl('all').fire('click', { detail: 1 });
        const title = walk(digest(), n => n.tagName === 'BUTTON' && n.dataset.act === 'artifact-show')[0];
        eq(title.dataset.key, 'n449', 'die Kurzform zeigt es zuerst (jüngster Bezug)');
        title.fire('click', { detail: 1 });
        eq([arow('a:n449') !== null, arow('a:n449') && arow('a:n449').getAttribute('aria-selected'), arow('a:n449') && document.activeElement === arow('a:n449')],
          [true, 'true', true], 'die Zeile ist gezeichnet, gewählt und hat den Fokus');
        onlyAllowed();
        """);

    [Fact]   // der Abstand des leeren Satzes der Übersicht steht in central.css, aus dem Token (≥ 32 px)
    public void Leerer_Satz_der_Uebersicht_hat_Abstand_aus_dem_Token()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "ClaudeCockpit.slnx"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var css = File.ReadAllText(Path.Combine(dir, "src", "ClaudeCockpit.App", "wwwroot", "css", "central.css"));
        Assert.Matches(@"\.wb-empty-text--below\s*\{\s*margin-top:\s*var\(--wb-space-8\);\s*\}", css);
    }

    [Fact]   // „Kennung kopieren“ ↔ „Kopiert“ in fester Breite, Status neben dem Knopf
    public void Kennung_kopieren_feste_Breite_und_Status_neben_dem_Knopf() => CheckArt("""
        open();
        config();
        projects();
        rowEl('s:' + G(2)).fire('click', { detail: 1 });
        const copy = act('copy');
        const swap = one(copy, 'wb-btn__swap');
        eq([swap !== undefined, text(swap, 'wb-btn__label'), text(swap, 'wb-btn__sizer'), one(swap, 'wb-btn__sizer').getAttribute('aria-hidden'),
            one(copy, 'wb-btn__label').getAttribute('aria-live')], [true, 'Kennung kopieren', 'Kennung kopieren', 'true', null],
          'Wort und Platzhalter des längeren Worts in derselben Zelle, kein aria-live am Knopf');
        const status = byId('central-copy-status');
        eq([status.getAttribute('role'), status.className, status.parentNode === one(view(), 'wb-actions'), status.textContent], ['status', 'visually-hidden', true, ''],
          'unsichtbarer Status neben dem Knopf, leer');
        copy.fire('click', { detail: 1 });
        eq([last('central-copy-id'), label(act('copy')), text(act('copy'), 'wb-icon'), byId('central-copy-status').textContent, act('copy') === copy],
          [{ type: 'central-copy-id', sessionId: G(2) }, 'Kopiert', '\uE73E', 'Kopiert', true], '„Kopiert“ mit Haken, angesagt nur im Status, derselbe Knopf');
        advance(2000);
        eq([label(act('copy')), byId('central-copy-status').textContent], ['Kennung kopieren', ''], 'nach 2 s wieder, Status leer');
        rowEl('all').fire('click', { detail: 1 });
        eq(byId('central-copy-status'), null, 'ohne „Kennung kopieren“ kein Status');
        """);
}
