// KeyModesTests.cs – Tests für createKeyModes und privateModesOf (wwwroot/js/key-modes.js)
// Zweck: prüft, dass die Tastatur-Modi den win32-input-mode nach CSI ? 9001 h/l verfolgen,
//        andere Modi nichts ändern, „Neu starten“ alles zurücksetzt und die Parameter einer
//        CSI-?-Sequenz von xterm.js ((number | number[])[]) richtig in Modi zerlegt werden.
//        `Modus_9001_ein_und_aus` stammt wörtlich aus der Tabelle des Plans. Kitty-Zustand
//        (Push, Pop, Setzen, Abfrage, getrennte Stapel für Haupt- und Alternativbildschirm); `Push_Pop_und_Abfrage` und
//        `Alternativbildschirm_hat_eigenen_Stapel` aus dem Auftrag.
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class KeyModesTests
{
    private static void Check(string body) => JsModule.Load("key-modes.js").Check(body);

    [Fact]
    public void Modus_9001_ein_und_aus() => Check("""
        const modes = createKeyModes();
        modes.onPrivateMode(9001, true);
        eq(modes.win32, true, '9001 h → an');
        modes.onPrivateMode(9001, false);
        eq(modes.win32, false, '9001 l → aus');
        modes.onPrivateMode(2004, true);
        eq(modes.win32, false, '2004 h ändert nichts (aus bleibt aus)');
        modes.onPrivateMode(9001, true);
        modes.onPrivateMode(2004, false);
        modes.onPrivateMode(1049, true);
        eq(modes.win32, true, '2004 l und 1049 h ändern nichts (an bleibt an)');
        """);

    [Fact]
    public void Anfangs_aus_bis_die_ConPTY_den_Modus_anfordert() => Check("""
        const modes = createKeyModes();
        eq(modes.win32, false, 'neu: aus (xterm.js-Standardkodierung)');
        eq(modes.kittyFlags, 0, 'neu: keine Kitty-Flags');
        eq(modes.snapshot(), { win32: false, kittyFlags: 0, alternateScreen: false }, 'snapshot neu');
        """);

    [Fact]
    public void Snapshot_ist_eine_Kopie() => Check("""
        const modes = createKeyModes();
        modes.onPrivateMode(9001, true);
        const snap = modes.snapshot();
        eq(snap, { win32: true, kittyFlags: 0, alternateScreen: false }, 'snapshot nach 9001 h');
        snap.win32 = false;
        eq(modes.win32, true, 'Ändern der Kopie ändert den Modus nicht');
        modes.onPrivateMode(9001, false);
        modes.onKittyCsi('>', [5]);
        modes.onPrivateMode(1049, true);
        eq(snap, { win32: false, kittyFlags: 0, alternateScreen: false }, 'alte Kopie bleibt, wie sie war');
        eq(modes.snapshot(), { win32: false, kittyFlags: 0, alternateScreen: true }, 'neuer snapshot: 9001 l, Alternativbildschirm');
        """);


    [Fact]
    public void Push_Pop_und_Abfrage() => Check("""
        // Auftrag (Step 1): >1u, ?u → ESC[?1u, <1u → Flags 0.
        const modes = createKeyModes();
        eq(modes.onKittyCsi('>', [1]), null, 'CSI > 1 u: keine Antwort');
        eq(modes.kittyFlags, 1, 'nach Push 1');
        eq(modes.onKittyCsi('?', [0]), '\u001b[?1u', 'CSI ? u → CSI ? flags u (KKP: „The terminal will reply with CSI ? flags u“)');
        eq(modes.onKittyCsi('<', [1]), null, 'CSI < 1 u: keine Antwort');
        eq(modes.kittyFlags, 0, 'nach Pop: „If a pop request is received that empties the stack, all flags are reset“');
        eq(modes.onKittyCsi('?', [0]), '\u001b[?0u', 'Abfrage ohne Flags → ?0u');
        """);

    [Fact]
    public void Stapel_wie_Claude_ihn_benutzt() => Check("""
        // Gemessen (Rauchtest Task 10, Claude 2.1.304): CSI < u, CSI > 5 u, CSI ? u.
        const modes = createKeyModes();
        modes.onKittyCsi('<', [0]);
        eq(modes.kittyFlags, 0, 'Pop auf leerem Stapel: bleibt 0');
        modes.onKittyCsi('>', [5]);
        eq(modes.onKittyCsi('?', [0]), '\u001b[?5u', 'Flags 5 = 1 + 4');
        modes.onKittyCsi('>', [1]);
        eq(modes.kittyFlags, 1, 'zweiter Push');
        modes.onKittyCsi('<', [0]);
        eq(modes.kittyFlags, 5, 'CSI < u (ohne Zahl = 1, KKP „defaulting to 1“) stellt 5 wieder her');
        modes.onKittyCsi('>', [0]);
        eq(modes.kittyFlags, 0, 'CSI > u: „if flags omitted default to zero“');
        modes.onKittyCsi('<', [0]);
        eq(modes.kittyFlags, 5, 'Pop nach Push 0');
        modes.onKittyCsi('<', [7]);
        eq(modes.kittyFlags, 0, 'mehr Einträge holen als vorhanden → alles aus');
        """);

    [Fact]
    public void Setzen_ersetzt_setzt_und_löscht() => Check("""
        // KKP: CSI = flags ; mode u – 1 ersetzen (Standard), 2 Bits setzen, 3 Bits löschen.
        const modes = createKeyModes();
        modes.onKittyCsi('=', [5]);
        eq(modes.kittyFlags, 5, 'mode fehlt → 1 (ersetzen)');
        modes.onKittyCsi('=', [2, 2]);
        eq(modes.kittyFlags, 7, 'mode 2: setzen');
        modes.onKittyCsi('=', [1, 3]);
        eq(modes.kittyFlags, 6, 'mode 3: löschen');
        modes.onKittyCsi('=', [8, 1]);
        eq(modes.kittyFlags, 8, 'mode 1: ersetzen');
        modes.onKittyCsi('=', [1, 4]);
        eq(modes.kittyFlags, 8, 'unbekannter mode 4: nichts (WT: switch ohne Fall)');
        modes.onKittyCsi('=', [3, 0]);
        eq(modes.kittyFlags, 3, 'mode 0 (von xterm.js für ein leeres Feld) = Standard 1');
        modes.onKittyCsi('>', [1]);
        modes.onKittyCsi('>', [5]);
        modes.onKittyCsi('=', [2, 2]);
        eq(modes.kittyFlags, 7, 'Setzen wirkt auf die aktuellen Flags nach einem Push');
        modes.onKittyCsi('<', [0]);
        eq(modes.kittyFlags, 1, 'Pop stellt die Flags vor dem letzten Push wieder her');
        modes.onKittyCsi('<', [0]);
        eq(modes.kittyFlags, 0, 'Pop, der den Stapel leert, setzt alles zurück, auch die gesetzte 3 (KKP, WT PopKittyFlags)');
        """);

    [Fact]
    public void Nur_fünf_Flag_Bits_und_ganze_Zahlen() => Check("""
        // WT: „flags &= KittyKeyboardProtocolFlags::All“ (1 + 2 + 4 + 8 + 16 = 31).
        const modes = createKeyModes();
        modes.onKittyCsi('>', [37]);
        eq(modes.kittyFlags, 5, '37 & 31 = 5');
        modes.onKittyCsi('=', [255]);
        eq(modes.kittyFlags, 31, 'alle fünf Bits');
        modes.onKittyCsi('=', [[9, 1]]);
        eq(modes.kittyFlags, 9, 'Unterparameter: der erste Wert');
        modes.onKittyCsi('=', ['5']);
        eq(modes.kittyFlags, 0, 'keine Zahl → 0');
        eq(modes.onKittyCsi('!', [1]), null, 'unbekanntes Präfix: keine Antwort');
        eq(modes.kittyFlags, 0, 'unbekanntes Präfix ändert nichts');
        """);

    [Fact]
    public void Stapel_hat_höchstens_acht_Einträge() => Check("""
        // KKP: „If a push request is received and the stack is full, the oldest entry from the stack must be
        // evicted“; WT: KittyStackMaxSize = 8.
        // Ohne Grenze lägen nach neun Pushes 0, 1, …, 8 auf dem Stapel, und die Pops ergäben 8, 7, …, 1, 0.
        const modes = createKeyModes();
        for (let flags = 1; flags <= 9; flags++) modes.onKittyCsi('>', [flags]);
        eq(modes.kittyFlags, 9, 'nach neun Pushes');
        const seen = [];
        for (let i = 0; i < 9; i++) { modes.onKittyCsi('<', [1]); seen.push(modes.kittyFlags); }
        eq(seen, [8, 7, 6, 5, 4, 3, 2, 0, 0], 'der älteste Eintrag ist verdrängt: der achte Pop leert den Stapel → 0');
        """);

    [Fact]
    public void Alternativbildschirm_hat_eigenen_Stapel() => Check("""
        // KKP: „Terminals must maintain separate stacks for the main and alternate screens“; „an editor can change the
        // keyboard mode in the alternate screen only, without affecting the mode in the main screen“.
        const modes = createKeyModes();
        modes.onKittyCsi('>', [1]);
        modes.onKittyCsi('>', [5]);
        modes.onPrivateMode(1049, true);
        eq(modes.kittyFlags, 0, 'Alternativbildschirm beginnt ohne Flags (WT: UseAlternateScreenBuffer)');
        eq(modes.onKittyCsi('?', [0]), '\u001b[?0u', 'Abfrage im Alternativbildschirm');
        modes.onKittyCsi('>', [8]);
        eq(modes.kittyFlags, 8, 'eigener Push');
        modes.onKittyCsi('<', [5]);
        eq(modes.kittyFlags, 0, 'Pop im Alternativbildschirm leert nur dessen Stapel');
        modes.onKittyCsi('>', [3]);
        modes.onPrivateMode(1049, false);
        eq(modes.kittyFlags, 5, 'zurück im Hauptbildschirm: dessen Flags wie vorher');
        modes.onKittyCsi('<', [1]);
        eq(modes.kittyFlags, 1, 'und dessen Stapel wie vorher');
        modes.onPrivateMode(1049, true);
        eq(modes.kittyFlags, 0, 'erneut im Alternativbildschirm: Stapel und Flags von vorn (3 ist weg)');
        modes.onKittyCsi('<', [1]);
        eq(modes.kittyFlags, 0, 'kein alter Eintrag im Stapel');
        modes.onPrivateMode(1049, false);
        eq(modes.kittyFlags, 1, 'Hauptbildschirm unverändert');
        """);

    [Fact]
    public void Alle_Modi_des_Alternativbildschirms() => Check("""
        // xterm.js schaltet bei 47, 1047 und 1049 in den Alternativbildschirm (Auftrag: onPrivateMode 1049/1047/47).
        for (const mode of [47, 1047, 1049]) {
          const modes = createKeyModes();
          modes.onKittyCsi('>', [5]);
          modes.onPrivateMode(mode, true);
          eq(modes.kittyFlags, 0, `${mode} h: Alternativbildschirm`);
          modes.onPrivateMode(mode, true);
          modes.onKittyCsi('>', [1]);
          modes.onPrivateMode(mode, true);
          eq(modes.kittyFlags, 1, `${mode} h noch einmal: kein Wechsel, Flags bleiben`);
          modes.onPrivateMode(mode, false);
          eq(modes.kittyFlags, 5, `${mode} l: Hauptbildschirm`);
          modes.onPrivateMode(mode, false);
          eq(modes.kittyFlags, 5, `${mode} l noch einmal: nichts`);
        }
        const modes = createKeyModes();
        modes.onKittyCsi('>', [5]);
        modes.onPrivateMode(2004, true);
        modes.onPrivateMode(9001, false);
        eq(modes.kittyFlags, 5, 'andere Modi ändern die Kitty-Flags nicht');
        """);

    [Fact]
    public void Zurücksetzen_beim_Neustart_setzt_Kitty_zurück() => Check("""
        const modes = createKeyModes();
        modes.onPrivateMode(9001, true);
        modes.onKittyCsi('>', [1]);
        modes.onKittyCsi('>', [5]);
        modes.onPrivateMode(1049, true);
        modes.onKittyCsi('>', [8]);
        modes.reset();
        eq(modes.snapshot(), { win32: false, kittyFlags: 0, alternateScreen: false }, 'alles aus, Hauptbildschirm');
        modes.onKittyCsi('<', [1]);
        eq(modes.kittyFlags, 0, 'Stapel des Hauptbildschirms ist leer');
        modes.onPrivateMode(1049, true);
        modes.onKittyCsi('<', [1]);
        modes.onPrivateMode(1049, false);
        eq(modes.kittyFlags, 0, 'Stapel des Alternativbildschirms ist leer');
        """);

    [Fact]
    public void RIS_setzt_Kitty_und_Bildschirm_zurück() => Check("""
        // ESC c (RIS): WT AdaptDispatch::HardReset wechselt in den Hauptbildschirm und setzt die Eingabemodi zurück
        // (TerminalInput::ResetInputModes → ResetKittyKeyboardProtocols: Flags 0, beide Stapel leer; release-1.25).
        // xterm.js wechselt bei RIS ebenfalls in den Hauptbildschirm. Der win32-input-mode bleibt: WT setzt ihn zwar
        // zurück, die ConPTY fordert ihn aber direkt danach wieder an (_stream.cpp: nach RIS „ESC[?1004h ESC[?9001h“,
        // InjectionType::RIS) – das Ergebnis ist dasselbe, ohne Lücke dazwischen.
        const modes = createKeyModes();
        modes.onPrivateMode(9001, true);
        modes.onKittyCsi('>', [1]);
        modes.onKittyCsi('>', [5]);
        modes.onPrivateMode(1049, true);
        modes.onKittyCsi('>', [8]);
        modes.onHardReset();
        eq(modes.snapshot(), { win32: true, kittyFlags: 0, alternateScreen: false }, 'Kitty aus, Hauptbildschirm, win32 bleibt');
        modes.onKittyCsi('<', [1]);
        eq(modes.kittyFlags, 0, 'Stapel des Hauptbildschirms ist leer');
        modes.onPrivateMode(1049, true);
        eq(modes.alternateScreen, true, 'der nächste Wechsel in den Alternativbildschirm wirkt');
        eq(modes.kittyFlags, 0, 'ohne Flags');
        """);

    [Fact]
    public void Zurücksetzen_beim_Neustart_schaltet_win32_aus() => Check("""
        const modes = createKeyModes();
        modes.onPrivateMode(9001, true);
        modes.reset();
        eq(modes.win32, false, 'nach reset aus');
        modes.onPrivateMode(9001, true);
        eq(modes.win32, true, 'die neue ConPTY kann ihn wieder einschalten');
        """);

    [Fact]
    public void Nur_wahr_schaltet_ein() => Check("""
        const modes = createKeyModes();
        modes.onPrivateMode(9001, 1);
        eq(modes.win32, false, '1 statt true schaltet nicht ein');
        modes.onPrivateMode(9001, true);
        modes.onPrivateMode(9001, 0);
        eq(modes.win32, false, 'alles außer true schaltet aus');
        modes.onPrivateMode('9001', true);
        eq(modes.win32, false, 'Modus als Text zählt nicht');
        """);

    [Fact]
    public void Modi_aus_den_Parametern_der_Sequenz() => Check("""
        eq(privateModesOf([9001]), [9001], 'CSI ? 9001 h');
        eq(privateModesOf([1, 9001, 2004]), [1, 9001, 2004], 'CSI ? 1 ; 9001 ; 2004 h: alle Modi');
        eq(privateModesOf([[9001, 1]]), [9001], 'Unterparameter (CSI ? 9001:1 h): nur der erste Wert');
        eq(privateModesOf([0]), [0], 'CSI ? h: xterm.js liefert 0');
        eq(privateModesOf([]), [], 'leer');
        eq(privateModesOf([[]]), [], 'leere Unterparameter entfallen');
        eq(privateModesOf(null), [], 'null');
        eq(privateModesOf(undefined), [], 'undefined');
        eq(privateModesOf(['9001', 1.5, -1]), [], 'keine ganze Zahl ≥ 0: entfällt');
        """);
}
