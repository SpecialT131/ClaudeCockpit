// PreviewWindowKeysTests.cs – Tests für preview-window-keys.js
// Zweck: Strg+W und Alt+F4 schließen das Fenster (command close), Strg+F öffnet die Suche, Esc ist „escape“ (die Seite
//        schließt damit nur die Suche, nie das Fenster); Strg+Tab, Strg+Umschalt+Tab, Strg+Bild↑/↓, Strg+Umschalt+F und F12
//        werden verschluckt (kein Reiterwechsel, keine Ordnersuche, keine Entwicklerwerkzeuge); alles andere (F3 im
//        Suchfeld, Buchstaben, Strg+C) gehört dem Element. Kein Kürzel bei keyup, während einer IME-Komposition und mit
//        AltGr (Strg+Alt). Vk wie cockpit-keys.js (ev.keyCode).
// Stand: 2026-11-08
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewWindowKeysTests
{
    private const string Fixture = """
        const key = (k, keyCode, f = {}) => ({ type: 'keydown', key: k, code: k, keyCode, ctrlKey: false, altKey: false, shiftKey: false,
          metaKey: false, repeat: false, isComposing: false, ...f });
        const act = ev => previewWindowKeyAction(ev);
        """;

    private static void Check(string body) => JsModule.Load("preview-window-keys.js").Check(Fixture + body);

    [Fact]
    public void Tasten_des_Vorschaufensters() => Check("""
        const table = [
          ['Alt+F4', key('F4', 0x73, { altKey: true }), 'close'],
          ['Strg+W', key('w', 0x57, { ctrlKey: true }), 'close'],
          ['Strg+F', key('f', 0x46, { ctrlKey: true }), 'find'],
          ['Esc', key('Escape', 0x1b), 'escape'],
          ['Strg+Tab', key('Tab', 0x09, { ctrlKey: true }), 'swallow'],
          ['Strg+Tab gehalten', key('Tab', 0x09, { ctrlKey: true, repeat: true }), 'swallow'],
          ['Strg+Umschalt+Tab', key('Tab', 0x09, { ctrlKey: true, shiftKey: true }), 'swallow'],
          ['Strg+Bild↓', key('PageDown', 0x22, { ctrlKey: true }), 'swallow'],
          ['Strg+Bild↑', key('PageUp', 0x21, { ctrlKey: true }), 'swallow'],
          ['Strg+Umschalt+F', key('F', 0x46, { ctrlKey: true, shiftKey: true }), 'swallow'],
          ['F12', key('F12', 0x7b), 'swallow'],
          ['F3', key('F3', 0x72), null],
          ['Umschalt+F3', key('F3', 0x72, { shiftKey: true }), null],
          ['Buchstabe', key('a', 0x41), null],
          ['Strg+C', key('c', 0x43, { ctrlKey: true }), null],
          ['Strg+W gehalten (wirkt einmal)', key('w', 0x57, { ctrlKey: true, repeat: true }), null],
          ['Umschalt+Esc', key('Escape', 0x1b, { shiftKey: true }), null],
          ['Strg+Umschalt+W', key('W', 0x57, { ctrlKey: true, shiftKey: true }), null],
          ['keyup Strg+W', { ...key('w', 0x57, { ctrlKey: true }), type: 'keyup' }, null],
          ['keyup Esc', { ...key('Escape', 0x1b), type: 'keyup' }, null],
          ['Komposition Strg+W', key('w', 0x57, { ctrlKey: true, isComposing: true }), null],
          ['Komposition Alt+F4', key('F4', 0x73, { altKey: true, isComposing: true }), null],
          ['Strg+Alt+W (AltGr)', key('w', 0x57, { ctrlKey: true, altKey: true }), null],
          ['Strg+Alt+F (AltGr)', key('f', 0x46, { ctrlKey: true, altKey: true }), null],
        ];
        for (const [name, ev, expected] of table) eq(act(ev), expected, name);
        eq([act(null), act(undefined)], [null, null], 'ohne Ereignis');
        eq(table.some(([, ev]) => ['folder-search', 'devtools', 'tab-next', 'tab-prev', 'tab-close'].includes(act(ev))), false,
          'nur die vier Aktionen des Fensters, keine der Hauptseite');
        """);
}
