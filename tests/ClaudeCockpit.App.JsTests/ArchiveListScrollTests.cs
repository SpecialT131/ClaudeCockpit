// ArchiveListScrollTests.cs – Tests für archive-list.js: fokussierte Trefferzeile bleibt sichtbar, wenn Ausschnitte nachkommen
// Zweck: setCounts macht ar-row__snippet sichtbar, die Zeilen wachsen, die fokussierte letzte
//        Zeile rutschte nach „Ende“ aus dem Bild. Schein-Maße: Rollbereich 100 px, Zeile 20 px, mit Ausschnitt 60 px.
//        Echte Zeilenumbrüche, Schrift und Layout prüft nur der Rauchtest im Fenster.
// Stand: 2026-11-07
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveListScrollTests
{
    private const string Setup = """
        const scrollEl = document.createElement('div');
        const listEl = document.createElement('ul');
        const standardListEl = document.createElement('ul');
        const standardHead = document.createElement('h3');
        scrollEl.append(listEl, standardHead, standardListEl);
        document.body.append(scrollEl);
        scrollEl.clientHeight = 100; scrollEl.scrollHeight = 100000; scrollEl.scrollTop = 0;
        const rowsOf = () => [...listEl.children];
        const heightOf = li => (li.querySelector('.ar-row__snippet').hidden ? 20 : 60);
        FakeElement.prototype.getBoundingClientRect = function () {
          if (this === scrollEl) return { left: 0, top: 0, right: 400, bottom: 100, width: 400, height: 100 };
          if (!this.className.split(' ').includes('ar-row')) return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 };
          let y = 0;
          for (const li of rowsOf()) { if (li === this) break; y += heightOf(li); }
          return { left: 0, top: y - scrollEl.scrollTop, right: 400, bottom: y + heightOf(this) - scrollEl.scrollTop, width: 400, height: heightOf(this) };
        };
        const list = createArchiveList({ listEl, standardListEl, standardHead, scrollEl, doc: document, onOpen: () => {} });
        const hits = [];
        for (let i = 0; i < 10; i++) hits.push({ key: 'k' + i, events: 3, kinds: ['text'], newest: '2026-10-01T00:00:00Z', name: 'k' + i,
          description: 'd', project: 'C:\p', olderVersion: false });
        list.showHits(hits, { terms: ['wort'] });
        const buttonOf = key => rowsOf().find(li => li.dataset.key === key).querySelector('button');
        const counts = () => list.setCounts(hits.map(h => ({ key: h.key, count: 2, snippet: 'ein wort hier' })), ['wort']);
        const visible = key => { const r = rowsOf().find(li => li.dataset.key === key).getBoundingClientRect(); return r.top >= 0 && r.bottom <= 100; };

        """;

    private static void Check(string body) =>
        JsModule.Load("archive-list.js", "dom.js", "archive-format.js").Check(AgentWindowDom.FakeDom + Setup + body);

    [Fact]
    public void Fokussierte_letzte_Zeile_bleibt_nach_Ende_sichtbar() => Check("""
        scrollEl.scrollTop = 100;               // Ende: 10 × 20 − 100
        buttonOf('k9').focus();
        eq(visible('k9'), true, 'vorher sichtbar');
        counts();
        eq(visible('k9'), true, 'nach den Ausschnitten weiter sichtbar');
        """);

    [Fact]
    public void Fokussierte_Zeile_mit_Bruchteil_ueber_der_Kante_wird_nachgezogen() => Check("""
        scrollEl.scrollTop = 99.8;              // R10g im Fenster: nach „Ende“ ragt die Zeile 0,2 px über die Kante
        buttonOf('k9').focus();
        counts();
        eq(visible('k9'), true, 'nach den Ausschnitten sichtbar');
        """);

    [Fact]
    public void Ohne_Fokus_springt_die_Liste_nicht()  => Check("""
        scrollEl.scrollTop = 50;
        counts();
        eq(scrollEl.scrollTop, 50, 'Owner liest, nichts bewegt sich');
        """);

    [Fact]
    public void Nicht_sichtbare_fokussierte_Zeile_wird_nicht_nachgezogen() => Check("""
        scrollEl.scrollTop = 0;
        buttonOf('k9').focus();                 // weit unten, vorher nicht sichtbar
        counts();
        eq(scrollEl.scrollTop, 0, 'nicht sichtbar gewesen: bleibt');
        """);
}
