// ArchiveKeysTests.cs – Tests für archive-keys.js
// Zweck: Strg+F → Suchfeld; Enter im Suchfeld sucht bzw. springt beim selben Begriff weiter; F3 / Umschalt+F3; Alt+←
//        zurück; Esc leert nur eine Auswahl und schließt nie das Fenster; Alt+F4 → close; bei offener Einblendung nur Alt+F4.
// Stand: 2026-11-07
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveKeysTests
{
    private const string Fixture = """
        const key = (k, f = {}) => ({ type: 'keydown', key: k, keyCode: 0, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false,
          repeat: false, isComposing: false, ...f });
        const act = (ev, ctx = {}) => archiveKeyAction(ev, ctx);
        """;

    private static void Check(string body) => JsModule.Load("archive-keys.js").Check(Fixture + body);

    [Fact]
    public void Esc_schliesst_nie_das_Fenster()
    {
        Check("""
            const contexts = [{}, { inSearch: true }, { inInput: true }, { hasSelection: false }, { overlay: true }, { sameQuery: true }];
            for (const ctx of contexts) eq(act(key('Escape'), ctx) === 'close', false, 'Esc schließt nie: ' + JSON.stringify(ctx));
            eq(act(key('Escape'), { hasSelection: true }), 'clear-selection', 'Esc leert zuerst eine Auswahl im Strang');
            eq(act(key('Escape'), {}), null, 'ohne Auswahl tut Esc nichts');
            eq(act(key('Escape', { shiftKey: true }), { hasSelection: true }), null, 'Umschalt+Esc nicht');
            eq(act(key('F4', { keyCode: 115, altKey: true }), {}), 'close', 'Alt+F4 schließt (der Host nur dieses Fenster)');
            eq(act(key('F4', { keyCode: 115, altKey: true }), { overlay: true }), 'close', 'Alt+F4 auch bei offener Einblendung');
            """);
    }

    [Fact]
    public void Esc_im_Suchfeld_ohne_Auswahl_wird_verschluckt()
    {
        Check("""
            eq(act(key('Escape'), { inSearch: true }), 'keep', 'Esc im Suchfeld: Aktion keep (Seite ruft preventDefault)');
            eq(act(key('Escape'), { inSearch: true, hasSelection: true }), 'clear-selection', 'mit Auswahl wie bisher');
            eq(act(key('Escape'), { inSearch: true, overlay: true }), null, 'Einblendung bedient sich selbst');
            """);
    }

    [Fact]
    public void Tasten_nach_AR17()
    {
        Check("""
            eq(act(key('f', { ctrlKey: true })), 'focus-search', 'Strg+F');
            eq(act(key('F', { ctrlKey: true }), { inSearch: true }), 'focus-search', 'Strg+F im Suchfeld');
            eq(act(key('f', { ctrlKey: true, altKey: true })), null, 'Strg+Alt+F nicht');
            eq(act(key('F3')), 'next', 'F3');
            eq(act(key('F3', { shiftKey: true })), 'prev', 'Umschalt+F3');
            eq(act(key('F3', { repeat: true })), 'next', 'F3 gehalten springt weiter');
            eq(act(key('F3', { ctrlKey: true })), null, 'Strg+F3 nicht');
            eq(act(key('Enter'), { inSearch: true }), 'search', 'Enter im Suchfeld sucht');
            eq(act(key('Enter'), { inSearch: true, sameQuery: true }), 'next', 'Enter beim selben Begriff: nächste Fundstelle');
            eq(act(key('Enter', { repeat: true }), { inSearch: true, sameQuery: true }), null, 'gehaltenes Enter nicht');
            eq(act(key('Enter'), {}), null, 'Enter außerhalb des Suchfelds gehört dem Element');
            eq(act(key('ArrowLeft', { altKey: true })), 'back', 'Alt+← zurück zum vorigen Agenten');
            eq(act(key('ArrowLeft')), null, '← allein nicht');
            eq(act(key('F3'), { overlay: true }), null, 'offene Einblendung: nichts außer Alt+F4');
            eq(act(key('f', { ctrlKey: true, isComposing: true })), null, 'IME-Komposition');
            eq(act({ type: 'keyup', key: 'F3' }), null, 'nur keydown');
            """);
    }
}
