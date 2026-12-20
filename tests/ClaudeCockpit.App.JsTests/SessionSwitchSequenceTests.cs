// SessionSwitchSequenceTests.cs – Tests für session-switch-sequence.js
// Stand: 2026-12-20
namespace ClaudeCockpit.App.JsTests;

public sealed class SessionSwitchSequenceTests
{
    private const string Prelude = """
        const T0 = 1000000;
        const cmd = (run, text = null, settleMs = null, id = 7) => ({ run, id, text, settleMs });
        const view = (scr, now, o = {}) => ({ screen: scr, now, lastUserInputAt: null, otherRunning: false, hidden: false, ...o });
        // Takte im Abstand `step` ab `from`; `scr` und `o` dürfen Funktionen der Zeit sein. Liefert Zustand und Aktionen mit Zeit
        // (relativ zu T0).
        function feed(state, scr, from, count, o = {}, step = 50) {
          const out = [];
          let st = state;
          for (let i = 0; i < count; i++) {
            const now = from + i * step;
            const r = stepRun(st, view(typeof scr === 'function' ? scr(now) : scr, now, typeof o === 'function' ? o(now) : o));
            st = r.state;
            if (r.action) out.push({ at: now - T0, action: r.action });
          }
          return { state: st, out };
        }
        const BS = n => Array(n).fill(KEYS.BACKSPACE);
        const report = result => ({ type: 'report', result });
        const EMPTY = swScreen('');
        const LISTED = swScreen('/clear', { list: [SW_LIST_CLEAR] });
        // Erste Aktion eines Vorprüflaufs (zwei Takte im Abstand 50 ms ab T0 + 50).
        function precheck(scr, o = {}) {
          const r = feed(startRun(cmd('precheck'), T0), scr, T0 + 50, 2, o);
          eq(r.out.filter(e => e.action.type !== 'report'), [], 'Vorprüfung sendet nie eine Taste');
          return r.out.length ? r.out[0].action.result : null;
        }
        const noKeys = out => out.filter(e => e.action.type === 'type' || e.action.type === 'keys');
        """;

    private static void Check(string body) =>
        JsModule.Load("picker-sequence.js", "session-switch-sequence.js").Check(FakeClaude.Script + Prelude + body);

    // ---- Hilfsfunktionen ----

    [Fact]
    public void Grenzen_sind_eingefroren() => Check("""
        eq(SESSION_SWITCH_LIMITS, { clearMs: 3000, promptLineMs: 20000, promptMs: 3000, userQuietMs: 10000, slowGapMs: 250 }, 'Grenzen');
        eq(Object.isFrozen(SESSION_SWITCH_LIMITS), true, 'eingefroren');
        """);

    [Fact]
    public void validPrompt_wie_SessionSwitchPrompt() => Check("""
        for (const ok of ['Weiter bitte.', 'continue', '1. Schritt', 'Ärger', 'a', 'a'.repeat(200), 'a b']) eq([ok.length, validPrompt(ok)], [ok.length, true], 'gültig: ' + ok.length);
        for (const bad of ['', '/clear', ' weiter', '-x', 'a\nb', 'a\rb', 'a\tb', 'a\u2028b', 'a\u2029b', 'a\u0085b', 'a'.repeat(201), null, undefined, 5])
          eq([String(bad).length, validPrompt(bad)], [String(bad).length, false], 'ungültig: ' + String(bad).length);
        """);

    [Fact]
    public void compactText_entfernt_jeden_Leerraum() => Check("""
        eq(compactText('a b\nc\u00a0 d\t'), 'abcd', 'Leerraum');
        eq(compactText(''), '', 'leer');
        eq(compactText(null), '', 'kein Text');
        """);

    [Fact]
    public void vimHint_nur_unter_der_Box() => Check("""
        const base = [RULE, '❯ ', RULE];
        eq(vimHint(screen([...base, '  -- INSERT --'])), true, 'INSERT unter der Box');
        eq(vimHint(screen([...base, '-- INSERT --', '  ? for shortcuts'])), true, 'INSERT in Spalte 0');
        eq(vimHint(screen([...base, '  ? for shortcuts'])), false, 'ohne Hinweis');
        eq(vimHint(screen(['● Im Gespräch steht -- INSERT -- als Zitat', ...base])), false, 'Zitat über der Box zählt nicht');
        eq(vimHint(screen(['  -- INSERT --'])), false, 'ohne Eingabezeile nie');
        """);

    [Fact]
    public void screenLock_Reihenfolge() => Check("""
        eq(screenLock(EMPTY), null, 'frei');
        eq(screenLock(screen([])), 'no-prompt-line', 'keine Box');
        eq(screenLock(swScreen('hallo')), 'prompt-not-empty', 'Text');
        eq(screenLock(screen(effortMenu('high'))), 'menu-open', 'Regler');
        eq(screenLock(screen(PERMISSION)), 'menu-open', 'Dialog');
        eq(screenLock(LISTED), 'menu-open', 'Liste vor Text');
        eq(screenLock(screen(promptBox('Nein, das reicht', 'd'.repeat(16)))), null, 'grauer Vorschlag');
        """);

    // ---- Ohne Lauf, Stopp ----

    [Fact]
    public void Ohne_Lauf_keine_Taste() => Check("""
        for (const st of [null, undefined]) {
          const r = stepRun(st, view(EMPTY, T0));
          eq([r.action, r.state], [null, null], 'ohne Lauf nichts');
        }
        eq(startRun(cmd('stop'), T0), null, 'stop ergibt keinen Lauf');
        eq(startRun(null, T0), null, 'ohne Befehl kein Lauf');
        eq(startRun(cmd('unbekannt'), T0), null, 'unbekannte Art: kein Lauf');
        const done = feed(startRun(cmd('precheck'), T0), EMPTY, T0 + 50, 2);
        eq(done.out.map(e => e.action), [report('ok')], 'Vorprüfung ok');
        eq(feed(done.state, EMPTY, T0 + 150, 50).out, [], 'nach dem Bericht ist der Lauf beendet');
        eq(runPhase(done.state), null, 'beendet: keine Phase');
        eq(runPhase(null), null, 'ohne Lauf keine Phase');
        """);

    [Fact]
    public void Stopp_beendet_ohne_Taste() => Check("""
        const started = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 50, 2);
        eq(started.out.map(e => e.action.type), ['type'], 'clear tippt');
        const stopped = startRun(cmd('stop'), T0 + 150);
        eq(stopped, null, 'stop beendet den Lauf');
        eq(feed(stopped, LISTED, T0 + 150, 100).out, [], 'danach keine Aktion');
        // Ein neuer Lauf ersetzt einen aktiven ohne Taste (PF-K5 b).
        const replaced = startRun(cmd('precheck', null, null, 8), T0 + 200);
        eq(replaced.id, 8, 'neuer Lauf trägt seine Kennung');
        eq(feed(replaced, EMPTY, T0 + 250, 1).out, [], 'erster Takt ohne Aktion');
        """);

    // ---- Vorprüfung ----

    [Fact]
    public void Vorprüfung_leere_Zeile_zwei_Takte() => Check("""
        const s = startRun(cmd('precheck'), T0);
        const first = stepRun(s, view(EMPTY, T0 + 50));
        eq(first.action, null, 'erster Takt: noch kein Ergebnis');
        const second = stepRun(first.state, view(EMPTY, T0 + 100));
        eq(second.action, report('ok'), 'zweiter Takt: ok');
        eq(runPhase(s), null, 'Vorprüfung hat keine Phase');
        """);

    [Fact]
    public void Vorprüfung_Codes() => Check("""
        eq(precheck(screen([])), 'no-prompt-line', 'keine Box');
        eq(precheck(swScreen('hallo')), 'prompt-not-empty', 'hallo');
        eq(precheck(screen(effortMenu('high'))), 'menu-open', 'Effort-Regler');
        eq(precheck(screen(PERMISSION)), 'menu-open', 'PERMISSION');
        eq(precheck(LISTED), 'menu-open', '/-Liste');
        // Annahme: Vim-Hinweiszeile „-- INSERT --“ unter der Box (nicht in den Rohdaten).
        eq(precheck(swScreen('', { below: ['  -- INSERT --'] })), 'menu-open', 'INSERT');
        eq(precheck(EMPTY, { lastUserInputAt: T0 + 50 - 9000 }), 'user-typing', 'Eingabe vor 9 s');
        eq(precheck(EMPTY, { lastUserInputAt: T0 + 50 - 11000 }), 'ok', 'Eingabe vor 11 s');
        eq(precheck(EMPTY, { otherRunning: true }), 'other-sequence', 'andere Folge');
        eq(precheck(screen(promptBox('Nein, das reicht', 'd'.repeat(16)))), 'ok', 'grauer Vorschlag');
        eq(precheck(swScreen('', { marks: '' })), 'ok', 'Eingabezeile aus der Messung');
        // PF-K18: Vorrang bei mehreren Gründen.
        eq(precheck(swScreen('hallo'), { hidden: true, lastUserInputAt: T0, otherRunning: true }), 'page-hidden', 'verborgen vor allem');
        eq(precheck(swScreen('hallo'), { lastUserInputAt: T0, otherRunning: true }), 'user-typing', 'Eingabe vor Folge');
        eq(precheck(swScreen('hallo'), { otherRunning: true }), 'other-sequence', 'Folge vor Bildschirm');
        """);

    [Fact]
    public void Vorprüfung_Eingabe_nach_Start_ist_user_typing() => Check("""
        const s = startRun(cmd('precheck'), T0);
        const a = stepRun(s, view(EMPTY, T0 + 50));
        const b = stepRun(a.state, view(EMPTY, T0 + 100, { lastUserInputAt: T0 + 60 }));
        eq(b.action, report('user-typing'), 'Eingabe nach dem Start: user-typing, nie input');
        """);

    [Fact]
    public void Vorprüfung_Dialog_ist_menu_open() => Check("""
        eq(precheck(screen(PERMISSION)), 'menu-open', 'Dialog');
        eq(precheck(screen([...promptBox(''), ' Esc to cancel · Tab to amend'])), 'menu-open', 'fremde Zeile mit Esc to cancel');
        // Claude Code 2.1.353 schreibt die Tastenhinweise klein (Freigabedialog **Annahme**, Regler gemessen).
        eq(precheck(screen(PERMISSION_353)), 'menu-open', 'Dialog mit kleiner Fußzeile');
        eq(precheck(screen([...promptBox(''), ' esc to cancel · tab to amend'])), 'menu-open', 'fremde Zeile mit esc to cancel');
        eq(precheck(screen([...promptBox(''), ...effortMenu('high', { footer: EFFORT_FOOTER_353 })])), 'menu-open', 'Regler mit kleiner Fußzeile');
        // Nur die kleine Fußzeile zeigt das Menü (Regler ohne Marker nicht erkennbar): hängt allein an „groß wie klein“.
        eq(precheck(screen([...promptBox(''), ...effortMenu('high', { footer: EFFORT_FOOTER_353, markers: 0 })])), 'menu-open', 'nur die kleine Fußzeile des Reglers');
        """);

    // ---- verborgene Seite, verspäteter Takt ----

    [Fact]
    public void Vorprüfung_Seite_verborgen() => Check("""
        const r = feed(startRun(cmd('precheck'), T0), EMPTY, T0 + 50, 4, { hidden: true });
        eq(r.out.map(e => [e.at, e.action]), [[50, report('page-hidden')]], 'page-hidden im ersten Takt, danach nichts');
        """);

    [Fact]
    public void Vorprüfung_Takt_verspätet() => Check("""
        const late1 = feed(startRun(cmd('precheck'), T0), EMPTY, T0 + 1000, 1);
        eq(late1.out.map(e => e.action), [report('page-slow')], 'erster Takt 1000 ms nach dem Start');
        const s = startRun(cmd('precheck'), T0);
        const a = stepRun(s, view(EMPTY, T0 + 50));
        eq(stepRun(a.state, view(EMPTY, T0 + 1050)).action, report('page-slow'), 'zweiter Takt 1000 ms nach dem ersten');
        const b = stepRun(startRun(cmd('precheck'), T0), view(EMPTY, T0 + 200));
        eq(stepRun(b.state, view(EMPTY, T0 + 400)).action, report('ok'), 'Abstände von 200 ms: ok');
        const c = stepRun(startRun(cmd('precheck'), T0), view(EMPTY, T0 + 50));
        eq(stepRun(c.state, view(EMPTY, T0 + 100)).action, report('ok'), 'Abstände von 50 ms: ok');
        """);

    [Fact]
    public void W1_verborgen_vor_dem_Tippen_ohne_Taste() => Check("""
        const r = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 50, 4, { hidden: true });
        eq(r.out.map(e => e.action), [report('page-hidden')], 'page-hidden, kein type');
        const slow = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 1000, 2);
        eq(slow.out.map(e => e.action), [report('page-slow')], 'verspäteter Takt: page-slow, kein type');
        """);


    [Fact]
    public void W1_tippt_clear_und_Enter_nur_bei_Markierung() => Check("""
        const screens = now => now > T0 + 100 ? LISTED : EMPTY;
        const r = feed(startRun(cmd('clear'), T0), screens, T0 + 50, 8);
        eq(r.out.map(e => [e.at, e.action]), [
          [100, { type: 'type', text: '/clear' }],
          [200, { type: 'keys', keys: [KEYS.ENTER] }],
          [250, report('sent')],
        ], 'Folge: tippen, Enter nach zwei Takten mit Markierung, sent');
        eq(runPhase(startRun(cmd('clear'), T0)), 1, 'W1');
        """);

    [Fact]
    public void W1_ohne_Markierung_kein_Enter() => Check("""
        const other = swScreen('/clear', { list: [SW_LIST_CLEAR_ALL] });
        const two = swScreen('/clear', { list: [SW_LIST_CLEAR, SW_LIST_CLEAR_ALL] });
        const none = swScreen('/clear');
        for (const [name, shown] of [['/clear-all markiert', other], ['zwei Markierungen', two], ['keine Liste', none]]) {
          const r = feed(startRun(cmd('clear'), T0), now => now > T0 + 100 ? shown : EMPTY, T0 + 50, 80);
          eq(r.out.map(e => [e.at, e.action]), [
            [100, { type: 'type', text: '/clear' }],
            [3000, { type: 'keys', keys: BS(6) }],
            [3050, report('failed-clear-echo')],
          ], name + ': nach 3 s sechs Rücktasten, dann failed-clear-echo, nie Enter');
        }
        """);

    [Fact]
    public void W1_fremder_Text_wird_nicht_gelöscht() => Check("""
        const r = feed(startRun(cmd('clear'), T0), now => now > T0 + 100 ? swScreen('x/clear', { list: [SW_LIST_CLEAR] }) : EMPTY, T0 + 50, 80);
        eq(r.out.map(e => [e.at, e.action]), [
          [100, { type: 'type', text: '/clear' }],
          [3000, report('failed-clear-echo')],
        ], 'fremder Text: keine Taste, failed-clear-echo');
        """);

    [Fact]
    public void Eingabe_zwischen_Text_und_Enter_bricht_ohne_Taste_ab() => Check("""
        const r = feed(startRun(cmd('clear'), T0), now => now > T0 + 100 ? LISTED : EMPTY, T0 + 50, 10,
          now => now >= T0 + 150 ? { lastUserInputAt: T0 + 120 } : {});
        eq(r.out.map(e => [e.at, e.action]), [
          [100, { type: 'type', text: '/clear' }],
          [150, report('input')],
        ], 'Eingabe nach dem Tippen: input, keine Rücknahme, kein Enter');
        """);

    [Fact]
    public void Dialog_während_W1() => Check("""
        const r = feed(startRun(cmd('clear'), T0), now => now > T0 + 100 ? screen(PERMISSION) : EMPTY, T0 + 50, 10);
        eq(r.out.map(e => [e.at, e.action]), [
          [100, { type: 'type', text: '/clear' }],
          [150, report('failed-dialog')],
        ], 'nach dem ersten Zeichen: failed-dialog, keine Taste');
        const before = feed(startRun(cmd('clear'), T0), screen(PERMISSION), T0 + 50, 4);
        eq(before.out.map(e => e.action), [report('menu-open')], 'vor dem ersten Zeichen: menu-open (PF-W1)');
        """);

    [Fact]
    public void W1_Eingabe_vor_dem_ersten_Zeichen() => Check("""
        const typing = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 50, 4, { lastUserInputAt: T0 - 2000 });
        eq(typing.out.map(e => e.action), [report('user-typing')], 'Eingabe vor dem Start (< 10 s): user-typing');
        const after = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 50, 4, { lastUserInputAt: T0 + 20 });
        eq(after.out.map(e => e.action), [report('input')], 'Eingabe nach dem Start: input');
        const other = feed(startRun(cmd('clear'), T0), EMPTY, T0 + 50, 4, { otherRunning: true });
        eq(other.out.map(e => e.action), [report('other-sequence')], 'andere Folge: Code ohne Taste');
        const full = feed(startRun(cmd('clear'), T0), swScreen('hallo'), T0 + 50, 4);
        eq(full.out.map(e => e.action), [report('prompt-not-empty')], 'Text in der Zeile: nichts tippen');
        """);


    [Fact]
    public void W3_wartet_settleMs() => Check("""
        const text = 'Weiter bitte.';
        const r = feed(startRun(cmd('prompt', text, 1000), T0), EMPTY, T0 + 50, 40);
        eq(noKeys(r.out).map(e => [e.at >= 1000, e.action]), [[true, { type: 'type', text }]], 'type erst ab T0 + settleMs');
        eq(r.out[0].at <= 1100, true, 'und dann sofort');
        eq(runPhase(startRun(cmd('prompt', text, 1000), T0)), 3, 'W3');
        eq(runPhase(r.state), 4, 'W4 nach dem Tippen');
        """);

    [Fact]
    public void W3_Zeitgrenze() => Check("""
        const r = feed(startRun(cmd('prompt', 'Weiter bitte.', 1000), T0), screen([]), T0 + 50, 410);
        eq(r.out.map(e => [e.at, e.action]), [[20000, report('failed-no-prompt-line')]], '20 s ohne Zeile: failed-no-prompt-line, keine Taste');
        """);

    [Fact]
    public void W3_Dialog_ist_failed_dialog() => Check("""
        const r = feed(startRun(cmd('prompt', 'Weiter bitte.', 1000), T0), screen(PERMISSION), T0 + 50, 10);
        eq(r.out.map(e => e.action), [report('failed-dialog')], 'Dialog jederzeit: failed-dialog, keine Taste');
        // Andere Sperren (Liste, Text in der Zeile, andere Folge, Eingabe vor dem Start) warten in W3 bis zur Grenze.
        for (const shown of [LISTED, swScreen('hallo')]) {
          const w = feed(startRun(cmd('prompt', 'Weiter bitte.', 1000), T0), shown, T0 + 50, 100);
          eq(w.out, [], 'Sperre: warten, keine Taste, kein S7/S8-Code');
        }
        """);

    [Fact]
    public void W3_tippt_nicht_solange_verborgen() => Check("""
        const text = 'Weiter bitte.';
        const hiddenThenVisible = feed(startRun(cmd('prompt', text, 1000), T0), EMPTY, T0 + 50, 130, now => ({ hidden: now <= T0 + 5000 }));
        eq(hiddenThenVisible.out.map(e => [e.at >= 5050, e.at <= 5200, e.action]), [[true, true, { type: 'type', text }]],
          '5 s verborgen: kein type; danach sichtbar mit 50-ms-Takten: type');
        const slow = feed(startRun(cmd('prompt', text, 1000), T0), EMPTY, T0 + 1000, 12, {}, 1000);
        eq(slow.out, [], 'Takte im Abstand 1 s (gedrosselt): nie type');
        const gone = feed(startRun(cmd('prompt', text, 1000), T0), EMPTY, T0 + 50, 410, { hidden: true });
        eq(gone.out.map(e => [e.at, e.action]), [[20000, report('failed-no-prompt-line')]], '20 s verborgen: failed-no-prompt-line, keine Taste');
        """);

    [Fact]
    public void W4_umgebrochener_Prompt_gilt_als_Echo() => Check("""
        const text = Array(30).fill('wort').join(' ');
        eq([text.length >= 100, validPrompt(text)], [true, true], 'Text von etwa 150 Zeichen');
        const cut = text.lastIndexOf(' ', 75);
        const wrapped = swScreen('', { lines: [['❯ ' + text.slice(0, cut), ''], ['  ' + text.slice(cut + 1), '']] });
        eq(readPrompt(wrapped).typed.includes('\n'), true, 'readPrompt verbindet die Zeilen mit Zeilenumbruch');
        const r = feed(startRun(cmd('prompt', text, 1000), T0), now => now > T0 + 1000 ? wrapped : EMPTY, T0 + 50, 60);
        eq(r.out.map(e => e.action), [{ type: 'type', text }, { type: 'keys', keys: [KEYS.ENTER] }, report('sent')], 'Echo über zwei Zeilen: Enter');
        """);

    [Fact]
    public void W4_Vorschlagsliste_blockiert_Enter() => Check("""
        const text = 'Weiter bitte.';
        const listed = now => now > T0 + 1000 ? swScreen(text, { list: [SW_LIST_CLEAR] }) : EMPTY;
        const r = feed(startRun(cmd('prompt', text, 1000), T0), listed, T0 + 50, 140);
        const keys = r.out.filter(e => e.action.type === 'keys');
        eq(keys.length, 1, 'genau eine Tastenfolge: die Rücknahme, nie Enter');
        eq(keys[0].action.keys, BS(text.length), 'nach 3 s Rücknahme der eigenen Zeichen');
        eq(r.out[r.out.length - 1].action, report('failed-prompt-echo'), 'dann failed-prompt-echo');
        """);

    [Fact]
    public void W4_Rücknahme_nur_bei_genau_eigenem_Text() => Check("""
        const foreign = feed(startRun(cmd('prompt', 'weiter', 1000), T0), now => now > T0 + 1000 ? swScreen('weiterx') : EMPTY, T0 + 50, 140);
        eq(foreign.out.filter(e => e.action.type === 'keys'), [], 'Zeile weiterx: keine Taste');
        eq(foreign.out[foreign.out.length - 1].action, report('failed-prompt-echo'), 'weiterx: failed-prompt-echo');
        const own = feed(startRun(cmd('prompt', 'Grüße', 1000), T0), now => now > T0 + 1000 ? swScreen('Grüße', { list: [SW_LIST_CLEAR] }) : EMPTY, T0 + 50, 140);
        eq(own.out.filter(e => e.action.type === 'keys').map(e => e.action.keys), [BS(5)], 'Grüße: fünf Rücktasten');
        """);

    [Fact]
    public void Eingabe_und_Dialog_während_W4() => Check("""
        const text = 'Weiter bitte.';
        const listed = now => now > T0 + 1000 ? swScreen(text, { list: [SW_LIST_CLEAR] }) : EMPTY;
        const typed = feed(startRun(cmd('prompt', text, 1000), T0), listed, T0 + 50, 40, now => now >= T0 + 1500 ? { lastUserInputAt: T0 + 1400 } : {});
        eq(typed.out.map(e => e.action), [{ type: 'type', text }, report('input')], 'Eingabe nach dem Start: input, keine Taste');
        const dialog = feed(startRun(cmd('prompt', text, 1000), T0), now => now > T0 + 1000 ? (now > T0 + 1200 ? screen(PERMISSION) : swScreen(text, { list: [SW_LIST_CLEAR] })) : EMPTY, T0 + 50, 40);
        eq(dialog.out.map(e => e.action), [{ type: 'type', text }, report('failed-dialog')], 'Dialog: failed-dialog, keine Taste');
        """);


    [Fact]
    public void Ungültiger_Prompt_ohne_Taste() => Check("""
        for (const text of ['', '/clear', 'a\nb', 'a\u2028b', 'a'.repeat(201), null, undefined]) {
          const r = feed(startRun(cmd('prompt', text, 1000), T0), EMPTY, T0 + 50, 40);
          eq(r.out.map(e => [e.at, e.action]), [[50, report('failed-internal')]], 'ungültig (' + String(text).length + '): failed-internal im ersten Takt');
        }
        """);
}
