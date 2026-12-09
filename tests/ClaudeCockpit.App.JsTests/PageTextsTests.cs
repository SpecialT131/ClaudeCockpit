// PageTextsTests.cs – Tests für applyPageTexts und die Reihenfolge in createPageEntry (page-entry.js), pick.js
// Stand: 2026-12-05
namespace ClaudeCockpit.App.JsTests;

public sealed class PageTextsTests
{
    private const string Setup = """
        /** Schein-Element mit Attributen und Textinhalt; log hält die Reihenfolge der Schreibzugriffe. */
        function element(attrs, text, log) {
          const el = {
            attrs: Object.assign({}, attrs),
            getAttribute(name) { return Object.prototype.hasOwnProperty.call(this.attrs, name) ? this.attrs[name] : null; },
            setAttribute(name, value) { this.attrs[name] = value; if (log) log.push('attr:' + name); },
          };
          let content = text;
          Object.defineProperty(el, 'textContent', { get() { return content; }, set(v) { content = v; if (log) log.push('text'); } });
          return el;
        }
        function dom(elements, log) {
          const root = {};
          let lang;
          Object.defineProperty(root, 'lang', { get() { return lang; }, set(v) { lang = v; if (log) log.push('lang'); } });
          root.dataset = {};
          return { documentElement: root, querySelectorAll() { return elements; }, getElementById() { return null; },
                   addEventListener() {}, hasFocus() { return false; } };
        }
        """;

    private static void Check(string body) =>
        JsModule.Load("page-entry.js", "bridge.js", "page-errors.js", "theme.js", "locale.js", "texts/pick.js").Check(Setup + "\n" + body);

    [Fact]
    public void applyPageTexts_setzt_Text_und_Attribute() => Check("""
        const el = element({ 'data-t': 'menu.title', 'data-t-title': 'menu.tip', 'data-t-aria-label': 'menu.tip', 'data-t-placeholder': 'menu.hint', 'data-t-alt': 'menu.pic' }, 'Titel');
        applyPageTexts(dom([el]), { menu: { title: 'Settings', tip: 'Open', hint: 'Search…', pic: 'Logo' } });
        eq(el.textContent, 'Settings', 'Textinhalt');
        eq(el.attrs.title, 'Open', 'title');
        eq(el.attrs['aria-label'], 'Open', 'aria-label');
        eq(el.attrs.placeholder, 'Search…', 'placeholder');
        eq(el.attrs.alt, 'Logo', 'alt');
        """);

    [Fact]
    public void applyPageTexts_unbekannter_Schluessel_behaelt_den_deutschen_Text() => Check("""
        const a = element({ 'data-t': 'menu.fehlt' }, 'Einstellungen');
        const b = element({ 'data-t': 'gibtEsNicht.x' }, 'Anleitung');
        const c = element({ 'data-t': 'menu.group' }, 'Gruppe');
        const d = element({ 'data-t': 'menu.toString' }, 'Erbe');
        applyPageTexts(dom([a, b, c, d]), { menu: { group: { inner: 'x' } } });
        eq(a.textContent, 'Einstellungen', 'Schlüssel fehlt');
        eq(b.textContent, 'Anleitung', 'Bereich fehlt');
        eq(c.textContent, 'Gruppe', 'Wert ist keine Zeichenkette');
        eq(d.textContent, 'Erbe', 'geerbte Eigenschaft zählt nicht');
        applyPageTexts(dom([a]), undefined);
        eq(a.textContent, 'Einstellungen', 'ohne Texte');
        """);

    [Fact]
    public void applyPageTexts_ohne_querySelectorAll_tut_nichts() => Check("""
        applyPageTexts({ documentElement: { dataset: {} } }, { menu: { title: 'x' } });
        eq(true, true, 'wirft nicht');
        """);

    [Fact]
    public void createPageEntry_setzt_lang_vor_den_Texten() =>
        JsModule.LoadWithQuery("?lang=en", "page-entry.js", "bridge.js", "page-errors.js", "theme.js", "locale.js", "texts/pick.js").Check(Setup + """
        const log = [];
        const el = element({ 'data-t': 'menu.title' }, 'Titel', log);
        const doc = dom([el], log);
        const win = { addEventListener() { log.push('listener'); }, console: { warn() {} } };
        createPageEntry({ win, doc, texts: { menu: { title: 'Settings' } }, onThemeApplied: () => log.push('theme') });
        eq(log.slice(0, 2), ['lang', 'text'], 'lang, dann Text – vor allem anderen');
        eq(doc.documentElement.lang, 'en', 'lang folgt der Sprache');
        eq(el.textContent, 'Settings', 'Text eingesetzt');
        eq(log.indexOf('listener') > 1, true, 'Hörer erst danach');
        """);

    [Fact]
    public void createPageEntry_ohne_Query_lang_de() => Check("""
        const doc = dom([]);
        createPageEntry({ win: { addEventListener() {}, console: { warn() {} } }, doc });
        eq(doc.documentElement.lang, 'de', 'Standard Deutsch');
        """);

    [Fact]
    public void fillTemplate_setzt_Werte_und_laesst_Unbekanntes_stehen() => Check("""
        eq(fillTemplate('{a} von {b}', { a: 1, b: 'zwei' }), '1 von zwei', 'Werte');
        eq(fillTemplate('{a} und {c}', { a: 'x' }), 'x und {c}', 'unbekannter Platzhalter bleibt');
        eq(fillTemplate('ohne', undefined), 'ohne', 'ohne Werte');
        eq(fillTemplate('{constructor}', {}), '{constructor}', 'geerbte Namen zählen nicht');
        """);

    [Fact]
    public void pickTexts_waehlt_nach_Sprache()
    {
        JsModule.Load("texts/pick.js", "locale.js").Check("""eq(pickTexts('de', 'en'), 'de', 'ohne Query');""");
        JsModule.LoadWithQuery("?lang=en", "texts/pick.js", "locale.js").Check("""eq(pickTexts('de', 'en'), 'en', 'Englisch');""");
    }
}
