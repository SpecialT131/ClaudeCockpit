// ClipboardKeysTests.cs – Tests für clipboard-keys.js (clipboardAction, rightClickAction, singleLineSelection,
//                         filterPasteText, hostPasteAction, imagePasteSequence, emptyPasteSequence)
// Stand: 2026-10-24
namespace ClaudeCockpit.App.JsTests;

public sealed class ClipboardKeysTests
{
    private const string Keys = """
        function key(fields) {
          const ev = {
            type: 'keydown', key: 'c', code: 'KeyC', keyCode: 67, shiftKey: false, ctrlKey: false, altKey: false,
            metaKey: false, repeat: false, isComposing: false, getModifierState: () => false, prevented: 0, ...fields,
          };
          ev.preventDefault = () => { ev.prevented++; };
          return ev;
        }
        const CTRL_C = { key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true };
        const CTRL_SHIFT_C = { key: 'C', code: 'KeyC', keyCode: 67, ctrlKey: true, shiftKey: true };
        const CTRL_INSERT = { key: 'Insert', code: 'Insert', keyCode: 45, ctrlKey: true };
        const CTRL_V = { key: 'v', code: 'KeyV', keyCode: 86, ctrlKey: true };
        const CTRL_SHIFT_V = { key: 'V', code: 'KeyV', keyCode: 86, ctrlKey: true, shiftKey: true };
        const SHIFT_INSERT = { key: 'Insert', code: 'Insert', keyCode: 45, shiftKey: true };
        const ALT_V = { key: 'v', code: 'KeyV', keyCode: 86, altKey: true };
        const ESC = { key: 'Escape', code: 'Escape', keyCode: 27 };
        const ENTER = { key: 'Enter', code: 'Enter', keyCode: 13 };
        const CTRL_SHIFT_A = { key: 'A', code: 'KeyA', keyCode: 65, ctrlKey: true, shiftKey: true };
        const ALL = { CTRL_C, CTRL_SHIFT_C, CTRL_INSERT, CTRL_V, CTRL_SHIFT_V, SHIFT_INSERT, ALT_V, ESC, ENTER, CTRL_SHIFT_A };
        function click(fields) {
          return { type: 'mousedown', button: 2, shiftKey: false, ctrlKey: false, altKey: false, ...fields };
        }
        """;

    private static void Check(string body) => JsModule.Load("clipboard-keys.js", "win32-input.js").Check(Keys + "\n" + body);

    [Fact]
    public void Strg_C_mit_Auswahl_kopiert() => Check("""
        eq(clipboardAction(key(CTRL_C), true, true), 'copy', 'Strg+C mit Auswahl');
        eq(clipboardAction(key(CTRL_SHIFT_C), true, true), 'copy', 'Strg+Umschalt+C mit Auswahl');
        """);

    [Fact]
    public void Strg_C_ohne_Auswahl_geht_an_Claude() => Check("""
        eq(clipboardAction(key(CTRL_C), true, false), 'pass', 'Strg+C ohne Auswahl → Claude (Abbrechen)');
        """);

    [Fact]
    public void Strg_Umschalt_C_ohne_Auswahl_geht_an_Claude() => Check("""
        // WT, Aktion copy: „If no selection exists, the key chord is sent directly to the terminal.“ Im Vollbildmodus
        // kopiert Claude damit seine eigene Auswahl (Doku fullscreen).
        eq(clipboardAction(key(CTRL_SHIFT_C), true, false), 'pass', 'Strg+Umschalt+C ohne Auswahl → Claude');
        """);

    [Fact]
    public void Strg_Einfg_kopiert_nur_mit_Auswahl() => Check("""
        // WT defaults.json: ctrl+insert → Terminal.CopyToClipboard.
        eq(clipboardAction(key(CTRL_INSERT), true, true), 'copy', 'Strg+Einfg mit Auswahl');
        eq(clipboardAction(key(CTRL_INSERT), true, false), 'pass', 'Strg+Einfg ohne Auswahl → Claude');
        eq(clipboardAction(key({ ...CTRL_INSERT, code: 'Numpad0' }), true, true), 'copy', 'Einfg auf dem Ziffernblock');
        """);

    [Fact]
    public void Einfügekürzel() => Check("""
        for (const [name, k] of [['Strg+V', CTRL_V], ['Strg+Umschalt+V', CTRL_SHIFT_V], ['Umschalt+Einfg', SHIFT_INSERT]]) {
          eq(clipboardAction(key(k), true, false), 'paste', `${name} ohne Auswahl`);
          eq(clipboardAction(key(k), true, true), 'paste', `${name} mit Auswahl`);
        }
        """);

    [Fact]
    public void Alt_V_geht_an_Claude() => Check("""
        // Bild einfügen: Claude liest die Zwischenablage selbst; das Cockpit fasst sie nicht an.
        eq(clipboardAction(key(ALT_V), true, false), 'pass', 'Alt+V ohne Auswahl');
        eq(clipboardAction(key(ALT_V), true, true), 'pass', 'Alt+V mit Auswahl');
        eq(clipboardAction(key({ ...ALT_V, type: 'keyup' }), false, false), 'pass', 'Alt+V losgelassen');
        """);

    [Fact]
    public void Esc_mit_Auswahl_hebt_sie_auf() => Check("""
        // WT ControlCore::TrySendKeyEvent: Esc bei aktiver Auswahl hebt sie auf und geht nicht
        // an das Programm – auch mit Modifier-Tasten (die Prüfung dort schaut nur auf VK_ESCAPE).
        eq(clipboardAction(key(ESC), true, true), 'deselect', 'Esc mit Auswahl');
        eq(clipboardAction(key({ ...ESC, shiftKey: true }), true, true), 'deselect', 'Umschalt+Esc mit Auswahl');
        eq(clipboardAction(key({ ...ESC, type: 'keyup' }), false, true), 'pass', 'Loslassen geht weiter');
        """);

    [Fact]
    public void Esc_ohne_Auswahl_geht_an_Claude() => Check("""
        eq(clipboardAction(key(ESC), true, false), 'pass', 'Esc ohne Auswahl → Claude (Unterbrechen)');
        """);

    [Fact]
    public void Enter_mit_Auswahl_kopiert() => Check("""
        // wie WT defaults.json „{ "keys": "enter", "id": "Terminal.CopyToClipboard" }“ (release-1.25,
        // abgerufen 2026-10-20). Die Aktion copy gibt ohne Auswahl die Taste weiter (TerminalPage::_HandleCopyText:
        // Handled = _CopyText(…), false ohne Auswahl). WT vergleicht den Vk (KeyChord::Equals) – Ziffernblock-Enter
        // ist ebenfalls VK_RETURN. Nur ohne Modifier: Umschalt+Enter (neue Zeile) und Strg+Enter gehen an Claude.
        eq(clipboardAction(key(ENTER), true, true), 'copy', 'Enter mit Auswahl');
        eq(clipboardAction(key(ENTER), true, false), 'pass', 'Enter ohne Auswahl → Claude (Abschicken)');
        eq(clipboardAction(key({ ...ENTER, code: 'NumpadEnter' }), true, true), 'copy', 'Ziffernblock-Enter mit Auswahl');
        eq(clipboardAction(key({ ...ENTER, shiftKey: true }), true, true), 'pass', 'Umschalt+Enter mit Auswahl');
        eq(clipboardAction(key({ ...ENTER, altKey: true }), true, true), 'pass', 'Alt+Enter mit Auswahl');
        eq(clipboardAction(key({ ...ENTER, isComposing: true }), true, true), 'pass', 'Enter während IME (übernimmt die Komposition)');
        """);

    [Fact]
    public void Strg_Umschalt_A_markiert_alles() => Check("""
        // wie WT defaults.json „{ "keys": "ctrl+shift+a", "id": "Terminal.SelectAll" }“;
        // TerminalPage::_HandleSelectAll setzt Handled immer → die Taste geht nie an das Programm.
        eq(clipboardAction(key(CTRL_SHIFT_A), true, false), 'select-all', 'ohne Auswahl');
        eq(clipboardAction(key(CTRL_SHIFT_A), true, true), 'select-all', 'mit Auswahl');
        eq(clipboardAction(key({ key: 'a', code: 'KeyA', keyCode: 65, ctrlKey: true }), true, false), 'pass', 'Strg+A → Claude (Zeilenanfang)');
        eq(clipboardAction(key({ ...CTRL_SHIFT_A, altKey: true }), true, false), 'pass', 'Strg+Umschalt+Alt+A');
        eq(clipboardAction(key({ ...CTRL_SHIFT_A, key: 'ф' }), true, false), 'select-all', 'russisches Layout: Vk zählt');
        eq(clipboardAction(key({ ...CTRL_SHIFT_A, isComposing: true }), true, false), 'pass', 'während IME');
        """);

    [Fact]
    public void Kürzel_wirken_nur_beim_Drücken() => Check("""
        for (const [name, k] of Object.entries(ALL)) {
          for (const selection of [true, false]) {
            eq(clipboardAction(key({ ...k, type: 'keyup' }), false, selection), 'pass', `${name} losgelassen, Auswahl ${selection}`);
          }
        }
        """);

    [Fact]
    public void Andere_Modifier_gehen_an_Claude() => Check("""
        // Tastenkombinationen in WT passen nur bei genau diesen Modifiern; AltGr (Strg+Alt) prüft WT gar nicht.
        const altGr = { ctrlKey: true, altKey: true, getModifierState: name => name === 'AltGraph' };
        const cases = [
          ['AltGr+C', { ...CTRL_C, ...altGr }],
          ['AltGr+V', { ...CTRL_V, ...altGr }],
          ['Strg+Alt+C', { ...CTRL_C, altKey: true }],
          ['Strg+Win+V', { ...CTRL_V, metaKey: true }],
          ['Strg+Alt+Einfg', { ...CTRL_INSERT, altKey: true }],
          ['Strg+Umschalt+Einfg', { ...CTRL_INSERT, shiftKey: true }],
          ['Umschalt+Alt+Einfg', { ...SHIFT_INSERT, altKey: true }],
          ['Einfg allein', { key: 'Insert', code: 'Insert', keyCode: 45 }],
          ['C allein', { key: 'c', code: 'KeyC', keyCode: 67 }],
          ['Umschalt+C', { key: 'C', code: 'KeyC', keyCode: 67, shiftKey: true }],
          ['Strg+X', { key: 'x', code: 'KeyX', keyCode: 88, ctrlKey: true }],
          ['Strg+Enter', { key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: true }],
        ];
        for (const [name, k] of cases) {
          eq(clipboardAction(key(k), true, true), 'pass', `${name} mit Auswahl`);
          eq(clipboardAction(key(k), true, false), 'pass', `${name} ohne Auswahl`);
        }
        """);

    [Fact]
    public void Während_einer_Komposition_entscheidet_die_IME() => Check("""
        // Esc bricht dann die Komposition ab, statt die Auswahl aufzuheben; Strg+V kommt als keyCode 229.
        eq(clipboardAction(key({ ...ESC, isComposing: true }), true, true), 'pass', 'Esc während IME');
        eq(clipboardAction(key({ ...CTRL_V, isComposing: true }), true, false), 'pass', 'Strg+V während IME');
        eq(clipboardAction(key({ ...CTRL_C, key: 'Process', keyCode: 229 }), true, true), 'pass', 'keyCode 229');
        """);

    [Fact]
    public void Kürzel_nach_virtueller_Taste_wie_Windows_Terminal() => Check("""
        // WT vergleicht den Vk; ev.keyCode ist unter Windows der layoutabhängige Vk (Spezifikation 8.1). Im russischen
        // Layout ist ev.key bei Strg+C ein kyrillisches „с“, der Vk bleibt 0x43.
        eq(clipboardAction(key({ ...CTRL_C, key: 'с' }), true, true), 'copy', 'Strg+C im russischen Layout');
        eq(clipboardAction(key({ ...CTRL_V, key: 'м' }), true, false), 'paste', 'Strg+V im russischen Layout');
        eq(clipboardAction(key({ ...CTRL_C, keyCode: 0 }), true, true), 'pass', 'ohne Vk kein Kürzel');
        eq(clipboardAction(null, true, true), 'pass', 'kein Ereignis');
        """);

    [Fact]
    public void Rechtsklick_im_Mausmodus_geht_an_Claude() => Check("""
        // WT _canSendVTMouseInput: Mausmeldungen, wenn das Programm sie angefordert hat und Umschalt nicht gedrückt
        // ist; xterm.js hat die Meldung dann schon gesendet.
        eq(rightClickAction(click(), true, true), 'pass', 'mit Auswahl');
        eq(rightClickAction(click(), false, true), 'pass', 'ohne Auswahl');
        eq(rightClickAction(click({ ctrlKey: true }), false, true), 'pass', 'mit Strg');
        """);

    [Fact]
    public void Rechtsklick_kopiert_oder_fügt_ein() => Check("""
        eq(rightClickAction(click(), true, false), 'copy', 'ohne Mausmodus, mit Auswahl');
        eq(rightClickAction(click(), false, false), 'paste', 'ohne Mausmodus, ohne Auswahl');
        eq(rightClickAction(click({ shiftKey: true }), false, true), 'paste', 'Mausmodus mit Umschalt, ohne Auswahl');
        eq(rightClickAction(click({ shiftKey: true }), false, false), 'paste', 'Umschalt ohne Mausmodus, ohne Auswahl');
        """);

    [Fact]
    public void Umschalt_Rechtsklick_kopiert_einzeilig() => Check("""
        // WT ControlInteractivity::PointerPressed: CopySelectionToClipboard(shiftEnabled, …), der erste Parameter heißt
        // singleLine (release-1.25, abgerufen 2026-10-20) – mit und ohne Mausmodus. Im Mausmodus geht der Klick mit
        // Umschalt nicht an Claude (_canSendVTMouseInput; xterm.js shouldForceSelection).
        eq(rightClickAction(click({ shiftKey: true }), true, true), 'copy-single-line', 'Mausmodus mit Umschalt, mit Auswahl');
        eq(rightClickAction(click({ shiftKey: true }), true, false), 'copy-single-line', 'ohne Mausmodus, mit Umschalt');
        eq(rightClickAction(click({ shiftKey: true, ctrlKey: true }), true, false), 'copy-single-line', 'Strg stört nicht');
        eq(rightClickAction(click({ shiftKey: true }), true, false, false), 'pass', 'Bildlaufleiste');
        """);

    [Fact]
    public void Einzeilig_wie_Windows_Terminal_ohne_Umbruch_und_ohne_Kürzen() => Check("""
        // WT TextBuffer::CopyRequest::FromConfig: singleLine → includeLineBreak = false, trimTrailingWhitespace = false;
        // _RowCopyHelper: erste Zeile ab beg.x, mittlere ganz (GetReadableColumnCount = volle Breite), letzte bis end.x;
        // GetPlainText hängt die Zeilen ohne Trennzeichen aneinander (release-1.25, abgerufen 2026-10-20).
        const rows = ['abc       ', 'def       ', 'ghi       '];
        const read = (y, from, to) => rows[y].slice(from, to);
        const at = (x0, y0, x1, y1) => ({ start: { x: x0, y: y0 }, end: { x: x1, y: y1 } });
        eq(singleLineSelection(at(1, 0, 2, 2), 10, read), 'bc       def       gh', 'drei Zeilen, Leerraum bleibt');
        eq(singleLineSelection(at(0, 1, 3, 1), 10, read), 'def', 'eine Zeile');
        eq(singleLineSelection(at(4, 1, 10, 1), 10, read), '      ', 'eine Zeile bis zum Ende, nicht gekürzt');
        eq(singleLineSelection(at(0, 0, 0, 1), 10, read), 'abc       ', 'end.x = 0: aus der letzten Zeile nichts');
        eq(singleLineSelection(at(8, 0, 12, 1), 10, read), '  def       ', 'Spalten über cols begrenzt');
        eq(singleLineSelection(undefined, 10, read), '', 'keine Auswahl');
        eq(singleLineSelection(at(3, 1, 1, 1), 10, read), '', 'Ende vor dem Anfang');
        eq(singleLineSelection(at(0, 2, 5, 0), 10, read), '', 'Ende in früherer Zeile');
        eq(singleLineSelection(at(0, 0, 3, 0), 0, read), '', 'keine Spalten');
        eq(singleLineSelection(at(0, 0, 2, 1), 10, () => undefined), '', 'Zeile fehlt');
        """);

    [Fact]
    public void Rechtsklick_auf_die_Bildlaufleiste_tut_nichts() => Check("""
        // Review Task 11, K3: Die Bildlaufleiste liegt in term.element, aber außerhalb von .xterm-screen; ein
        // Rechtsklick dort fügte sonst die Zwischenablage in Claudes Eingabe ein. In WT ist die Leiste ein eigenes
        // Steuerelement ohne Einfügen. onScreen fehlt (alte Aufrufe) → wie auf der Zeichenfläche.
        eq(rightClickAction(click(), false, false, false), 'pass', 'Bildlaufleiste ohne Auswahl: kein Einfügen');
        eq(rightClickAction(click(), true, false, false), 'pass', 'Bildlaufleiste mit Auswahl: kein Kopieren');
        eq(rightClickAction(click(), false, false, true), 'paste', 'Zeichenfläche: einfügen');
        eq(rightClickAction(click(), true, false, undefined), 'copy', 'ohne Angabe: Zeichenfläche');
        """);

    [Fact]
    public void Nur_der_rechte_Mausknopf() => Check("""
        eq(rightClickAction(click({ button: 0 }), true, false), 'pass', 'linker Knopf');
        eq(rightClickAction(click({ button: 1 }), false, false), 'pass', 'mittlerer Knopf');
        eq(rightClickAction(null, false, false), 'pass', 'kein Ereignis');
        """);

    [Fact]
    public void Einfügetext_ohne_Steuerzeichen_wie_Windows_Terminal() => Check("""
        // WT Utils::FilterStringForPaste (ControlCodes): C0, DEL und C1 fallen weg, außer HT, LF, CR. So kann ein
        // eingefügtes ESC[201~ die Bracketed-Paste-Klammer nicht vorzeitig schließen.
        eq(filterPasteText('a\u001b[201~b'), 'a[201~b', 'ESC entfällt');
        eq(filterPasteText('x\ty\r\nz\n'), 'x\ty\r\nz\n', 'Tab, CR, LF bleiben (Zeilenenden macht term.paste)');
        eq(filterPasteText('\u0000\u0001\u0007\u0008\u000b\u000c\u000e\u001f'), '', 'übrige C0-Zeichen');
        eq(filterPasteText('d\u007fe\u0080f\u0085g\u009bh\u009fi'), 'defghi', 'DEL und C1');
        eq(filterPasteText('äöü € 😀  x'), 'äöü € 😀  x', 'ab U+00A0 bleibt alles');
        eq(filterPasteText(undefined), '', 'kein Text');
        """);

    [Fact]
    public void Antwort_des_Hosts() => Check("""
        // HostMessages.Paste(term, text, hasImage): Text geht vor; nur Bild → Alt+V an Claude; sonst ein leeres
        // Einfügen wie WT (der Host antwortet seit dem Review vor dem Merge der Stufe 1 immer).
        eq(hostPasteAction({ type: 'paste', text: 'x', hasImage: false }), 'text', 'Text');
        eq(hostPasteAction({ type: 'paste', text: 'x', hasImage: true }), 'text', 'Text und Bild');
        eq(hostPasteAction({ type: 'paste', text: null, hasImage: true }), 'image', 'nur Bild');
        eq(hostPasteAction({ type: 'paste', text: '', hasImage: false }), 'empty', 'leer');
        eq(hostPasteAction({ type: 'paste', text: null, hasImage: false }), 'empty', 'weder Text noch Bild');
        eq(hostPasteAction({ type: 'paste', text: null, hasImage: 'true' }), 'empty', 'hasImage kein Wahrheitswert');
        eq(hostPasteAction(null), null, 'keine Nachricht');
        """);

    [Fact]
    public void Nichts_Brauchbares_sendet_mit_Bracketed_Paste_ein_leeres_Einfügen() => Check("""
        // WT release-1.25, TerminalPage::_PasteFromClipboardHandler: „LOAD BEARING: Send an empty bracketed paste even
        // if the clipboard was empty.“ Ohne Bracketed Paste geht nichts hinaus.
        eq(emptyPasteSequence(true), '\u001b[200~\u001b[201~', 'Bracketed Paste an');
        eq(emptyPasteSequence(false), '', 'aus: nichts');
        """);

    [Fact]
    public void Bild_in_der_Zwischenablage_sendet_Alt_V() => Check("""
        eq(imagePasteSequence(true), altVSequence(), 'win32-input-mode an: Alt+V als win32-Sequenz');
        eq(imagePasteSequence(false), '\u001bv', 'aus: Alt+V wie xterm.js (ESC v)');
        """);

    // Zusammenspiel mit key-pipeline.js und dem echten Encoder (ohne Strg-Tabelle). selection ist die Auswahl von
    // xterm.js: Kopieren und Aufheben leeren sie wie term.clearSelection().
    private const string Together = """
        function together(selection) {
          const claude = [];
          const actions = [];
          const pipeline = createKeyPipeline({
            modes: { win32: true },
            encodeWin32: (ev, keyDown) => encodeKey(ev, keyDown, null),
            clipboardAction: (ev, keyDown) => clipboardAction(ev, keyDown, selection),
            onClipboard: action => {
              actions.push(action);
              if (action === 'select-all') selection = true;
              else if (action !== 'paste') selection = false;
            },
            send: data => claude.push(data),
          });
          const press = fields => pipeline(key({ type: 'keydown', ...fields }), true);
          const release = fields => pipeline(key({ type: 'keyup', ...fields }), false);
          return { claude, actions, press, release };
        }
        function events(claude) {
          return claude.flatMap(data => [...data.matchAll(/\u001b\[(\d+);(\d+);(\d+);(\d+);(\d+);(\d+)_/g)])
            .map(m => `${m[1]}${m[4] === '1' ? '↓' : '↑'}`);
        }
        function stillPressed(claude) {
          const down = new Set();
          for (const data of claude) {
            for (const m of data.matchAll(/\u001b\[(\d+);(\d+);(\d+);(\d+);(\d+);(\d+)_/g)) m[4] === '1' ? down.add(m[1]) : down.delete(m[1]);
          }
          return [...down];
        }
        const CTRL = { key: 'Control', code: 'ControlLeft', keyCode: 17, ctrlKey: true };
        const CTRL_UP = { key: 'Control', code: 'ControlLeft', keyCode: 17 };
        """;

    private static void CheckTogether(string body) =>
        JsModule.Load("clipboard-keys.js", "win32-input.js", "key-pipeline.js").Check(Keys + "\n" + Together + "\n" + body);

    [Fact]
    public void Kopieren_lässt_bei_Claude_keine_Taste_gedrückt() => CheckTogether("""
        // Wie WT (TermControl::_KeyHandler prüft Tastenkombinationen nur beim Drücken, das Loslassen geht als
        // Tastenereignis hinaus): Claude bekommt Strg ↓, C ↑, Strg ↑ – kein C ↓, also kein Abbruch, nichts hängt.
        const t = together(true);
        eq(t.press(CTRL), false, 'Strg ↓ kodiert');
        eq(t.press(CTRL_C), false, 'Strg+C ↓ kopiert');
        eq(t.release(CTRL_C), false, 'C ↑ kodiert');
        eq(t.release(CTRL_UP), false, 'Strg ↑ kodiert');
        eq(t.actions, ['copy'], 'genau einmal kopiert');
        eq(events(t.claude), ['17↓', '67↑', '17↑'], 'bei Claude: kein C ↓');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Strg_C_nach_dem_Kopieren_bricht_ab() => CheckTogether("""
        // Gehaltenes Strg+C mit Auswahl: das erste Drücken kopiert, die Wiederholung findet keine Auswahl mehr und
        // geht an Claude (WT gleich: die Aktion copy ohne Auswahl gibt die Taste weiter).
        const t = together(true);
        t.press(CTRL);
        t.press(CTRL_C);
        t.press({ ...CTRL_C, repeat: true });
        t.release(CTRL_C);
        t.release(CTRL_UP);
        eq(t.actions, ['copy'], 'nur das erste Drücken kopiert');
        eq(events(t.claude), ['17↓', '67↓', '67↑', '17↑'], 'Wiederholung als Strg+C an Claude');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Esc_mit_Auswahl_geht_nicht_an_Claude() => CheckTogether("""
        const t = together(true);
        eq(t.press(ESC), false, 'Esc ↓ behandelt');
        eq(t.release(ESC), false, 'Esc ↑ kodiert');
        eq(t.actions, ['deselect'], 'Auswahl aufgehoben');
        eq(events(t.claude), ['27↑'], 'nur das Loslassen (wie WT), kein Esc ↓');
        eq(t.press(ESC), false, 'zweites Esc');
        t.release(ESC);
        eq(events(t.claude), ['27↑', '27↓', '27↑'], 'ohne Auswahl geht Esc an Claude');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Enter_mit_Auswahl_geht_nicht_an_Claude() => CheckTogether("""
        // Wie Esc: Das Drücken kopiert und geht nicht an Claude, das Loslassen geht hinaus (WT gleich, nur keydown).
        const t = together(true);
        eq(t.press(ENTER), false, 'Enter ↓ kopiert');
        eq(t.release(ENTER), false, 'Enter ↑ kodiert');
        eq(t.actions, ['copy'], 'kopiert');
        eq(events(t.claude), ['13↑'], 'nur das Loslassen, kein Abschicken');
        t.press(ENTER);
        t.release(ENTER);
        eq(events(t.claude), ['13↑', '13↓', '13↑'], 'ohne Auswahl schickt Enter ab');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Strg_Umschalt_A_geht_nie_an_Claude() => CheckTogether("""
        const t = together(false);
        const SHIFT = { key: 'Shift', code: 'ShiftLeft', keyCode: 16, ctrlKey: true, shiftKey: true };
        const SHIFT_UP = { key: 'Shift', code: 'ShiftLeft', keyCode: 16, ctrlKey: true };
        t.press(CTRL);
        t.press(SHIFT);
        eq(t.press(CTRL_SHIFT_A), false, 'Strg+Umschalt+A ↓ behandelt');
        t.release(CTRL_SHIFT_A);
        t.release(SHIFT_UP);
        t.release(CTRL_UP);
        eq(t.actions, ['select-all'], 'alles markiert');
        eq(events(t.claude), ['17↓', '16↓', '65↑', '16↑', '17↑'], 'kein A ↓ bei Claude');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Einfügen_schickt_nur_Strg_an_Claude() => CheckTogether("""
        const t = together(false);
        t.press(CTRL);
        eq(t.press(CTRL_V), false, 'Strg+V ↓ fordert die Zwischenablage an');
        t.release(CTRL_V);
        t.release(CTRL_UP);
        eq(t.actions, ['paste'], 'genau eine Anforderung');
        eq(events(t.claude), ['17↓', '86↑', '17↑'], 'kein V ↓ bei Claude');
        eq(stillPressed(t.claude), [], 'keine Taste bleibt gedrückt');
        """);
}
