// DetailMarkdownTests.cs – Tests für den Merkzettel von detail-markdown.js ohne Fenster
// Zweck: Der Merkzettel hält je Ansicht höchstens MEMO_LIMIT Einträge, die zuletzt benutzten; ein Treffer frischt auf, die
//        Ansichten zählen getrennt. Ein Treffer gilt nur bei gleichem Text und gleichen Zielen der Dateiangaben in Code. Die Einbindung in die Detailansicht
//        (Identität der Knoten, Neuaufbau nach neuen Workfiles) prüft AgentDetailTests.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class DetailMarkdownTests
{
    private static readonly string MarkdownItPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    private const string FakeInstance = """
        const rendered = [];
        const fake = { render: (text, options) => { rendered.push(text); return { text }; }, plainTitle: t => t, colorPending: () => false };
        const memo = createDetailMarkdown({ markdown: fake, schedule: () => {}, scope: () => null });

        """;

    [Fact]
    public void Merkzettel_haelt_die_zuletzt_benutzten() => JsModule.Load("detail-markdown.js").Check(FakeInstance + """
        eq(MEMO_LIMIT, 500, 'Grenze je Ansicht');
        for (let i = 0; i < 500; i++) memo.prepare('terminal', i, 't' + i, []);
        eq(rendered.length, 500, '500 Einträge aufbereitet');
        const zero = memo.prepare('terminal', 0, 't0', []);
        eq(rendered.length, 500, 'Treffer: nicht neu aufbereitet (frischt auf)');
        memo.prepare('history', 'result', 'r', []);
        memo.prepare('terminal', 500, 't500', []);
        rendered.length = 0;
        eq(memo.prepare('terminal', 0, 't0', []) === zero, true, 'kürzlich benutzt: bleibt, derselbe Eintrag');
        eq(rendered, [], 'ohne neues Aufbereiten');
        memo.prepare('terminal', 1, 't1', []);
        eq(rendered, ['t1'], 'der älteste ist verdrängt und wird neu aufbereitet');
        memo.prepare('history', 'result', 'r', []);
        eq(rendered, ['t1'], 'eine andere Ansicht zählt nicht mit');
        rendered.length = 0;
        memo.prepare('terminal', 2, 't2', []);
        eq(rendered, ['t2'], 't1 verdrängte t2');
        memo.prepare('terminal', 499, 't499', []);
        memo.prepare('terminal', '499', 't499', []);
        eq(rendered, ['t2'], 'ein Eintrag mitten in der Reihe bleibt; Schlüssel 499 und „499“ sind derselbe');
        memo.reset();
        memo.prepare('terminal', 499, 't499', []);
        eq(rendered, ['t2', 't499'], 'reset leert alles');
        """);

    // gleicher Text, aber eine neue Dateiliste – neu aufbereitet wird nur, wenn sich ein Ziel einer Dateiangabe in
    // Code ändert; ein Text ohne solche Angaben bleibt derselbe Eintrag.
    [Fact]
    public void Merkzettel_prueft_die_Ziele_der_Dateiangaben()
    {
        var js = JsModule.Load("detail-markdown.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        js.Check(AgentWindowDom.FakeDom + """
            const instance = createDetailMarkdownDom(markdownit, {});
            const memo = createDetailMarkdown({ markdown: instance, schedule: () => {}, scope: () => null });
            const files = [{ path: 'C:\\p\\src\\a.cs', relPath: 'src/a.cs' }];
            const withCode = memo.prepare('history', 2, 'Ich ändere `src/a.cs:3`.', []);
            const plain = memo.prepare('history', 3, 'Ohne Code.', []);
            eq(withCode.node.querySelectorAll('a.md-link--file').length, 0, 'ohne Workfile kein Link');
            const linked = memo.prepare('history', 2, 'Ich ändere `src/a.cs:3`.', files);
            eq([linked !== withCode, linked.node.querySelectorAll('a.md-link--file').length], [true, 1],
              'das Workfile kommt dazu: neu aufbereitet, mit Link');
            eq(memo.prepare('history', 3, 'Ohne Code.', files) === plain, true, 'Text ohne Dateiangabe: derselbe Eintrag');
            const more = [...files, { path: 'C:\\p\\b.cs', relPath: 'b.cs' }];
            eq(memo.prepare('history', 2, 'Ich ändere `src/a.cs:3`.', more) === linked, true,
              'eine fremde Datei mehr ändert kein Ziel: derselbe Eintrag');
            eq(memo.prepare('history', 2, 'Ich ändere `src/a.cs:3`.', []) !== linked, true, 'Datei wieder weg: neu (ohne Link)');
            """);
    }

    // der Hinweis über einem zu langen Text folgt der Sprache (Protokolltexte bleiben Deutsch).
    [Fact]
    public void Markdown_Rahmen_englisch()
    {
        var en = JsModule.LoadWithQuery("?lang=en", "detail-markdown.js");
        en.Check("""
            eq(TOO_LONG_NOTE, 'Shown as text – too long to format.', 'englisch');
            eq(/[äöüÄÖÜß„“]/.test(TOO_LONG_NOTE), false, 'kein deutsches Zeichen');
            """);
        JsModule.Load("detail-markdown.js").Check("""
            eq(TOO_LONG_NOTE, 'Als Text gezeigt – zu lang zum Aufbereiten.', 'deutsch wortgleich');
            """);
    }
}
