// LinksTests.cs – Tests für links.js (shouldActivateLink, WEB_LINK_PATTERN, linkTooltip, findPathCandidates, linkActionText)
// Zweck: prüft, wann ein Klick einen Link öffnet: nur Strg+Klick mit der linken
//        Taste; hat Claude Mausmeldungen angefordert, behandelt Claude den Klick (kein doppeltes Öffnen), außer mit
//        Umschalt – dann sendet xterm.js keine Mausmeldung (gleiche Bedingung wie beim Rechtsklick). Dazu die
//        erkannten Klartext-Links (Muster des Web-Links-Addons, ergänzt um file:/// ohne Host – das Muster von
//        Windows Terminal kennt file://, den Host sperrt UrlPolicy) und der Text des Tooltips. Geöffnet wird nie im JS: Der Host prüft mit UrlPolicy.
//        Vorrang von Strg+Klick im Mausmodus (nur die reine Funktion), Pfade
//        als Klartext erkennen und die Hinweistexte.
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class LinksTests
{
    private const string Clicks = """
        function click(fields) {
          return { type: 'mouseup', button: 0, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, ...fields };
        }
        function found(text) {
          const m = new RegExp(WEB_LINK_PATTERN.source, 'g');
          return [...text.matchAll(m)].map(x => x[0]);
        }
        """;

    private static void Check(string body) => JsModule.Load("links.js").Check(Clicks + "\n" + body);

    [Fact]
    public void Link_nur_mit_Strg() => Check("""
        eq(shouldActivateLink(click({ ctrlKey: true }), false), true, 'Strg+Klick');
        eq(shouldActivateLink(click(), false), false, 'Klick ohne Strg');
        eq(shouldActivateLink(click({ altKey: true }), false), false, 'Alt+Klick');
        eq(shouldActivateLink(click({ shiftKey: true }), false), false, 'Umschalt+Klick');
        eq(shouldActivateLink(click({ ctrlKey: true, shiftKey: true }), false), true, 'Strg+Umschalt+Klick (WT prüft nur Strg)');
        eq(shouldActivateLink(null, false), false, 'kein Ereignis');
        """);

    [Fact]
    public void Link_nicht_bei_Mausverfolgung() => Check("""
        // E19: Im Vollbildmodus behandelt Claude Strg+Klick selbst; xterm.js hat die Mausmeldung schon gesendet.
        // Rückfall ohne Vorrang (precedence false, TA9): Claude behandelt Strg+Klick im Vollbild.
        eq(shouldActivateLink(click({ ctrlKey: true }), true, false), false, 'Strg+Klick im Mausmodus ohne Vorrang');
        eq(shouldActivateLink(click(), true, false), false, 'Klick im Mausmodus ohne Vorrang');
        """);

    [Fact]
    public void Link_bei_Mausverfolgung_mit_Umschalt() => Check("""
        // Mit Umschalt sendet xterm.js keine Mausmeldung (shouldForceSelection); dann öffnet das Cockpit.
        eq(shouldActivateLink(click({ ctrlKey: true, shiftKey: true }), true, false), true, 'Strg+Umschalt+Klick im Mausmodus');
        """);

    [Fact]
    public void Vorrang_Strg_Klick_im_Mausmodus() => Check("""
        // TA9: Mit Vorrang (Standard) bekommt das Cockpit Strg+Klick auf einen erkannten Link auch im Vollbild.
        eq(shouldActivateLink(click({ ctrlKey: true }), true), true, 'Standard: Vorrang');
        eq(shouldActivateLink(click({ ctrlKey: true }), true, true), true, 'Strg+Klick im Mausmodus mit Vorrang');
        eq(shouldActivateLink(click({ ctrlKey: true }), true, false), false, 'ohne Vorrang geht der Klick an Claude');
        eq(shouldActivateLink(click(), true, true), false, 'einfacher Klick nie');
        eq(shouldActivateLink(click({ shiftKey: true }), true, true), false, 'Umschalt+Klick nie');
        eq(shouldActivateLink(click({ ctrlKey: true, button: 2 }), true, true), false, 'nur die linke Taste');
        eq(shouldActivateLink(click({ ctrlKey: true }), false, true), true, 'ohne Mausmodus wie bisher');
        """);

    [Fact]
    public void URLs_bis_32768_Zeichen_gehen_an_den_Host_nur_Pfadtext_bis_1024() => Check("""
        // R-RB2: Auf main ging jeder Link als open-link ohne Längengrenze an den Host; terminal-link-open nimmt URLs wie dieses.
        const url = 'https://example.com/?q=' + 'a'.repeat(1500 - 23);
        eq(url.length, 1500, 'Prüf-URL');
        eq(canOpenUri(url), true, 'URL mit 1500 Zeichen');
        eq(canOpenUri('a'.repeat(MAX_URI_CHARS)), true, 'genau an der Grenze');
        eq(canOpenUri('a'.repeat(MAX_URI_CHARS + 1)), false, 'ein Zeichen darüber');
        eq(canOpenUri(''), false, 'leer');
        eq(canOpenUri(undefined), false, 'keine Zeichenkette');
        eq(MAX_URI_CHARS, 32768, 'wie WebMessageParser.MaxUriChars');
        eq(MAX_PATH_CANDIDATE, 1024, 'Pfadtext bleibt bei 1024');
        """);

    [Fact]
    public void Link_nur_mit_linker_Taste() => Check("""
        // xterm.js ruft activate beim mouseup jeder Taste; WT öffnet nur mit der linken (PointerPressed).
        eq(shouldActivateLink(click({ ctrlKey: true, button: 2 }), false), false, 'Strg+Rechtsklick');
        eq(shouldActivateLink(click({ ctrlKey: true, button: 1 }), false), false, 'Strg+Mittelklick');
        """);

    [Fact]
    public void Erkannte_Links_wie_Windows_Terminal() => Check("""
        eq(found('Siehe https://example.com/a?b=1&c=2#x.'), ['https://example.com/a?b=1&c=2#x'], 'https, Punkt am Ende gehört nicht dazu');
        eq(found('(http://localhost:8080/pfad)'), ['http://localhost:8080/pfad'], 'http in Klammern');
        eq(found('Datei: file:///C:/Users/a/bericht.md, fertig'), ['file:///C:/Users/a/bericht.md'], 'file:// wie WT');
        eq(found('https://de.wikipedia.org/wiki/Größe'), ['https://de.wikipedia.org/wiki/Größe'], 'Umlaute im Pfad');
        eq(found('ftp://example.com/x javascript:alert(1) C:\\x\\y.txt mailto:a@b.de www.example.com'), [],
           'nichts, was der Host nicht öffnet, und keine Pfade ohne Schema');
        eq(found('a https://x.de b https://y.de'), ['https://x.de', 'https://y.de'], 'zwei Links');
        """);

    [Fact]
    public void File_Links_nur_ohne_Host() => Check("""
        // Review Task 11, K4: UrlPolicy sperrt file: mit Host oder UNC (Pfadregel, Spezifikation 7); ein unterstrichener
        // Link, der nichts tut, wäre irreführend (wie ftp). Claude gibt lokale Dateien als file:///C:/… aus (8.3).
        eq(found('a file:///C:/x/y.txt b'), ['file:///C:/x/y.txt'], 'Laufwerkspfad');
        eq(found('FILE:///D:/a'), ['FILE:///D:/a'], 'Großschreibung');
        eq(found('file://server/share/a.txt'), [], 'mit Host');
        eq(found('file://localhost/C:/x'), [], 'auch localhost');
        eq(found('file:////server/share/a.txt'), [], 'UNC mit vier Schrägstrichen');
        eq(found('file:///\\\\server\\share\\a.txt'), [], 'UNC mit Rückstrichen');
        """);

    [Fact]
    public void Tooltip_zeigt_das_Ziel() => Check("""
        eq(linkTooltip('https://example.com/'), 'https://example.com/\nStrg+Klick öffnet den Link', 'Ziel und Hinweis');
        const long = 'https://example.com/' + 'a'.repeat(400);
        const tip = linkTooltip(long);
        eq(tip.split('\n')[0].length, 300, 'langes Ziel auf 300 Zeichen gekürzt');
        eq(tip.split('\n')[0].endsWith('…'), true, 'mit Auslassungszeichen');
        eq(linkTooltip(undefined), 'Strg+Klick öffnet den Link', 'ohne Ziel nur der Hinweis');
        """);

    [Fact]
    public void Tooltip_mit_Aktion() => Check("""
        eq(linkTooltip('docs/a.md', 'Strg+Klick öffnet die Vorschau'), 'docs/a.md\nStrg+Klick öffnet die Vorschau', 'Ziel und Aktion');
        eq(linkTooltip('file:///C:/x', null), 'file:///C:/x', 'null: nur das Ziel');
        eq(linkTooltip('https://example.com/'), 'https://example.com/\nStrg+Klick öffnet den Link', 'ohne Aktion: der alte Hinweis');
        """);

    [Fact]
    public void Art_nach_Adresse() => Check("""
        eq(linkKindOfUri('https://claude.ai/artifact/abc'), 'artifact', 'Artefakt');
        eq(linkKindOfUri('https://claude.ai/code/artifact/abc'), 'artifact', 'Artefakt in Claude Code');
        eq(linkKindOfUri('https://claude.ai/chat/1'), 'browser', 'anderer Link von claude.ai');
        eq(linkKindOfUri('http://localhost:8080/'), 'browser', 'http');
        eq(linkKindOfUri('file:///C:/a.md'), 'file', 'file:');
        eq(linkKindOfUri('mailto:a@b.de'), null, 'sonst nichts');
        eq(linkKindOfUri(undefined), null, 'kein Text');
        """);

    [Fact]
    public void Hinweistexte_nach_TA11() => Check("""
        eq(linkActionText('markdown', {}), 'Strg+Klick öffnet die Vorschau', 'Markdown');
        eq(linkActionText('artifact', { artifactsInApp: true }), 'Strg+Klick öffnet in der Anzeige claude.ai', 'Artefakt mit Anzeige');
        eq(linkActionText('artifact', { artifactsInApp: false }), 'Strg+Klick öffnet im Browser', 'Artefakt ohne Anzeige');
        eq(linkActionText('browser', {}), 'Strg+Klick öffnet im Browser', 'http(s)');
        eq(linkActionText('folder', {}), 'Strg+Klick öffnet den Ordner im Explorer', 'Ordner');
        eq(linkActionText('file', { fileAction: 'editor' }), 'Strg+Klick öffnet im Editor', 'Datei, Editor');
        eq(linkActionText('file', { fileAction: 'explorer' }), 'Strg+Klick öffnet im Explorer', 'Datei, Explorer');
        eq(linkActionText('file', {}), 'Strg+Klick öffnet im Editor', 'Datei, Standard');
        eq(linkActionText('unbekannt', {}), 'Strg+Klick öffnet den Link', 'Rückfall');
        """);

    [Fact]
    public void Hinweistexte_ohne_Vorrang_im_Vollbild() => Check("""
        // Rückfall TA9: Im Vollbild öffnet Strg+Umschalt+Klick; ohne Vollbild bleibt es bei Strg+Klick.
        eq(linkActionText('markdown', { precedence: false }), 'Strg+Umschalt+Klick öffnet die Vorschau', 'ohne Vorrang, Vollbild');
        eq(linkActionText('markdown', { precedence: false, fullscreen: true }), 'Strg+Umschalt+Klick öffnet die Vorschau', 'ausdrücklich Vollbild');
        eq(linkActionText('markdown', { precedence: false, fullscreen: false }), 'Strg+Klick öffnet die Vorschau', 'ohne Vorrang, aber kein Vollbild');
        eq(linkActionText('folder', { precedence: true, fullscreen: true }), 'Strg+Klick öffnet den Ordner im Explorer', 'mit Vorrang im Vollbild');
        eq(linkActionText('browser', { precedence: false }), 'Strg+Umschalt+Klick öffnet im Browser', 'Browser');
        """);

    [Fact]
    public void Pfade_im_Satz() => Check("""
        const texts = s => findPathCandidates(s).map(c => c.text);
        eq(texts('Plan unter docs/plan.md.'), ['docs/plan.md'], 'Punkt am Ende gehört nicht dazu');
        eq(texts('Read(src/App.cs)'), ['src/App.cs'], 'in Klammern');
        eq(texts('README.md'), ['README.md'], 'nur Name mit Endung');
        eq(texts('Siehe Übersicht.md und Prüfung_2.txt.'), ['Übersicht.md', 'Prüfung_2.txt'], 'Umlaute im Namen ohne Trenner (Review Task 6, K3)');
        eq(texts('Plan in Übersicht/Prüfung.md'), ['Übersicht/Prüfung.md'], 'Umlaute mit Trenner');
        eq(texts('siehe src\\App.cs, dann docs/b.md;'), ['src\\App.cs', 'docs/b.md'], 'Rückstrich, Komma, Semikolon');
        eq(texts('C:\\Users\\a\\b.md und C:/x/y.txt!'), ['C:\\Users\\a\\b.md', 'C:/x/y.txt'], 'absolut');
        eq(texts('src/App.cs:42 und src/App.cs:42:7: Fehler'), ['src/App.cs:42', 'src/App.cs:42:7'], 'Zeile und Spalte, Doppelpunkt danach weg');
        eq(texts('./a/b.md und ../c.md'), ['./a/b.md', '../c.md'], 'relative Anfänge');
        eq(texts('src/'), ['src/'], 'Ordner mit Schrägstrich');
        """);

    [Fact]
    public void Lage_der_Pfade() => Check("""
        const c = findPathCandidates('Plan unter docs/plan.md.');
        eq(c.map(x => [x.text, x.start, x.end]), [['docs/plan.md', 11, 23]], 'Text, Anfang, Ende (ohne den Punkt)');
        const q = findPathCandidates('(a) `F:\\Meine Projekte\\a.md` ok');
        eq(q.map(x => [x.text, x.start, x.end]), [['F:\\Meine Projekte\\a.md', 5, 27]], 'Backticks: ganzer Pfad, Lage ohne die Backticks');
        """);

    [Fact]
    public void Pfade_mit_Leerzeichen_nur_in_Anführungszeichen() => Check("""
        const texts = s => findPathCandidates(s).map(c => c.text);
        eq(texts('"F:\\Meine Projekte\\Prüfung.md"'), ['F:\\Meine Projekte\\Prüfung.md'], 'Anführungszeichen');
        eq(texts("'docs/mein plan.md' fertig"), ['docs/mein plan.md'], 'einfache Anführungszeichen, relativ');
        eq(texts('`F:\\Meine Projekte\\a.md`'), ['F:\\Meine Projekte\\a.md'], 'Backticks');
        // Ohne Anführungszeichen endet der Kandidat am Leerzeichen (der Host findet dann nichts: kein falscher Treffer).
        eq(texts('F:\\Meine Projekte\\a.md'), ['F:\\Meine', 'Projekte\\a.md'], 'am Leerzeichen geschnitten');
        eq(texts("it's a docs/x.md, isn't it"), ['docs/x.md'], 'Apostroph ist kein Anführungszeichen');
        eq(texts("'diese Datei README.md'"), ['README.md'], 'Anführungszeichen ohne Pfad: die Wörter einzeln');
        """);

    [Fact]
    public void Keine_Pfade() => Check("""
        const texts = s => findPathCandidates(s).map(c => c.text);
        eq(texts('Siehe https://example.com/a/b.md und http://localhost:8080/x.html.'), [], 'URLs');
        eq(texts('Datei: file:///C:/Users/a/bericht.md fertig'), [], 'file:-Link');
        eq(texts('ftp://example.com/x.txt mailto:a@b.de'), [], 'andere Schemata');
        eq(texts('Das ist ein Satz ohne Pfad, nur Wörter und Zahlen 12 3.5 10:30.'), [], 'Wörter ohne Trenner und Endung');
        eq(texts('e.g. oder z.B. und 1/2 und 24/7'), [], 'Abkürzungen und Brüche');
        eq(texts('/focus und /tui fullscreen'), [], 'Befehle mit führendem Schrägstrich');
        eq(texts('\\\\server\\share\\a.md'), [], 'UNC');
        eq(texts('a.b@c.de'), [], 'E-Mail');
        eq(texts('C:\\'), [], 'Laufwerk allein');
        eq(texts(''), [], 'leer');
        eq(texts(undefined), [], 'kein Text');
        """);

    // Tooltips der Links englisch („Ctrl+click …“); Muster, Vorrang und Tasten bleiben unverändert.
    [Fact]
    public void Links_englisch() => JsModule.LoadWithQuery("?lang=en", "links.js").Check(Clicks + """
        eq(linkTooltip('https://example.com/'), 'https://example.com/\nCtrl+click opens the link', 'Ziel und Hinweis');
        eq(linkTooltip(undefined), 'Ctrl+click opens the link', 'ohne Ziel');
        eq(linkActionText('markdown', {}), 'Ctrl+click opens the preview', 'Markdown');
        eq(linkActionText('artifact', { artifactsInApp: true }), 'Ctrl+click opens in the claude.ai view', 'Artefakt mit Anzeige');
        eq(linkActionText('artifact', { artifactsInApp: false }), 'Ctrl+click opens in the browser', 'Artefakt ohne Anzeige');
        eq(linkActionText('browser', {}), 'Ctrl+click opens in the browser', 'Browser');
        eq(linkActionText('folder', {}), 'Ctrl+click opens the folder in Explorer', 'Ordner');
        eq(linkActionText('file', { fileAction: 'explorer' }), 'Ctrl+click opens in Explorer', 'Datei im Explorer');
        eq(linkActionText('file', {}), 'Ctrl+click opens in the editor', 'Datei im Editor');
        eq(linkActionText('other', {}), 'Ctrl+click opens the link', 'sonst');
        eq(linkActionText('browser', { precedence: false }), 'Ctrl+Shift+click opens in the browser', 'ohne Vorrang im Vollbild');
        eq(shouldActivateLink(click({ ctrlKey: true }), false), true, 'Strg+Klick wirkt wie auf Deutsch');
        """);
}
