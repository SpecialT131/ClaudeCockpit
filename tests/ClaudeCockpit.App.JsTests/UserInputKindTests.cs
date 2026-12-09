// UserInputKindTests.cs – Tests für userInputKind (wwwroot/js/terminal.js): welche Daten an Claude als Eingabe des Nutzers zählen
// Zweck: Der Schalter für Modell und Effort bricht seine Tastenfolge bei jeder Eingabe des Nutzers ab
//       . terminal.js meldet sie dort, wo alle Daten an den Host
//        gehen (onData, onBinary); userInputKind ordnet die Daten ein. Gezählt werden Tasten, Text aus Emoji-Feld, IME
//        und Spracheingabe, Einfügen, Mausklicks und Rad (auch die Pfeiltasten, die xterm.js 6.0.0 im
//        Alternativbildschirm ohne Mausmeldungen aus dem Rad macht); nicht gezählt werden die künstlichen Tasten aus
//        sendKeys, die Kitty-Antwort des Cockpits und seine Antwort auf OSC 7501 (OSC7501_REPLY aus osc.js), reine
//        Mausbewegung ohne gedrückte Taste, Antworten des Terminals auf Claudes Abfragen und Fokusmeldungen (xterm.js
//        meldet den Fokus bei jedem CSI ? 1004 h selbst). Die Verdrahtung in createTerminal braucht xterm.js und das DOM
//        und ist in Jint nicht prüfbar; das belegt der Rauchtest über CDP.
// Stand: 2026-11-03
namespace ClaudeCockpit.App.JsTests;

public sealed class UserInputKindTests
{
    private static void Check(string body) => JsModule.Load("terminal.js", "osc.js").Check("""
        const ESC = '\x1b';
        // Mausmeldung im Standardformat (onBinary): ESC [ M, dann Knopf, Spalte, Zeile je + 32.
        const x10 = (button, col = 10, row = 5) => ESC + '[M' + String.fromCharCode(button + 32, col + 32, row + 32);
        const kinds = (list, origin) => list.map(data => userInputKind(data, origin));
        """ + body);

    [Fact]
    public void Rad_Pfeile_im_Alternativbildschirm_zählen() => Check("""
        eq(kinds([ESC + '[A', ESC + '[B', ESC + 'OA', ESC + 'OB']), ['key', 'key', 'key', 'key'],
           'xterm.js schickt das Rad ohne Mausmeldungen als ↑/↓ (normal und Anwendungsmodus)');
        """);

    [Fact]
    public void Tasten_und_Text_ohne_keydown_zählen() => Check("""
        eq(kinds([ESC + '[65;30;97;1;0;1_', ESC + '[65;30;97;0;0;1_', ESC + '[16;42;0;1;16;1_']), ['key', 'key', 'key'],
           'win32: Drücken, Loslassen, Umschalt allein');
        eq(kinds([ESC + '[97;5u', ESC + '[13~', ESC + '[1;5A', '\r', 'a']), ['key', 'key', 'key', 'key', 'key'], 'Kitty und Text');
        eq(kinds(['ä', '😀', '\ud83d', '漢字', 'Hallo Welt']), ['key', 'key', 'key', 'key', 'key'],
           'Emoji-Feld, IME, Spracheingabe (input/compositionend), erste Hälfte eines Ersatzpaars');
        """);

    [Fact]
    public void Fokusmeldungen_zählen_nicht() => Check("""
        eq(kinds([ESC + '[I', ESC + '[O']), [null, null], 'DECSET 1004: Fokus rein und raus meldet das Terminal selbst');
        eq(kinds(['I', 'O', ESC + 'I', ESC + '[2I', ESC + '[I' + 'a']), ['key', 'key', 'key', 'key', 'key'],
           'nur genau ESC [ I bzw. ESC [ O; getipptes I/O und Alt+Umschalt+I zählen');
        """);

    [Fact]
    public void Einfügen_zählt() => Check("""
        eq(kinds([ESC + '[200~hallo' + ESC + '[201~', 'hallo', ESC + '[118;3u', ESC + '[200~' + ESC + '[201~'], 'paste'),
           ['paste', 'paste', 'paste', 'paste'], 'Text mit und ohne Bracketed Paste, Bild als Alt+V, leeres Einfügen');
        eq(userInputKind(ESC + '[200~hallo' + ESC + '[201~', null), 'key', 'Bracketed Paste ohne Herkunft zählt ebenfalls');
        """);

    [Fact]
    public void Mausbewegung_ohne_Taste_zählt_nicht() => Check("""
        eq(kinds([ESC + '[<35;10;5M', ESC + '[<39;1;1M', ESC + '[<43;1;1M', ESC + '[<51;131;39M', ESC + '[<63;1;1M']),
           [null, null, null, null, null], 'SGR: Bewegung ohne Taste, auch mit Umschalt, Alt, Strg');
        eq(kinds([x10(35), x10(35 + 16)]), [null, null], 'Standardformat (onBinary)');
        eq(kinds([ESC + '[<32;10;5M', ESC + '[<33;10;5M', ESC + '[<34;10;5M', x10(32)]), ['mouse', 'mouse', 'mouse', 'mouse'],
           'Ziehen mit gedrückter Taste zählt');
        """);

    [Fact]
    public void Mausklick_und_Rad_mit_Mausmeldungen_zählen() => Check("""
        eq(kinds([ESC + '[<0;10;5M', ESC + '[<0;10;5m', ESC + '[<2;1;1M', ESC + '[<1;1;1M', ESC + '[<16;1;1M']),
           ['mouse', 'mouse', 'mouse', 'mouse', 'mouse'], 'SGR: Drücken, Loslassen, rechts, Mitte, mit Strg');
        eq(kinds([ESC + '[<64;10;5M', ESC + '[<65;10;5M', ESC + '[<68;10;5M']), ['mouse', 'mouse', 'mouse'], 'SGR: Rad hoch, runter, mit Umschalt');
        eq(kinds([x10(0), x10(3), x10(64), x10(65)]), ['mouse', 'mouse', 'mouse', 'mouse'], 'Standardformat: Drücken, Loslassen, Rad');
        eq(userInputKind(ESC + '[<0;1200;800M', null), 'mouse', 'SGR-Pixel');
        """);

    [Fact]
    public void Künstliche_Tasten_und_Kitty_Antwort_zählen_nicht() => Check("""
        eq(kinds([ESC + '[13;28;13;1;0;1_', ESC + '[27;1;27;1;0;1_', 's', ESC + '[A'], 'synthetic'), [null, null, null, null], 'sendKeys');
        eq(kinds([ESC + '[?5u', ESC + '[?0u'], 'reply'), [null, null], 'Antwort des Cockpits auf CSI ? u');
        eq(kinds([ESC + '[?5u']), [null], 'auch ohne Herkunft an der Form erkannt');
        eq(kinds(['', undefined, null]), [null, null, null], 'leer');
        """);

    [Fact]
    public void Antwort_auf_OSC_7501_zählt_nicht() => Check("""
        eq([userInputKind(OSC7501_REPLY), userInputKind(OSC7501_REPLY, 'reply')], [null, null],
           'Antwort des Cockpits auf OSC 7501 ; ? (Plan Stufe 3b, Task 12), mit und ohne Herkunft');
        """);

    [Fact]
    public void Antworten_des_Terminals_zählen_nicht() => Check("""
        eq(kinds([ESC + '[?1;2c', ESC + '[>0;276;0c', ESC + '[0n', ESC + '[12;40R', ESC + '[?12;40R', ESC + '[?2026;2$y',
                  ESC + '[2004;1$y', ESC + '[8;39;131t', ESC + '[4;624;1048t', ESC + ']11;rgb:0c0c/0c0c/0c0c' + ESC + '\\',
                  ESC + ']10;rgb:cccc/cccc/cccc\x07', ESC + 'P1$r0"q' + ESC + '\\']),
           [null, null, null, null, null, null, null, null, null, null, null, null],
           'DA1, DA2, DSR, Cursorposition, DECRPM, Fenstermaße, OSC-Farben, DECRQSS');
        """);
}
