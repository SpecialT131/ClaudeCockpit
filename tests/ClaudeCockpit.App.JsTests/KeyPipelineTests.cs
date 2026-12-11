// KeyPipelineTests.cs – Tests für createKeyPipeline und toKeyEventHandler (wwwroot/js/key-pipeline.js)
// Zweck: prüft den Weg einer Taste im Terminal: Zwischenablage vor win32-input-mode, Rückgabe
//        true (xterm.js behandelt die Taste) bzw. false (gesendet oder Zwischenablage, dann preventDefault), tote
//        Taste/Komposition an xterm.js, Kennzeichen „Nutzereingabe“ wie Windows Terminal (Terminal::IsInputKey) und
//        die Auswahl der Ereignisarten für attachCustomKeyEventHandler (keydown, keyup; keypress an pipeline.keyPress).
//        Die Abhängigkeiten (Modi, Encoder, Zwischenablage, Senden) sind Fälschungen in JS (rig).
//        Tote Tasten: mit dem echten Encoder und einem Modell von Chromium unter Windows
//        (windows()) – jedes Zeichen nach einer toten Taste kommt genau einmal bei Claude an, keine Taste bleibt gedrückt;
//        Enter nach toter Taste: totes Zeichen und Enter je einmal.
//        Kitty: Reihenfolge Zwischenablage → tote Taste → Kitty (Flags ≠ 0) → win32-input-mode, kein einzelnes
//        Kitty-Loslassen nach Kopieren/Einfügen/Auswahl aufheben, Wiederholung ohne Flag 2 als Drücken; dafür
//        nimmt windows() auch den echten Kitty-Encoder.
//        Künstliche Tasten: encodeTyped (Schritte 4–5 als Funktion), syntheticKeyEvent und isInputKey;
//        die Tasten der Schalter-Folge gehen denselben Weg wie getippte (CheckTyped mit picker-sequence.js).
//        Gehaltene künstliche Tasten: encodeHeldKey wie eine echte gehaltene Leertaste.
// Stand: 2026-12-10
namespace ClaudeCockpit.App.JsTests;

public sealed class KeyPipelineTests
{
    private const string Rig = """
        function rig({ win32 = true, encoded = '\u001b[65;30;97;1;0;1_', clipboard = 'pass', kittyFlags = 0, kittyEncoded = null } = {}) {
          const sent = [];
          const clip = [];
          const encodeCalls = [];
          const kittyCalls = [];
          const clipboardCalls = [];
          const modes = { get win32() { return win32; }, get kittyFlags() { return kittyFlags; } };
          const pipeline = createKeyPipeline({
            modes,
            encodeWin32: (ev, keyDown) => { encodeCalls.push([ev.key, keyDown]); return encoded; },
            encodeKitty: (ev, keyDown, flags) => { kittyCalls.push([ev.key, keyDown, flags]); return kittyEncoded; },
            clipboardAction: (ev, keyDown) => { clipboardCalls.push([ev.key, keyDown]); return clipboard; },
            onClipboard: action => clip.push(action),
            send: (data, userInput) => sent.push([data, userInput]),
          });
          return { sent, clip, encodeCalls, kittyCalls, clipboardCalls, pipeline };
        }
        function key(fields) {
          const ev = {
            type: 'keydown', key: 'a', code: 'KeyA', keyCode: 65, shiftKey: false, ctrlKey: false, altKey: false,
            repeat: false, isComposing: false, prevented: 0, ...fields,
          };
          ev.preventDefault = () => { ev.prevented++; };
          return ev;
        }
        """;

    // Modell von Chromium unter Windows für tote Tasten (abgerufen 2026-10-20):
    // - ui/base/ime/win/input_method_win_base.cc: Zu jedem WM_KEYDOWN holt Chromium die WM_CHARs ab, die Windows
    //   dafür erzeugt. Bei genau einem WM_CHAR wird dieses Zeichen ev.key („If only 1 WM_CHAR per the key event, set
    //   it as the character of it“), sonst bleibt ev.key das Zeichen der Taste selbst. Jedes WM_CHAR wird ein eigenes
    //   Zeichen-Ereignis (kChar).
    // - third_party/blink/renderer/core/frame/web_frame_widget_impl.cc: Nach einem verhinderten keydown
    //   (preventDefault) unterdrückt Blink nur das erste Zeichen-Ereignis (suppress_next_keypress_event_, „only
    //   applies to the current keyPress event“); jedes weitere wird ein keypress.
    // - xterm.js 6.0.0: Jedes keypress geht als Text an onData (_keyPress → triggerDataEvent).
    // Die Encoder sind die echten (encodeKey ohne Strg-Tabelle, encodeKitty ohne Layout-Tabelle).
    // claude = was bei Claude ankommt, in Reihenfolge: ['win32', Sequenz], ['kitty', Sequenz] oder ['text', Zeichen].
    // windows({ kittyFlags, clipboard }) – Kitty-Flags wie nach CSI > flags u; clipboard(ev, keyDown) wie
    // clipboardAction (Standard: 'pass').
    private const string Windows = """
        function windows({ kittyFlags = 0, clipboard = () => 'pass', windowKey = () => false } = {}) {
          const claude = [];
          const pipeline = createKeyPipeline({
            modes: { win32: true, kittyFlags },
            encodeWin32: (ev, keyDown) => encodeKey(ev, keyDown, null),
            encodeKitty: (ev, keyDown, flags) => encodeKitty(ev, keyDown, flags, null),
            isWindowKey: windowKey,
            clipboardAction: clipboard,
            onClipboard: () => {},
            send: data => claude.push([/_$/.test(data) ? 'win32' : 'kitty', data]),
          });
          function press(fields, chars) {
            const ev = key({ type: 'keydown', ...fields });
            if (chars.length === 1) ev.key = chars[0];
            const result = pipeline(ev, true);
            const keypresses = ev.prevented > 0 ? chars.slice(1) : chars;
            for (const ch of keypresses) {
              // Zeichen-Ereignis: zuerst der Handler (toKeyEventHandler → pipeline.keyPress), dann xterm.js (_keyPress).
              const kp = key({ type: 'keypress', ...fields, key: ch === '\r' ? 'Enter' : ch });
              const toXterm = typeof pipeline.keyPress === 'function' ? pipeline.keyPress(kp) : true;
              if (toXterm !== false) claude.push(['text', ch]);
            }
            return { result, prevented: ev.prevented };
          }
          function release(fields) {
            const ev = key({ type: 'keyup', ...fields });
            return { result: pipeline(ev, false), prevented: ev.prevented };
          }
          return { claude, press, release };
        }
        // Felder jeder win32-Sequenz einer Sendung: { vk, uc, kd }.
        function win32Events(data) {
          return [...data.matchAll(/\u001b\[(\d+);(\d+);(\d+);(\d+);(\d+);(\d+)_/g)]
            .map(m => ({ vk: Number(m[1]), uc: Number(m[3]), kd: Number(m[4]) }));
        }
        // Zeichen, die Claude bekommt: Text aus onData und Uc jeder gedrückten win32-Taste. Ein doppelt gesendetes
        // Zeichen (Text und win32-Sequenz) stünde hier zweimal.
        function typed(claude) {
          return claude.map(([kind, data]) => kind === 'text'
            ? data
            : win32Events(data).filter(e => e.kd === 1 && e.uc !== 0).map(e => String.fromCharCode(e.uc)).join(''))
            .join('');
        }
        // Vk, die nach allen win32-Sequenzen noch gedrückt sind (keydown ohne späteres keyup).
        function stillPressed(claude) {
          const down = new Set();
          for (const [kind, data] of claude) {
            if (kind !== 'win32') continue;
            for (const e of win32Events(data)) e.kd === 1 ? down.add(e.vk) : down.delete(e.vk);
          }
          return [...down];
        }
        // Tasten im deutschen Layout
        const CIRCUMFLEX = { key: 'Dead', code: 'Backquote', keyCode: 220 };
        const GRAVE = { key: 'Dead', code: 'Equal', keyCode: 221, shiftKey: true };
        const SHIFT = { key: 'Shift', code: 'ShiftLeft', keyCode: 16, shiftKey: true };
        const SHIFT_UP = { key: 'Shift', code: 'ShiftLeft', keyCode: 16 };
        const SPACE = { key: ' ', code: 'Space', keyCode: 32 };
        const letter = (ch, extra = {}) => ({ key: ch, code: 'Key' + ch.toUpperCase(), keyCode: ch.toUpperCase().charCodeAt(0), ...extra });
        const PASSED = { result: true, prevented: 0 };
        const ENCODED = { result: false, prevented: 1 };
        """;

    private static void Check(string body) => JsModule.Load("key-pipeline.js").Check(Rig + "\n" + body);

    private static void CheckWindows(string body) =>
        JsModule.Load("key-pipeline.js", "win32-input.js", "kitty-input.js").Check(Rig + "\n" + Windows + "\n" + body);

    private static void CheckTyped(string body) =>
        JsModule.Load("key-pipeline.js", "win32-input.js", "kitty-input.js", "picker-sequence.js")
            .Check(Rig + "\n" + Windows + "\n" + body);

    // ---- Künstliche Tasten ----

    [Fact]
    public void Getippte_und_künstliche_Tasten_gehen_denselben_Weg() => CheckTyped("""
        const allKeys = [KEYS.ENTER, KEYS.ESCAPE, KEYS.BACKSPACE, KEYS.LEFT, KEYS.UP, KEYS.RIGHT, KEYS.DOWN, KEYS.S, ...textKeys('/az')];
        for (const flags of [0, 5]) {
          const deps = {
            modes: { win32: true, kittyFlags: flags },
            encodeWin32: (ev, keyDown) => encodeKey(ev, keyDown, null),
            encodeKitty: (ev, keyDown, f) => encodeKitty(ev, keyDown, f, null),
          };
          for (const k of allKeys) {
            const w = windows({ kittyFlags: flags });
            w.press({ key: k.key, code: k.code, keyCode: k.keyCode }, []);
            w.release({ key: k.key, code: k.code, keyCode: k.keyCode });
            const expected = [true, false]
              .map(down => encodeTyped(syntheticKeyEvent(k, down), down, deps))
              .filter(data => data !== null)
              .map(data => [/_$/.test(data) ? 'win32' : 'kitty', data]);
            eq(w.claude, expected, `${k.code} mit Flags ${flags}: Pipeline = encodeTyped`);
            eq(expected.length >= 1 && expected[0][1].length > 0, true, `${k.code} mit Flags ${flags}: Drücken kodiert`);
          }
        }
        const win32Only = { modes: { win32: true, kittyFlags: 0 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null), encodeKitty: () => null };
        eq(encodeTyped(syntheticKeyEvent(KEYS.S, true), true, win32Only), '\u001b[83;31;115;1;0;1_', 's nur win32');
        const kitty5 = { modes: { win32: true, kittyFlags: 5 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null),
          encodeKitty: (ev, kd, f) => encodeKitty(ev, kd, f, null) };
        eq(encodeTyped(syntheticKeyEvent(KEYS.ESCAPE, true), true, kitty5), '\u001b[27u', 'Esc mit Flags 5');
        const none = { modes: { win32: false, kittyFlags: 0 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null), encodeKitty: () => null };
        eq(encodeTyped(syntheticKeyEvent(KEYS.ENTER, true), true, none), null, 'win32 aus, Flags 0 → null');
        """);

    [Fact]
    public void EncodeTyped_Kitty_vor_win32_skipKitty_und_leere_Antwort() => Check("""
        const calls = [];
        const deps = (kitty, win32, win32Mode = true, flags = 1) => ({
          modes: { win32: win32Mode, kittyFlags: flags },
          encodeKitty: (ev, kd, f) => { calls.push('kitty' + f); return kitty; },
          encodeWin32: () => { calls.push('win32'); return win32; },
        });
        const ev = key();
        eq(encodeTyped(ev, true, deps('K', 'W')), 'K', 'Kitty zuerst');
        eq(encodeTyped(ev, true, deps(null, 'W')), 'W', 'Kitty null → win32');
        eq(encodeTyped(ev, true, deps('', 'W')), 'W', 'Kitty leer → win32');
        eq(encodeTyped(ev, true, deps('K', 'W'), true), 'W', 'skipKitty → win32');
        eq(encodeTyped(ev, true, deps('K', 'W', false)), 'K', 'ohne win32-Modus gilt Kitty');
        eq(encodeTyped(ev, true, deps(null, 'W', false)), null, 'weder noch → null');
        eq(encodeTyped(ev, true, deps('K', '', true, 0)), null, 'win32 leer → null');
        eq(calls.includes('kitty0'), false, 'Kitty bei Flags 0 nie gefragt');
        eq(encodeTyped(ev, true, { modes: { win32: true }, encodeWin32: () => 'W' }), 'W', 'ohne encodeKitty und ohne Flags');
        """);

    // Der Diktat-Knopf hält die Leertaste über encodeHeldKey (terminal.js holdKey) – Drücken,
    // Wiederholungen und Loslassen genau wie eine echte gehaltene Leertaste durch die Pipeline.
    // Nur das erste Drücken ist „Eingabe“ für xterm (Rollen ans Ende, Auswahl aufheben); Wiederholungen und
    // Loslassen gehen mit term.input(data, false), die Kodierung bleibt gleich. terminal.js ist ohne Fenster nicht ladbar
    // (createTerminal braucht xterm und DOM), deshalb sperrt dieser Quelltext-Test die Form des Aufrufs.
    [Fact]
    public void HoldKey_meldet_nur_das_erste_Drücken_als_Eingabe()
    {
        var src = File.ReadAllText(Path.Combine(JsModule.Root, "terminal.js"));
        var start = src.IndexOf("holdKey(k, phase) {", StringComparison.Ordinal);
        Assert.True(start > 0, "holdKey nicht gefunden");
        var body = src.Substring(start, src.IndexOf("screenSnapshot()", start, StringComparison.Ordinal) - start);
        Assert.Contains("const first = phase === 'down' && !(k && heldKeys.has(k.code));", body);
        Assert.Contains("term.input(data, first)", body);
        Assert.DoesNotContain("phase === 'down')", body.Replace("const first = phase === 'down' &&", ""));
        Assert.True(body.IndexOf("const first", StringComparison.Ordinal) < body.IndexOf("encodeHeldKey(k", StringComparison.Ordinal),
            "first muss vor encodeHeldKey berechnet werden (es füllt heldKeys)");
    }

    // typeText tippt Text für den Sitzungswechsel wie sendKeys mit Herkunft 'synthetic'
    // (onUserInput meldet ihn nicht). terminal.js ist ohne Fenster nicht ladbar; dieser Quelltext-Test sperrt die Form des Aufrufs.
    [Fact]
    public void typeText_meldet_keine_Eingabe()
    {
        var src = File.ReadAllText(Path.Combine(JsModule.Root, "terminal.js"));
        var start = src.IndexOf("typeText(text) {", StringComparison.Ordinal);
        Assert.True(start > 0, "typeText nicht gefunden");
        var body = src.Substring(start, src.IndexOf("holdKey(k, phase) {", start, StringComparison.Ordinal) - start);
        Assert.Contains("withOrigin('synthetic'", body);
        Assert.Contains("term.input(text, true)", body);
        Assert.Contains("typeof text !== 'string' || text === ''", body);
    }

    [Fact]
    public void Gehaltene_künstliche_Taste_wie_eine_gehaltene_Leertaste() => CheckTyped("""
        const space = { key: ' ', code: 'Space', keyCode: 32 };
        for (const flags of [0, 5, 10, 31]) {
          const deps = {
            modes: { win32: true, kittyFlags: flags },
            encodeWin32: (ev, keyDown) => encodeKey(ev, keyDown, null),
            encodeKitty: (ev, keyDown, f) => encodeKitty(ev, keyDown, f, null),
          };
          const w = windows({ kittyFlags: flags });
          w.press(SPACE, []);
          w.press({ ...SPACE, repeat: true }, []);
          w.press({ ...SPACE, repeat: true }, []);
          w.release(SPACE);
          const held = new Set();
          const ours = [];
          for (const phase of ['down', 'down', 'down', 'up']) {
            const data = encodeHeldKey(space, phase, held, deps);
            if (data !== null) ours.push([/_$/.test(data) ? 'win32' : 'kitty', data]);
          }
          eq(ours, w.claude, `Flags ${flags}: wie eine echte gehaltene Leertaste`);
          eq(held.size, 0, `Flags ${flags}: nach dem Loslassen nichts mehr gehalten`);
        }
        const win32 = { modes: { win32: true, kittyFlags: 0 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null), encodeKitty: () => null };
        const held = new Set();
        eq([encodeHeldKey(space, 'down', held, win32), encodeHeldKey(space, 'down', held, win32), encodeHeldKey(space, 'up', held, win32)],
           ['\u001b[32;57;32;1;0;1_', '\u001b[32;57;32;1;0;1_', '\u001b[32;57;32;0;0;1_'], 'win32 wie in der Messung V1');
        eq(encodeHeldKey(space, 'up', held, win32), null, 'Loslassen ohne gehaltene Taste: nichts');
        const kitty10 = { modes: { win32: true, kittyFlags: 10 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null),
          encodeKitty: (ev, kd, f) => encodeKitty(ev, kd, f, null) };
        const k = new Set();
        const seq = ['down', 'down', 'up'].map(p => encodeHeldKey(space, p, k, kitty10));
        eq([seq[0].endsWith(':2u'), seq[1].endsWith(':2u'), seq[2].endsWith(':3u')], [false, true, true], 'Kitty mit Flag 2: Wiederholung Art 2, Loslassen Art 3');
        const none = { modes: { win32: false, kittyFlags: 0 }, encodeWin32: (ev, kd) => encodeKey(ev, kd, null), encodeKitty: () => null };
        const nothing = new Set();
        eq([encodeHeldKey(space, 'down', nothing, none), nothing.size], [null, 0], 'nicht kodierbar: null, nichts gehalten');
        eq(encodeHeldKey(space, 'hold', new Set(), win32), null, 'unbekannte Phase');
        eq(syntheticKeyEvent(space, true, true).repeat, true, 'syntheticKeyEvent mit Wiederholung');
        eq(syntheticKeyEvent(space, false, true).repeat, false, 'Loslassen ist nie eine Wiederholung');
        """);

    [Fact]
    public void SyntheticKeyEvent_hat_genau_die_Felder_die_Encoder_und_Pipeline_lesen() => Check("""
        const down = syntheticKeyEvent({ key: 's', code: 'KeyS', keyCode: 83 }, true);
        eq([down.type, down.key, down.code, down.keyCode], ['keydown', 's', 'KeyS', 83], 'Taste');
        eq([down.shiftKey, down.ctrlKey, down.altKey, down.metaKey, down.repeat, down.isComposing], [false, false, false, false, false, false], 'Modifier aus');
        eq([down.getModifierState('AltGraph'), down.getModifierState('CapsLock')], [false, false], 'getModifierState');
        eq(typeof down.preventDefault, 'function', 'preventDefault');
        eq(down.preventDefault(), undefined, 'preventDefault tut nichts');
        eq(syntheticKeyEvent({ key: 's', code: 'KeyS', keyCode: 83 }, false).type, 'keyup', 'Loslassen');
        """);

    [Fact]
    public void IsInputKey_wie_Windows_Terminal() => Check("""
        for (const keyCode of [0x10, 0x11, 0x12, 0xa0, 0xa1, 0xa2, 0xa3, 0xa4, 0xa5, 0x5b, 0x5c, 0x2c]) {
          eq(isInputKey({ keyCode }), false, 'keine Eingabe: ' + keyCode);
        }
        for (const keyCode of [65, 13, 27, 37, 0xBF, 229]) eq(isInputKey({ keyCode }), true, 'Eingabe: ' + keyCode);
        // handleKey meldet weiter nur das Drücken einer Eingabetaste als Nutzereingabe.
        const { sent, pipeline } = rig();
        pipeline(key({ keyCode: 65 }), true);
        pipeline(key({ type: 'keyup', keyCode: 65 }), false);
        pipeline(key({ key: 'Shift', code: 'ShiftLeft', keyCode: 16 }), true);
        eq(sent.map(([, user]) => user), [true, false, false], 'Drücken: ja, Loslassen und Umschalt: nein');
        """);

    [Fact]
    public void Win32_aus_xterm_behandelt_die_Taste() => Check("""
        const { sent, clip, encodeCalls, pipeline } = rig({ win32: false });
        const ev = key();
        eq(pipeline(ev, true), true, 'keydown → true');
        eq(pipeline(key({ type: 'keyup' }), false), true, 'keyup → true');
        eq(sent, [], 'nichts gesendet');
        eq(clip, [], 'keine Zwischenablage');
        eq(encodeCalls, [], 'Encoder nicht gefragt');
        eq(ev.prevented, 0, 'kein preventDefault');
        """);

    [Fact]
    public void Win32_an_sendet_die_Sequenz_und_liefert_false() => Check("""
        const { sent, clip, encodeCalls, pipeline } = rig({ win32: true, encoded: '\u001b[13;28;13;1;16;1_' });
        const ev = key({ key: 'Enter', code: 'Enter', keyCode: 13, shiftKey: true });
        eq(pipeline(ev, true), false, 'xterm.js tut nichts');
        eq(sent, [['\u001b[13;28;13;1;16;1_', true]], 'Sequenz gesendet, als Nutzereingabe');
        eq(encodeCalls, [['Enter', true]], 'Encoder mit keyDown = true gefragt');
        eq(ev.prevented, 1, 'preventDefault genau einmal (kein keypress, kein input)');
        eq(clip, [], 'keine Zwischenablage');
        """);

    [Fact]
    public void Losgelassene_Taste_wird_gesendet() => Check("""
        const { sent, encodeCalls, pipeline } = rig({ encoded: '\u001b[13;28;13;0;0;1_' });
        const ev = key({ type: 'keyup', key: 'Enter', code: 'Enter', keyCode: 13 });
        eq(pipeline(ev, false), false, 'keyup gesendet → false');
        eq(encodeCalls, [['Enter', false]], 'Encoder mit keyDown = false gefragt');
        eq(sent, [['\u001b[13;28;13;0;0;1_', false]], 'keyup ist keine Nutzereingabe');
        eq(ev.prevented, 1, 'preventDefault');
        """);

    [Fact]
    public void Tote_Taste_geht_an_xterm() => Check("""
        const { sent, clip, pipeline } = rig({ encoded: null });
        const ev = key({ key: 'Dead', code: 'Backquote', keyCode: 220 });
        eq(pipeline(ev, true), true, 'Encoder null → true');
        eq(pipeline(key({ type: 'keyup', key: 'Dead', code: 'Backquote', keyCode: 220 }), false), true, 'auch keyup');
        eq(sent, [], 'nichts gesendet');
        eq(clip, [], 'keine Zwischenablage');
        eq(ev.prevented, 0, 'kein preventDefault (xterm.js und der Browser setzen das Zeichen zusammen)');
        """);

    [Fact]
    public void Kopieren_geht_nicht_an_Claude() => Check("""
        for (const win32 of [true, false]) {
          const { sent, clip, encodeCalls, clipboardCalls, pipeline } = rig({ win32, clipboard: 'copy' });
          const ev = key({ key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true });
          eq(pipeline(ev, true), false, `win32 ${win32}: false`);
          eq(clip, ['copy'], `win32 ${win32}: onClipboard('copy')`);
          eq(sent, [], `win32 ${win32}: nichts an Claude`);
          eq(encodeCalls, [], `win32 ${win32}: Encoder nicht gefragt`);
          eq(clipboardCalls, [['c', true]], `win32 ${win32}: clipboardAction(ev, true)`);
          eq(ev.prevented, 1, `win32 ${win32}: preventDefault (kein copy-Ereignis des Browsers)`);
        }
        """);

    [Fact]
    public void Einfügen_geht_nicht_an_Claude() => Check("""
        for (const win32 of [true, false]) {
          const { sent, clip, pipeline } = rig({ win32, clipboard: 'paste' });
          const ev = key({ key: 'v', code: 'KeyV', keyCode: 86, ctrlKey: true });
          eq(pipeline(ev, true), false, `win32 ${win32}: false`);
          eq(clip, ['paste'], `win32 ${win32}: onClipboard('paste')`);
          eq(sent, [], `win32 ${win32}: nichts an Claude`);
          eq(ev.prevented, 1, `win32 ${win32}: preventDefault (kein paste-Ereignis des Browsers, sonst doppelt)`);
        }
        """);

    [Fact]
    public void Auswahl_aufheben_geht_nicht_an_Claude() => Check("""
        // Task 11: Esc bei bestehender Auswahl hebt sie auf und geht nicht an Claude (wie WT,
        // ControlCore::TrySendKeyEvent). clipboardAction meldet das als 'deselect'.
        for (const win32 of [true, false]) {
          const { sent, clip, encodeCalls, pipeline } = rig({ win32, clipboard: 'deselect' });
          const ev = key({ key: 'Escape', code: 'Escape', keyCode: 27 });
          eq(pipeline(ev, true), false, `win32 ${win32}: false`);
          eq(clip, ['deselect'], `win32 ${win32}: onClipboard('deselect')`);
          eq(sent, [], `win32 ${win32}: nichts an Claude`);
          eq(encodeCalls, [], `win32 ${win32}: Encoder nicht gefragt`);
          eq(ev.prevented, 1, `win32 ${win32}: preventDefault (xterm.js sendet kein ESC)`);
        }
        """);

    [Fact]
    public void Alles_markieren_geht_nicht_an_Claude() => Check("""
        // Strg+Umschalt+A markiert alles (WT Terminal.SelectAll); clipboardAction meldet 'select-all'.
        for (const win32 of [true, false]) {
          const { sent, clip, encodeCalls, pipeline } = rig({ win32, clipboard: 'select-all' });
          const ev = key({ key: 'A', code: 'KeyA', keyCode: 65, ctrlKey: true, shiftKey: true });
          eq(pipeline(ev, true), false, `win32 ${win32}: false`);
          eq(clip, ['select-all'], `win32 ${win32}: onClipboard('select-all')`);
          eq(sent, [], `win32 ${win32}: nichts an Claude`);
          eq(encodeCalls, [], `win32 ${win32}: Encoder nicht gefragt`);
          eq(ev.prevented, 1, `win32 ${win32}: preventDefault`);
        }
        """);

    [Fact]
    public void Zwischenablage_wird_auch_beim_Loslassen_gefragt() => Check("""
        const { sent, clipboardCalls, pipeline } = rig();
        pipeline(key({ type: 'keyup', key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true }), false);
        eq(clipboardCalls, [['c', false]], 'clipboardAction(ev, false) – die Entscheidung liegt dort (Task 11)');
        eq(sent.length, 1, 'pass → Encoder');
        """);

    [Fact]
    public void Unbekannte_Antwort_der_Zwischenablage_gilt_als_pass() => Check("""
        for (const answer of [undefined, null, '', 'cut', 'COPY']) {
          const { sent, clip, pipeline } = rig({ clipboard: answer });
          eq(pipeline(key(), true), false, `${JSON.stringify(answer)}: Encoder sendet`);
          eq(clip, [], `${JSON.stringify(answer)}: keine Zwischenablage`);
          eq(sent.length, 1, `${JSON.stringify(answer)}: gesendet`);
        }
        """);

    [Fact]
    public void Nutzereingabe_nur_bei_gedrückter_Eingabetaste() => Check("""
        // Windows Terminal: Terminal::IsInputKey – alles außer Strg, Alt, Umschalt (auch links/rechts),
        // Windows-Tasten und Druck; nur bei keydown scrollt WT nach unten und hebt die Auswahl auf.
        const cases = [
          ['a', 65, true, true],
          ['a', 65, false, false],
          ['Enter', 13, true, true],
          ['CapsLock', 20, true, true],
          ['F1', 112, true, true],
          ['Shift', 16, true, false],
          ['Control', 17, true, false],
          ['Alt', 18, true, false],
          ['AltGraph', 18, true, false],
          ['Meta', 91, true, false],
          ['Meta', 92, true, false],
          ['PrintScreen', 44, true, false],
          ['Shift', 160, true, false],
          ['Shift', 161, true, false],
          ['Control', 162, true, false],
          ['Control', 163, true, false],
          ['Alt', 164, true, false],
          ['Alt', 165, true, false],
        ];
        for (const [name, keyCode, keyDown, expected] of cases) {
          const { sent, pipeline } = rig();
          pipeline(key({ type: keyDown ? 'keydown' : 'keyup', key: name, keyCode }), keyDown);
          eq(sent[0][1], expected, `${name} (${keyCode}) ${keyDown ? '↓' : '↑'}`);
        }
        """);

    [Fact]
    public void Wiederholung_wird_gesendet() => Check("""
        const { sent, pipeline } = rig({ encoded: '\u001b[32;57;32;1;0;1_' });
        eq(pipeline(key({ key: ' ', code: 'Space', keyCode: 32, repeat: true }), true), false, 'gehaltene Leertaste');
        eq(pipeline(key({ key: ' ', code: 'Space', keyCode: 32, repeat: true }), true), false, 'zweite Wiederholung');
        eq(sent, [['\u001b[32;57;32;1;0;1_', true], ['\u001b[32;57;32;1;0;1_', true]], 'jede Wiederholung gesendet (Diktat)');
        """);

    [Fact]
    public void Modus_wird_bei_jeder_Taste_neu_gelesen() => Check("""
        let on = false;
        const sent = [];
        const pipeline = createKeyPipeline({
          modes: { get win32() { return on; } },
          encodeWin32: () => 'SEQ',
          clipboardAction: () => 'pass',
          onClipboard: () => {},
          send: data => sent.push(data),
        });
        eq(pipeline(key(), true), true, 'aus');
        on = true;
        eq(pipeline(key(), true), false, 'an (CSI ? 9001 h nach dem Aufbau)');
        on = false;
        eq(pipeline(key(), true), true, 'wieder aus');
        eq(sent, ['SEQ'], 'nur einmal gesendet');
        """);

    [Fact]
    public void Zeichen_nach_toter_Taste_geht_an_xterm() => CheckWindows("""
        // ^ dann e: Windows setzt ê zusammen (ein WM_CHAR, ev.key = 'ê').
        const w = windows();
        eq(w.press(CIRCUMFLEX, []), PASSED, 'tote Taste → xterm.js');
        eq(w.release(CIRCUMFLEX), PASSED, 'tote Taste losgelassen → xterm.js');
        eq(w.press(letter('e'), ['ê']), PASSED, 'e → xterm.js, ohne preventDefault, nicht kodiert');
        eq(w.claude, [['text', 'ê']], 'nur der Text ê, keine win32-Sequenz für das Drücken');
        eq(typed(w.claude), 'ê', 'ê kommt genau einmal an');
        """);

    [Fact]
    public void Gravis_und_n_ergeben_beide_Zeichen() => CheckWindows("""
        // `npm` und Leertaste: ` nimmt n nicht auf → zwei WM_CHARs (` und n), ev.key bleibt 'n'. Das letzte ` nimmt
        // die Leertaste auf → ein WM_CHAR. Vor dem Fix ging das erste ` verloren (Review Task 10, Wichtig 1), und n kam
        // zusätzlich als keypress an, weil Blink nur das erste Zeichen-Ereignis unterdrückt.
        const w = windows();
        w.press(SHIFT, []);
        eq(w.press(GRAVE, []), PASSED, 'tote Taste ` → xterm.js');
        w.release(GRAVE);
        w.release(SHIFT_UP);
        eq(w.press(letter('n'), ['`', 'n']), PASSED, 'n nach ` → xterm.js');
        w.release(letter('n'));
        for (const ch of 'pm') {
          eq(w.press(letter(ch), [ch]), ENCODED, `${ch} wieder kodiert`);
          w.release(letter(ch));
        }
        w.press(SHIFT, []);
        w.press(GRAVE, []);
        w.release(GRAVE);
        w.release(SHIFT_UP);
        eq(w.press(SPACE, ['`']), PASSED, 'Leertaste nach ` → xterm.js');
        w.release(SPACE);
        eq(typed(w.claude), '`npm`', 'beide Backticks, jedes Zeichen genau einmal');
        eq(stillPressed(w.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Tote_Taste_und_Leertaste_ergeben_das_tote_Zeichen() => CheckWindows("""
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        eq(w.press(SPACE, ['^']), PASSED, 'Leertaste nach ^ → xterm.js (ev.key = ^)');
        eq(typed(w.claude), '^', 'nur ^, kein Leerzeichen');
        """);

    [Fact]
    public void Umschalt_zwischen_toter_Taste_und_Buchstabe() => CheckWindows("""
        // ^, dann Umschalt+e → Ê: Umschalt selbst geht als win32-Sequenz hinaus und lässt den Merker stehen.
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        eq(w.press(SHIFT, []), ENCODED, 'Umschalt gedrückt → win32');
        eq(w.press(letter('E', { shiftKey: true }), ['Ê']), PASSED, 'Umschalt+e → xterm.js');
        w.release(letter('E', { shiftKey: true }));
        eq(w.release(SHIFT_UP), ENCODED, 'Umschalt losgelassen → win32');
        eq(typed(w.claude), 'Ê', 'Ê genau einmal');
        eq(stillPressed(w.claude), [], 'Umschalt ist wieder losgelassen');
        """);

    [Fact]
    public void Merker_gilt_nur_für_ein_keydown() => CheckWindows("""
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        eq(w.press(letter('e'), ['ê']), PASSED, 'erste Taste nach ^ → xterm.js');
        w.release(letter('e'));
        eq(w.press(letter('a'), ['a']), ENCODED, 'zweite Taste wieder win32');
        eq(w.press(letter('e'), ['e']), ENCODED, 'auch dieselbe Taste noch einmal');
        eq(typed(w.claude), 'êae', 'jedes Zeichen genau einmal, in der Reihenfolge');
        """);

    [Fact]
    public void Keine_Doppelsendung_nach_toter_Taste() => CheckWindows("""
        // Für jede Taste nach der toten: kein Encoder-Aufruf, nichts gesendet, kein preventDefault beim Drücken
        // (sonst käme das Zeichen über onData und als win32-Sequenz an).
        const cases = [
          ['^ e', CIRCUMFLEX, letter('e'), ['ê'], 'ê'],
          ['` n', GRAVE, letter('n'), ['`', 'n'], '`n'],
          ['^ Leertaste', CIRCUMFLEX, SPACE, ['^'], '^'],
        ];
        for (const [name, dead, next, chars, expected] of cases) {
          const calls = [];
          const sent = [];
          const pipeline = createKeyPipeline({
            modes: { win32: true },
            encodeWin32: (ev, keyDown) => { calls.push([ev.key, keyDown]); return encodeKey(ev, keyDown, null); },
            clipboardAction: () => 'pass',
            onClipboard: () => {},
            send: data => sent.push(data),
          });
          pipeline(key({ type: 'keydown', ...dead }), true);
          pipeline(key({ type: 'keyup', ...dead }), false);
          calls.length = 0;
          const ev = key({ type: 'keydown', ...next });
          if (chars.length === 1) ev.key = chars[0];
          eq(pipeline(ev, true), true, `${name}: xterm.js behandelt die Taste`);
          eq(calls, [], `${name}: Encoder nicht gefragt`);
          eq(sent, [], `${name}: nichts als win32-Sequenz gesendet`);
          eq(ev.prevented, 0, `${name}: kein preventDefault (die Zeichen kommen über onData)`);
          const w = windows();
          w.press(dead, []);
          w.release(dead);
          w.press(next, chars);
          w.release(next);
          eq(typed(w.claude), expected, `${name}: jedes Zeichen genau einmal`);
        }
        """);

    [Fact]
    public void Loslassen_nach_toter_Taste_wird_gesendet() => CheckWindows("""
        // Wie Windows Terminal (Terminal::SendKeyEvent gibt nur das Drücken an den Zeichenweg, das Loslassen geht
        // als Tastenereignis hinaus). Rückgabe true: xterm.js hat das keypress dieser Taste behandelt und setzt
        // seinen Zustand erst beim keyup zurück (_keyUp → _keyPressHandled = false).
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        w.press(letter('e'), ['ê']);
        eq(w.release(letter('e')), PASSED, 'keyup → true, ohne preventDefault');
        eq(w.claude, [['text', 'ê'], ['win32', '\u001b[69;18;101;0;0;1_']], 'Loslassen genau einmal gesendet');
        eq(w.release(letter('e')), ENCODED, 'ein weiteres keyup derselben Taste wieder wie immer');
        eq(stillPressed(w.claude), [], 'keine Taste bleibt bei Claude gedrückt');
        """);

    [Fact]
    public void Wiederholung_nach_toter_Taste_wird_kodiert() => CheckWindows("""
        // Gehaltene Taste nach der toten: Die Wiederholungen gehen als win32-Sequenz hinaus, das Loslassen auch.
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        eq(w.press(letter('n'), ['^', 'n']), PASSED, 'erstes Drücken → xterm.js');
        eq(w.press(letter('n', { repeat: true }), ['n']), ENCODED, 'Wiederholung → win32');
        eq(w.release(letter('n')), PASSED, 'Loslassen gesendet, xterm.js bekommt es auch');
        eq(typed(w.claude), '^nn', 'jedes Zeichen genau einmal');
        eq(stillPressed(w.claude), [], 'n ist bei Claude losgelassen');
        """);

    [Fact]
    public void Loslassen_einer_anderen_Taste_lässt_den_Merker_stehen() => CheckWindows("""
        // Schnelles Tippen: a ↓, ^ ↓, a ↑, e ↓. Das Loslassen von a geht wie immer hinaus und ändert den Merker nicht.
        const w = windows();
        w.press(letter('a'), ['a']);
        w.press(CIRCUMFLEX, []);
        eq(w.release(letter('a')), ENCODED, 'a losgelassen → win32');
        w.release(CIRCUMFLEX);
        eq(w.press(letter('e'), ['ê']), PASSED, 'e → xterm.js');
        w.release(letter('e'));
        eq(typed(w.claude), 'aê', 'a und ê');
        eq(stillPressed(w.claude), [], 'keine Taste bleibt gedrückt');
        """);

    [Fact]
    public void Tasten_ohne_Zeichen_lassen_den_Merker_stehen() => CheckWindows("""
        // Pfeiltasten, F-Tasten und Modifier erzeugen kein Zeichen; Windows hält die tote Taste so lange fest.
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        const LEFT = { key: 'ArrowLeft', code: 'ArrowLeft', keyCode: 37 };
        eq(w.press(LEFT, []), ENCODED, 'Pfeil links → win32');
        w.release(LEFT);
        const F1 = { key: 'F1', code: 'F1', keyCode: 112 };
        eq(w.press(F1, []), ENCODED, 'F1 (Name mit zwei Zeichen) → win32');
        w.release(F1);
        eq(w.press({ key: 'Control', code: 'ControlLeft', keyCode: 17, ctrlKey: true }, []), ENCODED, 'Strg allein → win32');
        w.release({ key: 'Control', code: 'ControlLeft', keyCode: 17 });
        eq(w.press(letter('n'), ['^', 'n']), PASSED, 'n danach → xterm.js');
        eq(typed(w.claude), '^n', '^ und n');
        """);

    [Fact]
    public void Strg_und_Alt_nach_toter_Taste_werden_kodiert() => CheckWindows("""
        // Mit Strg oder Alt allein ist die Taste ein Kürzel, kein Text: kodieren wie immer; sie verbraucht den Merker.
        const STRG_Z = { key: 'z', code: 'KeyY', keyCode: 90, ctrlKey: true };
        const ALT_N = letter('n', { altKey: true });
        const WIN_N = letter('n', { metaKey: true });
        for (const [name, chord] of [['Strg+Z', STRG_Z], ['Alt+N', ALT_N], ['Win+N', WIN_N]]) {
          const w = windows();
          w.press(CIRCUMFLEX, []);
          w.release(CIRCUMFLEX);
          eq(w.press(chord, []), ENCODED, `${name} → win32`);
          eq(w.press(letter('n'), ['n']), ENCODED, `${name}: n danach wieder win32`);
        }
        """);

    [Fact]
    public void Benannte_Zeichentasten_nach_toter_Taste_werden_kodiert() => CheckWindows("""
        // Tab, Backspace, Esc und Enter mit Strg gehen wie bisher als win32-Sequenz hinaus: Chromium meldet für sie
        // kein keypress (Annahme), also kommt nichts doppelt. Sie verbrauchen den Merker. Ob Windows davor das tote
        // Zeichen liefert, ist offen (Spezifikation 8.1). Enter ohne Strg/Alt/Win: eigener Weg (Prüftabelle T5).
        const cases = [
          ['Tab', { key: 'Tab', code: 'Tab', keyCode: 9 }],
          ['Backspace', { key: 'Backspace', code: 'Backspace', keyCode: 8 }],
          ['Escape', { key: 'Escape', code: 'Escape', keyCode: 27 }],
          ['Strg+Enter', { key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: true }],
        ];
        for (const [name, fields] of cases) {
          const w = windows();
          w.press(CIRCUMFLEX, []);
          w.release(CIRCUMFLEX);
          eq(w.press(fields, []), ENCODED, `${name} → win32`);
          eq(w.press(letter('n'), ['n']), ENCODED, `${name}: n danach wieder win32`);
        }
        """);

    [Fact]
    public void Enter_nach_toter_Taste_sendet_Zeichen_und_Enter_je_einmal() => CheckWindows("""
        // Prüftabelle T5 (2026-10-20): Umschalt+´, dann Enter. Windows liefert zwei WM_CHARs (` und \r), ev.key bleibt
        // 'Enter'. Vorher: Enter kodiert und verhindert → Blink unterdrückte das `, und das \r kam als keypress über
        // xterm.js ein zweites Mal hinaus. Jetzt: kein preventDefault, ` geht als Text an xterm.js, die kodierte
        // Enter-Sequenz schickt die Pipeline beim keypress von Enter.
        const ENTER = { key: 'Enter', code: 'Enter', keyCode: 13 };
        const w = windows();
        w.press(SHIFT, []);
        w.press(GRAVE, []);
        w.release(GRAVE);
        w.release(SHIFT_UP);
        eq(w.press(ENTER, ['`', '\r']), { result: false, prevented: 0 }, 'keydown: xterm.js tut nichts, kein preventDefault');
        eq(w.release(ENTER), PASSED, 'keyup: gesendet, xterm.js bekommt es auch');
        eq(typed(w.claude), '`\r', '` und Enter je einmal, in dieser Reihenfolge');
        eq(stillPressed(w.claude), [], 'keine Taste bleibt gedrückt');
        eq(w.press(letter('n'), ['n']), ENCODED, 'danach wieder kodiert');
        """);

    [Fact]
    public void Enter_nach_toter_Taste_mit_Kitty() => CheckWindows("""
        // Mit Kitty (Flags 5 wie bei Claude): das tote Zeichen als Text, dann Enter bzw. Umschalt+Enter genau einmal
        // als Kitty-Sequenz; Umschalt+Enter bleibt eine neue Zeile (CSI 13;2u), wird also kein Absenden.
        const ENTER = { key: 'Enter', code: 'Enter', keyCode: 13 };
        const cases = [['Enter', ENTER, '\r'], ['Umschalt+Enter', { ...ENTER, shiftKey: true }, '\u001b[13;2u']];
        for (const [name, enter, seq] of cases) {
          const w = windows({ kittyFlags: 5 });
          w.press(CIRCUMFLEX, []);
          w.release(CIRCUMFLEX);
          w.press(enter, ['^', '\r']);
          w.release(enter);
          eq(w.claude.filter(([kind]) => kind !== 'win32'), [['text', '^'], ['kitty', seq]], `${name}: ^, dann ${name} genau einmal`);
          eq(stillPressed(w.claude), [], `${name}: keine Taste bleibt gedrückt`);
        }
        """);

    [Fact]
    public void Enter_nach_toter_Taste_ohne_keypress_geht_beim_Loslassen_hinaus() => CheckWindows("""
        // Kommt kein Zeichen-Ereignis für Enter (Annahme), geht die kodierte Sequenz spätestens beim Loslassen hinaus.
        const ENTER = { key: 'Enter', code: 'Enter', keyCode: 13 };
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        w.press(ENTER, []);
        eq(typed(w.claude), '', 'beim Drücken noch nichts');
        w.release(ENTER);
        eq(typed(w.claude), '\r', 'Enter genau einmal');
        eq(stillPressed(w.claude), [], 'Enter ist losgelassen');
        """);

    [Fact]
    public void Keypress_ohne_wartendes_Enter_geht_an_xterm() => Check("""
        const { sent, pipeline } = rig();
        const ev = key({ type: 'keypress', key: 'Enter', code: 'Enter', keyCode: 13 });
        eq(pipeline.keyPress(ev), true, 'keypress → xterm.js');
        eq(ev.prevented, 0, 'kein preventDefault');
        eq(sent, [], 'nichts gesendet');
        """);

    [Fact]
    public void AltGr_nach_toter_Taste_geht_an_xterm() => CheckWindows("""
        // ^ dann AltGr+Q: Windows schickt ein künstliches Strg vor AltGr (beide win32); ^ nimmt @ nicht auf → zwei WM_CHARs.
        const altGr = { ctrlKey: true, altKey: true, getModifierState: name => name === 'AltGraph' };
        const w = windows();
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        eq(w.press({ key: 'Control', code: 'ControlLeft', keyCode: 17, ctrlKey: true }, []), ENCODED, 'künstliches Strg → win32');
        eq(w.press({ key: 'AltGraph', code: 'AltRight', keyCode: 18, ...altGr }, []), ENCODED, 'AltGr → win32');
        eq(w.press({ key: '@', code: 'KeyQ', keyCode: 81, ...altGr }, ['^', '@']), PASSED, 'AltGr+Q → xterm.js');
        eq(typed(w.claude), '^@', '^ und @');
        """);

    // ---- Kitty: Reihenfolge Zwischenablage → tote Taste → Kitty (Flags ≠ 0) → win32-input-mode ----

    [Fact]
    public void Reihenfolge_Zwischenablage_tote_Taste_Kitty_win32() => Check("""
        const calls = [];
        const pipeline = createKeyPipeline({
          modes: { win32: true, kittyFlags: 1 },
          encodeWin32: ev => { calls.push('win32 ' + ev.key); return ev.key === 'Dead' ? null : 'W'; },
          encodeKitty: ev => { calls.push('kitty ' + ev.key); return ev.key === 'x' || ev.key === 'Dead' ? null : 'K'; },
          clipboardAction: ev => { calls.push('clip ' + ev.key); return 'pass'; },
          onClipboard: () => {},
          send: () => {},
        });
        pipeline(key({ key: 'a' }), true);
        eq(calls, ['clip a', 'kitty a'], 'Kitty liefert eine Sequenz → win32 nicht gefragt');
        calls.length = 0;
        pipeline(key({ key: 'x', code: 'KeyX', keyCode: 88 }), true);
        eq(calls, ['clip x', 'kitty x', 'win32 x'], 'Kitty null → win32');
        pipeline(key({ key: 'Dead', code: 'Backquote', keyCode: 220 }), true);
        calls.length = 0;
        pipeline(key({ key: 'ê', code: 'KeyE', keyCode: 69 }), true);
        eq(calls, ['clip ê'], 'nach toter Taste: nur die Zwischenablage, weder Kitty noch win32');
        """);

    [Fact]
    public void Kitty_vor_win32() => Check("""
        // Wie Windows Terminal (TerminalInput::HandleKey: win32-input-mode nur „&& !_kittyFlags“, Kommentar „We have to
        // prefer the kitty keyboard protocol, because otherwise it would never be used“ – die ConPTY lässt 9001 an).
        const { sent, encodeCalls, kittyCalls, pipeline } = rig({ kittyFlags: 5, kittyEncoded: '\u001b[13;2u' });
        const ev = key({ key: 'Enter', code: 'Enter', keyCode: 13, shiftKey: true });
        eq(pipeline(ev, true), false, 'behandelt');
        eq(kittyCalls, [['Enter', true, 5]], 'Kitty mit den aktuellen Flags gefragt');
        eq(encodeCalls, [], 'win32 nicht gefragt');
        eq(sent, [['\u001b[13;2u', true]], 'Kitty-Sequenz gesendet, als Nutzereingabe');
        eq(ev.prevented, 1, 'preventDefault genau einmal');
        """);

    [Fact]
    public void Kitty_null_nimmt_den_win32_Weg() => Check("""
        // Auftrag: null für Tasten, die als Text gehen; die ConPTY macht aus dem win32-Ereignis das Zeichen.
        const { sent, encodeCalls, kittyCalls, pipeline } = rig({ kittyFlags: 5, kittyEncoded: null });
        eq(pipeline(key(), true), false, 'win32 sendet');
        eq(kittyCalls.length, 1, 'Kitty gefragt');
        eq(encodeCalls, [['a', true]], 'dann win32');
        eq(sent, [['\u001b[65;30;97;1;0;1_', true]], 'win32-Sequenz');
        const empty = rig({ kittyFlags: 1, kittyEncoded: '' });
        eq(empty.pipeline(key(), true), false, 'leerer Text gilt wie null');
        eq(empty.encodeCalls.length, 1, 'win32 gefragt');
        """);

    [Fact]
    public void Kitty_auch_ohne_win32() => Check("""
        // WT kodiert Kitty unabhängig vom win32-input-mode (die ConPTY schaltet 9001 vor dem Ende ab).
        const a = rig({ win32: false, kittyFlags: 1, kittyEncoded: '\u001b[27u' });
        eq(a.pipeline(key({ key: 'Escape', code: 'Escape', keyCode: 27 }), true), false, 'Kitty sendet');
        eq(a.sent, [['\u001b[27u', true]], 'gesendet');
        eq(a.encodeCalls, [], 'win32 aus: nicht gefragt');
        const b = rig({ win32: false, kittyFlags: 1, kittyEncoded: null });
        const ev = key();
        eq(b.pipeline(ev, true), true, 'Kitty null und win32 aus → xterm.js');
        eq(b.encodeCalls, [], 'win32 nicht gefragt');
        eq(b.sent, [], 'nichts gesendet');
        eq(ev.prevented, 0, 'kein preventDefault');
        """);

    [Fact]
    public void Ohne_Kitty_Flags_wird_Kitty_nicht_gefragt() => Check("""
        const { kittyCalls, sent, pipeline } = rig({ kittyFlags: 0, kittyEncoded: 'X' });
        pipeline(key(), true);
        pipeline(key({ type: 'keyup' }), false);
        eq(kittyCalls, [], 'Flags 0: kein Kitty');
        eq(sent.length, 2, 'win32 wie bisher');
        """);

    [Fact]
    public void Zwischenablage_vor_Kitty() => Check("""
        for (const action of ['copy', 'paste', 'deselect']) {
          const { kittyCalls, encodeCalls, sent, clip, pipeline } = rig({ kittyFlags: 5, kittyEncoded: 'X', clipboard: action });
          eq(pipeline(key({ key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true }), true), false, `${action}: behandelt`);
          eq(clip, [action], `${action}: onClipboard`);
          eq(kittyCalls, [], `${action}: Kitty nicht gefragt`);
          eq(encodeCalls, [], `${action}: win32 nicht gefragt`);
          eq(sent, [], `${action}: nichts an Claude`);
        }
        """);

    [Fact]
    public void Kitty_Flags_werden_bei_jeder_Taste_neu_gelesen() => Check("""
        let flags = 0;
        const sent = [];
        const pipeline = createKeyPipeline({
          modes: { win32: true, get kittyFlags() { return flags; } },
          encodeWin32: () => 'W',
          encodeKitty: (ev, keyDown, f) => 'K' + f,
          clipboardAction: () => 'pass',
          onClipboard: () => {},
          send: data => sent.push(data),
        });
        pipeline(key(), true);
        flags = 5;
        pipeline(key(), true);
        flags = 1;
        pipeline(key(), true);
        flags = 0;
        pipeline(key(), true);
        eq(sent, ['W', 'K5', 'K1', 'W'], 'CSI > 5 u, CSI = 1 u, CSI < u nach dem Aufbau wirken sofort');
        """);

    [Fact]
    public void Umschalt_Enter_mit_Kitty() => CheckWindows("""
        // Rauchtest Task 10: Claude fordert CSI > 5 u an; ohne Kitty käme Umschalt+Enter als CR an (Abschicken).
        const ENTER = { key: 'Enter', code: 'Enter', keyCode: 13, shiftKey: true };
        const w = windows({ kittyFlags: 5 });
        eq(w.press(SHIFT, []), ENCODED, 'Umschalt: win32 (Kitty meldet Modifier-Tasten ohne Flag 8 nicht)');
        eq(w.press(ENTER, []), ENCODED, 'Enter: Kitty');
        w.release(ENTER);
        w.release(SHIFT_UP);
        eq(w.claude.filter(([kind]) => kind === 'kitty'), [['kitty', '\u001b[13;2u']], 'genau ESC[13;2u');
        eq(stillPressed(w.claude), [], 'keine win32-Taste bleibt gedrückt');
        """);

    [Fact]
    public void Kein_Loslassen_nach_Kopieren_Einfügen_und_Auswahl_aufheben() => CheckWindows("""
        // Vorgabe des Leads (Review Task 11, ⚠️2): Mit Flag 2 kommt nach einer verbrauchten Taste kein einzelnes
        // Kitty-Loslassen bei Claude an. Das Loslassen geht wie ohne Kitty als win32-Ereignis hinaus (daraus macht die
        // ConPTY keine Eingabe). Mit Flag 8 meldet Kitty Strg selbst – Drücken und Loslassen passen zusammen.
        const CTRL = { key: 'Control', code: 'ControlLeft', keyCode: 17, ctrlKey: true };
        const CTRL_UP = { key: 'Control', code: 'ControlLeft', keyCode: 17 };
        const cases = [
          ['Strg+C', 'copy', { key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true }, CTRL, CTRL_UP],
          ['Strg+V', 'paste', { key: 'v', code: 'KeyV', keyCode: 86, ctrlKey: true }, CTRL, CTRL_UP],
          ['Esc', 'deselect', { key: 'Escape', code: 'Escape', keyCode: 27 }, null, null],
        ];
        for (const flags of [3, 7, 11, 15]) {
          for (const [name, action, chord, mod, modUp] of cases) {
            const w = windows({ kittyFlags: flags, clipboard: (ev, keyDown) => keyDown && ev.code === chord.code ? action : 'pass' });
            if (mod) w.press(mod, []);
            eq(w.press(chord, []), ENCODED, `${name} (${flags}): verbraucht`);
            w.release(chord);
            if (modUp) w.release(modUp);
            const lone = w.claude.filter(([kind, data]) => kind === 'kitty' && !data.startsWith('\u001b[57442;'));
            eq(lone, [], `${name} (${flags}): kein Kitty-Ereignis der verbrauchten Taste`);
            eq(stillPressed(w.claude), [], `${name} (${flags}): keine win32-Taste bleibt gedrückt`);
          }
        }
        // Gegenprobe: ohne Zwischenablage meldet Flag 2 Drücken und Loslassen.
        const C = { key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true };
        const w = windows({ kittyFlags: 3 });
        w.press(C, []);
        w.release(C);
        eq(w.claude.filter(([kind]) => kind === 'kitty'), [['kitty', '\u001b[99;5u'], ['kitty', '\u001b[99;5:3u']], 'Strg+C ohne Auswahl');
        """);

    [Fact]
    public void Alt_F4_geht_nicht_an_Claude() => CheckWindows("""
        // Prüftabelle T16: Ein Fensterkürzel (isWindowKey, im Cockpit windowKeyAction aus cockpit-keys.js) kodiert die
        // Pipeline nicht. Sie ruft preventDefault und liefert false (xterm.js tut nichts); das keydown läuft weiter zum
        // Empfänger am Dokument (main.js), der „close“ sendet. Das Loslassen von F4 kommt wie bei verbrauchten Tasten
        // nicht als Kitty-Ereignis (mit Flag 8 meldet Kitty nur Alt selbst: 57443).
        const ALT = { key: 'Alt', code: 'AltLeft', keyCode: 18, altKey: true };
        const ALT_UP = { key: 'Alt', code: 'AltLeft', keyCode: 18 };
        const F4 = { key: 'F4', code: 'F4', keyCode: 115, altKey: true };
        for (const flags of [0, 5, 7, 15]) {
          const w = windows({ kittyFlags: flags, windowKey: ev => ev.type === 'keydown' && ev.keyCode === 115 && ev.altKey });
          w.press(ALT, []);
          eq(w.press(F4, []), ENCODED, `Alt+F4 (${flags}): verbraucht, xterm.js tut nichts`);
          w.release(F4);
          w.release(ALT_UP);
          const f4 = w.claude.filter(([kind, data]) => kind === 'kitty'
            ? !data.startsWith('\u001b[57443;')
            : win32Events(data).some(e => e.vk === 115 && e.kd === 1));
          eq(f4, [], `Alt+F4 (${flags}): F4 kommt bei Claude nicht an`);
          eq(stillPressed(w.claude), [], `Alt+F4 (${flags}): keine win32-Taste bleibt gedrückt`);
        }
        // Gegenprobe: ohne Fensterkürzel geht Alt+F4 wie bisher an Claude.
        const w = windows({ kittyFlags: 5 });
        w.press(ALT, []);
        w.press(F4, []);
        eq(w.claude.filter(([kind]) => kind === 'kitty'), [['kitty', '\u001b[1;3S']], 'Alt+F4 als Kitty');
        """);

    [Fact]
    public void Neues_Drücken_löscht_den_Merker_der_verbrauchten_Taste() => CheckWindows("""
        // Ging das Loslassen nach dem Kopieren verloren (z. B. Fokuswechsel), melden das nächste normale Drücken und
        // Loslassen derselben Taste wieder beides.
        let copy = true;
        const C = { key: 'c', code: 'KeyC', keyCode: 67, ctrlKey: true };
        const w = windows({ kittyFlags: 3, clipboard: (ev, keyDown) => keyDown && copy && ev.code === 'KeyC' ? 'copy' : 'pass' });
        w.press(C, []);
        copy = false;
        w.press(C, []);
        w.release(C);
        eq(w.claude.filter(([kind]) => kind === 'kitty'), [['kitty', '\u001b[99;5u'], ['kitty', '\u001b[99;5:3u']], 'Drücken und Loslassen');
        """);

    [Fact]
    public void Wiederholung_mit_Kitty_ohne_Flag_2_wie_Drücken() => CheckWindows("""
        // Pre-flight N34: ohne Flag 2 gehen Wiederholungen als Drücken hinaus (Windows-Terminal-Fehler #20499 nicht
        // nachbauen; Claudes Diktat im Haltemodus erkennt das Halten der Leertaste an der Wiederholung).
        const w = windows({ kittyFlags: 5 });
        for (let i = 0; i < 3; i++) eq(w.press({ ...SPACE, repeat: i > 0 }, []), ENCODED, `Leertaste ${i}: gesendet`);
        w.release(SPACE);
        eq(typed(w.claude), '   ', 'drei Leerzeichen (Text über win32)');
        const CTRL_ENTER = { key: 'Enter', code: 'Enter', keyCode: 13, ctrlKey: true };
        const v = windows({ kittyFlags: 5 });
        v.press(CTRL_ENTER, []);
        v.press({ ...CTRL_ENTER, repeat: true }, []);
        eq(v.claude, [['kitty', '\u001b[13;5u'], ['kitty', '\u001b[13;5u']], 'Wiederholung = Drücken, ohne „:2“');
        const r = windows({ kittyFlags: 7 });
        r.press(CTRL_ENTER, []);
        r.press({ ...CTRL_ENTER, repeat: true }, []);
        eq(r.claude, [['kitty', '\u001b[13;5u'], ['kitty', '\u001b[13;5:2u']], 'mit Flag 2: Art 2');
        """);

    [Fact]
    public void Tote_Taste_mit_Kitty_wie_ohne() => CheckWindows("""
        // Kitty kommt nach dem Tot-Tasten-Schritt (Kopf von key-pipeline.js, Hinweis des Leads zu Task 12): sonst
        // kodierte Kitty das Zeichen nach der toten Taste, und der Befund aus dem Review von Task 10 käme zurück.
        for (const flags of [1, 5]) {
          const w = windows({ kittyFlags: flags });
          eq(w.press(CIRCUMFLEX, []), PASSED, `${flags}: tote Taste → xterm.js`);
          w.release(CIRCUMFLEX);
          eq(w.press(letter('e'), ['ê']), PASSED, `${flags}: e → xterm.js`);
          eq(w.release(letter('e')), PASSED, `${flags}: Loslassen wie bisher (win32, true)`);
          eq(typed(w.claude), 'ê', `${flags}: ê genau einmal`);
          eq(w.claude.filter(([kind]) => kind === 'kitty'), [], `${flags}: keine Kitty-Sequenz`);
        }
        const w = windows({ kittyFlags: 3 });
        w.press(CIRCUMFLEX, []);
        w.release(CIRCUMFLEX);
        w.press(letter('n'), ['^', 'n']);
        eq(w.release(letter('n')), PASSED, 'Flag 2: Loslassen als Kitty, xterm.js bekommt das keyup auch');
        eq(w.claude, [['text', '^'], ['text', 'n'], ['kitty', '\u001b[110;1:3u']], 'Text ^n, dann das Kitty-Loslassen von n');
        """);

    [Fact]
    public void Ereignisarten_für_attachCustomKeyEventHandler() => Check("""
        const calls = [];
        const pipeline = (ev, keyDown) => { calls.push([ev.type, keyDown]); return ev.answer; };
        pipeline.keyPress = ev => { calls.push([ev.type, 'press']); return ev.answer; };
        const handler = toKeyEventHandler(pipeline);
        eq(handler(key({ type: 'keydown', answer: false })), false, 'keydown: Antwort der Pipeline');
        eq(handler(key({ type: 'keyup', answer: true })), true, 'keyup: Antwort der Pipeline');
        eq(handler(key({ type: 'keypress', answer: false })), false, 'keypress: Antwort von pipeline.keyPress (Prüftabelle T5)');
        eq(calls, [['keydown', true], ['keyup', false], ['keypress', 'press']], 'jede Ereignisart an ihre Stelle');
        const plain = toKeyEventHandler(() => false);
        eq(plain(key({ type: 'keypress' })), true, 'ohne keyPress: xterm.js');
        """);
}
