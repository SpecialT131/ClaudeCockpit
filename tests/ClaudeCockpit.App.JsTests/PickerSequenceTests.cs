// PickerSequenceTests.cs – Tests für picker-sequence.js
// Stand: 2026-12-20
namespace ClaudeCockpit.App.JsTests;

public sealed class PickerSequenceTests
{
    private static void Check(string body) => JsModule.Load("picker-sequence.js").Check(FakeClaude.Script + body);

    // ---- Eingabezeile ----

    [Fact]
    public void Grauer_Vorschlag_gilt_als_leer() => Check("""
        const p = readPrompt(screen(promptBox('Nein, das reicht', 'd'.repeat(16))));
        eq(p, { found: true, typed: '', suggestion: 'Nein, das reicht', row: 1, boxTop: 0 }, 'grauer Vorschlag');
        """);

    [Fact]
    public void Getippter_Text_ist_nicht_leer() => Check("""
        eq([readPrompt(screen(promptBox('hallo'))).typed, readPrompt(screen(promptBox('hallo'))).suggestion], ['hallo', ''], 'hallo');
        eq(readPrompt(screen(promptBox('hallo welt'))).typed, 'hallo welt', 'Leerzeichen im getippten Text bleiben');
        """);

    [Fact]
    public void Getippter_Text_mit_grauem_Rest() => Check("""
        const p = readPrompt(screen(promptBox('/effort', '....ddd')));
        eq([p.typed, p.suggestion], ['/eff', 'ort'], 'getippt /eff, grau ort');
        """);

    [Fact]
    public void Cursorzelle_vor_grauem_Vorschlag_zählt_nicht() => Check("""
        const p = readPrompt(screen(promptBox('Nein', 'iddd')));
        eq([p.typed, p.suggestion], ['', 'Nein'], 'invertierte Zelle vor grauem Text ist Claudes Cursor');
        eq(readPrompt(screen(promptBox('ab', '.i'))).typed, 'ab', 'invertierte Zelle ohne grauen Text danach zählt als getippt');
        """);

    [Fact]
    public void Leere_Eingabezeile() => Check("""
        const p = readPrompt(screen(promptBox('')));
        eq([p.found, p.typed, p.suggestion], [true, '', ''], 'leer');
        """);

    [Fact]
    public void Mehrzeilige_Eingabe() => Check("""
        eq(readPrompt(screen([RULE, '❯ eins', '  zwei', RULE])).typed, 'eins\nzwei', 'zwei Zeilen');
        const lowest = readPrompt(screen(['Gespräch', RULE, '❯ alt', RULE, 'Mitte', RULE, '❯ ', RULE]));
        eq([lowest.row, lowest.boxTop, lowest.typed], [6, 5, ''], 'die unterste Eingabezeile gilt');
        const tooLong = readPrompt(screen([RULE, '❯ a', ...Array(20).fill('  x'), RULE], { rows: 30 }));
        eq(tooLong.found, false, 'mehr als 20 Zeilen bis zur nächsten Linie');
        eq(readPrompt(screen([RULE, '❯ a', ...Array(19).fill('  x'), RULE], { rows: 30 })).found, true, '20 Zeilen');
        """);

    [Fact]
    public void Ohne_Linien_keine_Eingabezeile() => Check("""
        eq(readPrompt(screen(effortMenu('high'))).found, false, 'Effort-Regler allein');
        eq(readPrompt(screen(['❯ hallo'])).found, false, 'ohne Linie darüber');
        eq(readPrompt(screen(['─'.repeat(9), '❯ ', '─'.repeat(9)])).found, false, 'Linie kürzer als 10 Zeichen');
        eq(readPrompt(screen([RULE, '   ❯ 1. Yes', RULE])).found, false, 'mehr als zwei Leerzeichen vor ❯');
        eq(readPrompt(screen([RULE, '❯ hallo'])).found, false, 'ohne Linie darunter');
        """);

    [Fact]
    public void Eingabezeile_aus_Lauf_S() => Check("""
        eq(readPrompt(S1), { found: true, typed: '', suggestion: 'Try "fix lint errors"', row: 35, boxTop: 34 }, 'S1: gedimmter Platzhalter');
        eq(readPrompt(S2).typed, '/effort', 'S2: getippter Befehl (farbig, nicht gedimmt)');
        eq(readPrompt(S6a).typed, '/model', 'S6a');
        const after = readPrompt(S8b);
        eq([after.typed, after.row], ['', 35], 'S8b: nach der Antwort leer; alte Prompts im Gespräch zählen nicht');
        eq([readPrompt(S4b).found, readPrompt(S9d).typed], [true, ''], 'S4b, S9d');
        eq([S3, S6b, S9c].map(s => readPrompt(s).found), [false, false, false], 'Regler, Modellwahl und Rückfrage ersetzen die Box');
        """);

    // ---- Vorschlagsliste ----

    [Fact]
    public void Vorschlagsliste_aus_Lauf_S() => Check("""
        eq(readSuggestions(S2, 34), { selected: '/effort' }, 'S2: /effort markiert, darunter /code-review');
        eq(readSuggestions(S6a, 34), { selected: '/model' }, 'S6a');
        eq(readSuggestions(S4b, 34), null, 'S4b: Effort-Anzeige über der Box ist keine Vorschlagsliste');
        eq(readSuggestions(S1, 34), null, 'S1');
        const other = screen(['  ❯ /effort-plan     Plan', '    /effort          Effort', ...promptBox('/effort')]);
        eq(readSuggestions(other, 2), { selected: '/effort-plan' }, 'anderer Befehl markiert');
        eq(readSuggestions(screen(['    /effort   Effort', ...promptBox('/effort')]), 1), { selected: null }, 'Liste ohne Markierung');
        """);

    // ---- Effort-Regler ----

    [Fact]
    public void Effort_Regler_wird_für_jede_Stufe_erkannt() => Check("""
        for (const level of EFFORT_LEVELS) {
          eq(readEffortMenu(screen(effortMenu(level))), { levels: EFFORT_LEVELS, current: level, row: 5, sessionKey: true }, level);
          eq(readEffortMenu(screen(effortMenu(level, { plain: true }))).current, level, level + ' (Markerzeile wie V2)');
        }
        """);

    [Fact]
    public void Regler_mit_weniger_Stufen() => Check("""
        const m = readEffortMenu(screen(effortMenu('medium', { levels: ['low', 'medium', 'high'] })));
        eq([m.levels, m.current], [['low', 'medium', 'high'], 'medium'], 'drei Stufen');
        """);

    [Fact]
    public void Kein_Regler_ohne_genau_einen_Marker_oder_ohne_Kopf() => Check("""
        eq(readEffortMenu(screen(effortMenu('high', { markers: 0 }))), null, 'kein Marker');
        eq(readEffortMenu(screen(effortMenu('high', { markers: 2 }))), null, 'zwei Marker');
        eq(readEffortMenu(screen(effortMenu('high', { head: false }))), null, 'ohne Zeile Effort');
        eq(readEffortMenu(screen(['   Effort', '', 'Ich nehme   low     medium     high   heute'])), null, 'Skalenwörter im Gesprächstext ohne Marker');
        eq(readEffortMenu(screen(['   Effort', '', sp(60) + '▲', '   low     medium'])), null, 'Marker weit weg von jedem Wort'); // Zeichen: Claude-Daten
        eq(readEffortMenu(screen(['   Effort', '', '    ▲', '   low'])), null, 'nur ein Stufenwort'); // Zeichen: Claude-Daten
        """);

    [Fact]
    public void Regler_aus_Lauf_S() => Check("""
        eq(readEffortMenu(S3), { levels: EFFORT_LEVELS, current: 'medium', row: 33, sessionKey: true }, 'S3: Marker in der Spurlinie, mit Ultracode off');
        eq(readEffortMenu(S4a).current, 'high', 'S4a');
        eq(readEffortMenu(S9b).current, 'xhigh', 'S9b');
        eq(readEffortMenu(S5b).current, 'high', 'S5b: öffnet auf der Sitzungsstufe');
        eq([S1, S4b, S6b, S9c].map(readEffortMenu), [null, null, null, null], 'kein Regler');
        """);

    // ---- Modellwahl ----

    [Fact]
    public void Modellwahl_wird_erkannt() => Check("""
        const m = readModelMenu(screen(modelMenu()));
        eq(m.items.map(i => [i.number, i.label, i.current, i.selected]),
           [[1, 'Default (recommended)', false, true], [2, 'Opus 5.5', false, false], [3, 'Fable 5.1', false, false], [4, 'Sonnet 5.5', true, false]],
           'Einträge, Beschriftung ohne Beschreibung und ohne ✔');
        eq([m.hidden, m.sessionKey], [4, true], '+4 models, Sitzungstaste');
        const v2 = readModelMenu(screen([' Select model', ' ❯ 1. Default (recommended)  Opus 5.5 · …', '   2. Opus 5.5', '   … +4 models',
          ' ● High effort (default) ←/→ to adjust', ' Enter to set as default · s to use this session only · Esc to cancel']));
        eq([v2.items.length, v2.items[0].selected, v2.hidden], [2, true, 4], 'Form von V2');
        eq(readModelMenu(screen(modelMenu({ selected: 0 }))), null, 'ohne Auswahl');
        eq(readModelMenu(screen(modelMenu().slice(0, -1))), null, 'ohne Fußzeile');
        """);

    [Fact]
    public void Modellwahl_ohne_s_in_der_Fußzeile() => Check("""
        eq(readModelMenu(screen(modelMenu({ footer: '   Enter to confirm · Esc to cancel' }))).sessionKey, false, 'ohne s');
        """);

    [Fact]
    public void Familie_über_den_Anfang_der_Beschriftung() => Check("""
        eq([matchesFamily('Default (recommended)  Opus 5.5 · …', 'default'), matchesFamily('Opus 5.5', 'opus'),
            matchesFamily('Haiku 4.5', 'haiku'), matchesFamily('Default', 'default'), matchesFamily('Opus 5.5[1m]', 'opus')],
           [true, true, true, true, true], 'passt');
        eq([matchesFamily('Opusculum', 'opus'), matchesFamily('Opus 5.5', 'gpt'), matchesFamily(null, 'opus'), matchesFamily('Sonnet 5', 'opus')],
           [false, false, false, false], 'passt nicht');
        """);

    [Fact]
    public void Modellwahl_aus_Lauf_S() => Check("""
        const b = readModelMenu(S6b);
        eq(b.items.map(i => i.number), [1, 2, 3, 4, 5, 6, 7, 8, 9], 'S6b: neun Einträge, auch „↓ 9.“');
        eq(b.items.filter(i => i.selected).map(i => [i.number, i.label, i.current]), [[5, 'Haiku 5.5', true]], 'S6b: Auswahl auf dem aktuellen Modell');
        eq([b.items[0].label, b.items[8].label, b.hidden, b.sessionKey], ['Default (recommended)', 'Fable 5', 4, true], 'S6b');
        const c = readModelMenu(S6c5);
        eq(c.items.map(i => i.number), [2, 3, 4, 5, 6, 7, 8, 9, 10], 'S6c-runter5: „↑ 2.“ oben, eins weiter');
        eq([c.items[0].label, c.items[8].label, c.items[8].selected, c.hidden], ['Opus 5.5', 'Opus 4.8', true, 3], 'S6c-runter5: ❯ 10.');
        const d = readModelMenu(S6d);
        eq([d.items.find(i => i.selected).number, d.items[8].label, d.items[8].selected, d.hidden], [5, 'Opus 4.8', false, 3], 'S6d: „↓ 10.“');
        eq([S1, S3, S9c].map(readModelMenu), [null, null, null], 'keine Modellwahl');
        """);

    // ---- Rückfrage, Esc ----

    [Fact]
    public void Rückfrage_wird_erkannt() => Check("""
        eq(readEffortConfirm(screen(confirm('high'))), { level: 'high', yesSelected: true }, 'Yes markiert');
        eq(readEffortConfirm(screen(confirm('high', { yes: false }))), { level: 'high', yesSelected: false }, '❯ vor 2.');
        eq(readEffortConfirm(screen(confirm('high', { oneLine: true }))), { level: 'high', yesSelected: true }, 'beide Optionen in einer Zeile');
        eq(readEffortConfirm(screen(confirm('low', { extra: 4 }))), { level: 'low', yesSelected: true }, '„1. Yes“ 10 Zeilen unter dem Kopf');
        eq(readEffortConfirm(screen(confirm('low', { extra: 5 }))), null, '11 Zeilen unter dem Kopf');
        eq(readEffortConfirm(S9c), { level: 'xhigh', yesSelected: true }, 'S9c');
        eq([S3, S6b, S1].map(readEffortConfirm), [null, null, null], 'keine Rückfrage');
        """);

    [Fact]
    public void Esc_nur_bei_Esc_to_cancel() => Check("""
        eq(offersEsc(screen(modelMenu())), true, 'Modellwahl');
        eq(offersEsc(screen(promptBox(''))), false, 'Eingabezeile allein');
        eq(offersEsc(screen(['✻ Thinking… (esc to interrupt)', ...promptBox('')])), false, 'esc to interrupt'); // Zeichen: Claude-Daten
        eq([S3, S6b, S9c, S1].map(offersEsc), [true, true, false, false], 'Messung 2.1.309: Regler, Modellwahl ja; Rückfrage, Box nein');
        """);

    // ---- Ergebniszeilen ----

    [Fact]
    public void Ergebniszeilen_aus_Lauf_S() => Check("""
        eq(readResultLine(S4b, 34), { type: 'effort', value: 'high', row: 7 }, 'S4b: mit Anhang „: <Beschreibung>“');
        eq(readResultLine(S9d, 34), { type: 'effort', value: 'xhigh', row: 25 }, 'S9d: die unterste gilt');
        eq(readResultLine(S6e, 34), { type: 'model', value: 'Haiku 5.5', row: 13 }, 'S6e: ohne Backticks');
        eq(readResultLine(S5c, 34), { type: 'cancelled', value: null, row: 10 }, 'S5c: Esc im Regler');
        eq(readResultLine(S7b, 34), { type: 'kept', value: null, row: 16 }, 'S7b: Esc in der Modellwahl');
        eq(readResultLine(S9d, 25).type, 'kept', 'nur Zeilen über der Box zählen');
        eq(readResultLine(S1, 34), null, 'S1: kein Ergebnis');
        eq(readResultLine(screen(['  ⎿  Set model to `Fable 5.1` for this session only', ...promptBox()]), 1),
           { type: 'model', value: 'Fable 5.1', row: 0 }, 'Backticks wie im Protokoll');
        eq(readResultLine(screen(["  ⎿  Effort 'max' exceeds the cap for Opus 5.5 set by your settings or organization; set to 'high' instead",
          ...promptBox()]), 1).type, 'cap', 'Obergrenze der Organisation');
        eq(readResultLine(screen(['  ⎿  Set model to Opus 5.5 and saved as your default for new sessions', ...promptBox()]), 1),
           { type: 'other', value: null, row: 0 }, 'als Standard gespeichert ist kein Ergebnis des Schalters (unbekannte Abschlusszeile)');
        """);

    // ---- Puffer, Sperre, Tasten, Start ----

    [Fact]
    public void Bildschirm_aus_dem_Puffer() => Check("""
        const api = { getChars() { return this.c ? this.c[0] : ''; }, getWidth() { return this.c ? this.c[1] : 1; },
          isDim() { return this.c ? this.c[2] : 0; }, isInverse() { return this.c ? this.c[3] : 0; } };
        const data = { 0: [['Z', 1, 0, 0]], 5: [['宽', 2, 0, 0], ['', 0, 0, 0], ['', 1, 0, 0], ['g', 1, 134217728, 0], ['i', 1, 0, 67108864]], 6: [['x', 1, 0, 0]] };
        const buffer = type => ({ type, baseY: 5, viewportY: 0, length: 7,
          getNullCell: () => Object.assign(Object.create(api), { c: null }),
          getLine: y => data[y] === undefined ? undefined
            : { getCell: (x, cell) => { if (x >= data[y].length) return undefined; cell.c = data[y][x]; return cell; } } });
        const s = readScreenRows(buffer('normal'), 6, 3);
        eq([s.top, s.alternate, s.rows.length], [5, false, 3], 'ab baseY, nicht ab viewportY');
        eq(s.rows[0], { cells: ['宽', '', ' ', 'g', 'i', ' '], dim: [false, false, false, true, false, false],
          inverse: [false, false, false, false, true, false] }, 'breites Zeichen, leere Zelle, gedimmt und invers als true/false');
        eq([s.rows[1].cells, s.rows[2].cells], [['x', ' ', ' ', ' ', ' ', ' '], [' ', ' ', ' ', ' ', ' ', ' ']], 'kürzere und fehlende Zeile');
        eq(readScreenRows(buffer('alternate'), 6, 1).alternate, true, 'Alternativbildschirm');
        eq(rowText(s.rows[0]), '宽 gi ', 'rowText');
        """);

    [Fact]
    public void Schalter_gesperrt_mit_Grund() => Check("""
        const ok = { hooks: 'ok', ready: true, notReady: null };
        const empty = readPrompt(screen(promptBox('')));
        const lock = f => switchLock({ sessionState: ok, prompt: empty, claudeRunning: true, running: false, ...f });
        eq(lock({ running: true, claudeRunning: false, sessionState: undefined }), 'Umschalten läuft …', 'läuft');
        eq(lock({ claudeRunning: false, sessionState: undefined }), 'Claude läuft nicht.', 'Claude beendet');
        eq(lock({ sessionState: undefined, prompt: { found: false } }), 'Claude hat sich noch nicht gemeldet.', 'ohne session-state');
        eq(lock({ sessionState: { ...ok, hooks: 'pending' } }), 'Claude hat sich noch nicht gemeldet.', 'hooks pending');
        eq(lock({ sessionState: { ...ok, hooks: 'off', ready: false } }), 'Ohne Cockpit-Hooks nicht verfügbar.', 'hooks off');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'working' }, prompt: { found: false } }), 'Claude arbeitet.',
           'Code working → Satz mit Punkt');
        for (const [code, text] of [['starting', 'Claude startet noch.'], ['ended', 'Sitzung beendet.'], ['question', 'Frage offen.'], ['permission', 'Freigabe offen.']])
          eq(lock({ sessionState: { ...ok, ready: false, notReady: code } }), text, 'Code ' + code);
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'zukunft' } }), 'Claude ist nicht bereit.', 'unbekannter Code');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: '' } }), 'Claude ist nicht bereit.', 'ohne Grund');
        eq(lock({ prompt: { found: false } }), 'Claudes Eingabezeile ist nicht zu sehen.', 'keine Eingabezeile');
        eq(lock({ prompt: readPrompt(screen(promptBox('abc'))) }), 'Eingabezeile nicht leer.', 'getippt');
        eq(lock({ prompt: readPrompt(screen(promptBox('Nein, das reicht', 'd'.repeat(16)))) }), null, 'nur grauer Vorschlag');
        eq(lock({ prompt: readPrompt(S1) }), null, 'S1: gedimmter Platzhalter');
        """);

    [Fact]
    public void switchLock_englisch() => JsModule.LoadWithQuery("?lang=en", "picker-sequence.js").Check(FakeClaude.Script + """
        const ok = { hooks: 'ok', ready: true, notReady: null };
        const empty = readPrompt(screen(promptBox('')));
        const lock = f => switchLock({ sessionState: ok, prompt: empty, claudeRunning: true, running: false, ...f });
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'working' } }), 'Claude is working.', 'working');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'permission' } }), 'Permission request open.', 'permission');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'zukunft' } }), 'Claude is not ready.', 'unbekannter Code');
        """);

    // ---- Englisch: nur Texte; Tastenweg, Zeiten und Vergleiche mit Claudes Bildschirm bleiben ----

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery("?lang=en", "picker-sequence.js", "texts/model.js").Check(FakeClaude.Script + body);

    [Fact]
    public void Gruende_englisch() => CheckEn("""
        const german = /[äöüÄÖÜß„“]|\b(Claude[s]? (ist|hat|bietet|zeigt|meldet|wartet|nicht)|bitte|nicht|Eingabe|Sitzung|Zeitgrenze|Abgebrochen)\b/;
        const texts = [];
        for (const group of ['reasons', 'lock', 'notes', 'menu', 'family'])
          for (const [name, value] of Object.entries(modelTexts[group]))
            texts.push([group + '.' + name, typeof value === 'function' ? value({ level: 'high', name: 'Opus', given: 'Question open', reason: 'Time limit exceeded.' }) : value]);
        eq(texts.length > 40, true, 'alle Gruppen gelesen');
        eq(texts.filter(([, text]) => german.test(text)).map(([name]) => name), [], 'nichts Deutsches');
        eq(modelTexts.reasons.effortUnavailable({ level: 'max' }), 'Claude does not offer "max" here.', 'Stufe nicht angeboten');
        eq(modelTexts.reasons.modelNotFound({ name: 'Fable' }), 'Model "Fable" not found in Claude\'s list.', 'Modell nicht gefunden');
        eq(startSwitch({ kind: 'effort', target: 'zzz' }, screen(promptBox('')), 0).run.reason, 'Unknown target.', 'Ziel');
        eq(startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('abc')), 0).run.reason, 'Input line is not empty.', 'Eingabezeile');
        eq(takeOverSwitch(startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('')), 0).run).run.reason,
           'Cancelled: input in the terminal.', 'Standardgrund');
        eq(MODEL_FAMILIES.map(f => f.label), ['Default', 'Opus', 'Sonnet', 'Haiku', 'Fable'], 'Anzeigenamen');
        eq(MODEL_FAMILIES.map(f => f.menuLabel), ['Default', 'Opus', 'Sonnet', 'Haiku', 'Fable'], 'Claudes Wort bleibt');
        """);

    [Fact]
    public void stopIfNotReady_englisch_ganz_englisch() => CheckEn("""
        const go = startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('')), 0).run;
        const ready = { hooks: 'ok', ready: false };
        eq(stopIfNotReady(go, { ...ready, notReady: 'working' }).run.reason, 'Claude is working; check the terminal.', 'Code working');
        eq(stopIfNotReady(go, { ...ready, notReady: 'permission' }).run.reason, 'Permission request open; check the terminal.', 'Code permission');
        eq(stopIfNotReady(go, { ...ready, notReady: 'zukunft' }).run.reason,
           'Claude is waiting for permission or is working; check the terminal.', 'unbekannter Code');
        eq(stopIfNotReady(go, { ...ready, notReady: 'working' }).keys, [], 'keine Taste');
        """);

    [Fact]
    public void Folge_abgebrochen_und_fremd_englisch() => CheckEn("""
        const go = startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('')), 0).run;
        const escaped = { ...go, phase: 'escaped', reason: 'Time limit exceeded.' };
        const foreign = screen(['   Do you want to proceed?', '   Esc to cancel · Tab to amend']);
        const step = stepSwitch(escaped, foreign, 100);
        eq([step.keys, step.run.status, step.run.reason],
           [[], 'unknown', 'Time limit exceeded. Claude shows a different dialog; check the terminal.'], 'Zusammensetzung ganz englisch');
        eq(stepSwitch(go, foreign, 100).run.reason, 'Claude shows a different dialog; check the terminal.', 'ohne eigenen Esc');
        """);

    [Fact]
    public void switchLogText_bleibt_deutsch_unter_Englisch() => CheckEn("""
        eq(switchLogText({ kind: 'effort', target: 'high', status: 'done', resultValue: 'high' }), 'Schalter: Effort → high, erfolgreich', 'Effort');
        eq(switchLogText({ kind: 'model', target: 'default', status: 'aborted' }), 'Schalter: Modell → Standard, abgebrochen', 'Standard bleibt deutsch');
        eq(switchLogText({ kind: 'model', target: 'fable', status: 'unknown' }), 'Schalter: Modell → Fable, abgebrochen', 'Modell');
        """);

    [Fact]
    public void Menue_englisch() => CheckEn("""
        eq([modelTexts.menu.effortHeading, modelTexts.menu.modelHeading, modelTexts.family.default],
           ['Effort (this session only)', 'Model (this session only)', 'Default'], 'Überschriften und Standard');
        eq(switchLock({ sessionState: { hooks: 'ok', ready: true }, prompt: { found: true, typed: '' }, claudeRunning: false, running: false }),
           'Claude is not running.', 'Sperre');
        eq(switchLock({ sessionState: { hooks: 'ok', ready: true }, prompt: { found: true, typed: '' }, claudeRunning: true, running: true }),
           'Switching…', 'läuft');
        """);

    [Fact]
    public void Tasten_Konstanten_und_getippter_Text() => Check("""
        eq(textKeys('/effort').map(k => [k.key, k.code, k.keyCode]),
           [['/', 'Slash', 191], ['e', 'KeyE', 69], ['f', 'KeyF', 70], ['f', 'KeyF', 70], ['o', 'KeyO', 79], ['r', 'KeyR', 82], ['t', 'KeyT', 84]], '/effort');
        eq(textKeys('s'), [KEYS.S], 's');
        for (const bad of ['A', ' ', 'ä', '1', '/a-']) {
          let error = null;
          try { textKeys(bad); } catch (e) { error = e instanceof TypeError; }
          eq(error, true, 'TypeError für „' + bad + '“');
        }
        eq(Object.keys(KEYS), ['ENTER', 'ESCAPE', 'BACKSPACE', 'LEFT', 'UP', 'RIGHT', 'DOWN', 'S'], 'Namen');
        eq(Object.values(KEYS).map(k => [k.key, k.code, k.keyCode]),
           [['Enter', 'Enter', 13], ['Escape', 'Escape', 27], ['Backspace', 'Backspace', 8], ['ArrowLeft', 'ArrowLeft', 37],
            ['ArrowUp', 'ArrowUp', 38], ['ArrowRight', 'ArrowRight', 39], ['ArrowDown', 'ArrowDown', 40], ['s', 'KeyS', 83]], 'Werte');
        eq([Object.isFrozen(KEYS), Object.isFrozen(KEYS.S), Object.isFrozen(EFFORT_LEVELS), Object.isFrozen(MODEL_FAMILIES),
            Object.isFrozen(MODEL_FAMILIES[0]), Object.isFrozen(SWITCH_TIMEOUTS)], [true, true, true, true, true, true], 'eingefroren');
        eq(EFFORT_LEVELS, ['low', 'medium', 'high', 'xhigh', 'max'], 'Stufen');
        eq(MODEL_FAMILIES, [{ id: 'default', label: 'Standard', menuLabel: 'Default' }, { id: 'opus', label: 'Opus', menuLabel: 'Opus' },
           { id: 'sonnet', label: 'Sonnet', menuLabel: 'Sonnet' }, { id: 'haiku', label: 'Haiku', menuLabel: 'Haiku' },
           { id: 'fable', label: 'Fable', menuLabel: 'Fable' }], 'Familien');
        eq([SWITCH_TICK_MS, SWITCH_TIMEOUTS], [50, { echoMs: 1500, menuMs: 3000, stepMs: 1000, applyMs: 3000, totalMs: 15000 }], 'Zeiten');
        """);

    [Fact]
    public void Start_nur_bei_leerer_Eingabezeile() => Check("""
        const busy = startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('abc')), 0);
        eq([busy.run.status, busy.run.reason, busy.keys], ['aborted', 'Eingabezeile nicht leer.', []], 'getippter Text');
        const hidden = startSwitch({ kind: 'model', target: 'opus' }, S3, 0);
        eq([hidden.run.status, hidden.run.reason, hidden.keys], ['aborted', 'Claudes Eingabezeile ist nicht zu sehen.', []], 'Regler offen');
        for (const request of [{ kind: 'effort', target: 'ultra' }, { kind: 'model', target: 'gpt' }, { kind: 'x', target: 'low' }, null]) {
          const bad = startSwitch(request, S1, 0);
          eq([bad.run.status, bad.run.reason, bad.keys], ['aborted', 'Unbekanntes Ziel.', []], 'Ziel ' + JSON.stringify(request));
        }
        const go = startSwitch({ kind: 'model', target: 'opus' }, S1, 0);
        eq([go.run.status, go.run.kind, go.run.target, go.keys.map(k => k.key).join('')], ['running', 'model', 'opus', '/model'],
           'S1: grauer Platzhalter gilt als leer');
        eq(stepSwitch(busy.run, S1, 50), { run: busy.run, keys: [] }, 'beendete Folge sendet nichts');
        """);

    // ---- Effort-Folge ----

    [Fact]
    public void Effort_Folge_für_jede_Stufe() => Check("""
        const expected = {
          low: ['ArrowLeft', 'ArrowLeft'], medium: ['ArrowLeft'], high: [], xhigh: ['ArrowRight'], max: ['ArrowRight', 'ArrowRight'],
        };
        for (const target of EFFORT_LEVELS) {
          const { keys, run } = drive({ kind: 'effort', target }, fakeClaude({ effort: 'high' }));
          eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter', ...expected[target], 's'], 'Tasten ' + target);
          eq([run.status, run.resultValue, run.reason], ['done', target, ''], 'Ergebnis ' + target);
        }
        const withConfirm = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true }));
        eq(withConfirm.keys.slice(-2), ['s', 'Enter'], 'Rückfrage mit Enter bestätigt');
        eq([withConfirm.run.status, withConfirm.run.resultValue], ['done', 'max'], 'Ergebnis nach der Rückfrage');
        """);

    [Fact]
    public void Marker_bewegt_sich_nicht_dann_Esc_und_keine_weitere_Taste() => Check("""
        const { keys, run, elapsed } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', ignoreArrows: true }));
        eq(keys.slice(7), ['Enter', 'ArrowRight', 'Escape'], 'genau ein Pfeil, dann Esc');
        eq([run.status, run.reason], ['aborted', 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste.'], 'abgebrochen');
        eq(elapsed >= 1000 && elapsed < 1300, true, 'Esc nach stepMs (' + elapsed + ' ms)');
        """);

    [Fact]
    public void Stufe_fehlt_im_Regler() => Check("""
        const { keys, run } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', levels: ['low', 'medium', 'high', 'xhigh'] }));
        eq(keys.slice(-2), ['Enter', 'Escape'], 'nach Enter sofort Esc');
        eq([run.status, run.reason], ['aborted', 'Claude bietet „max“ hier nicht an.'], 'Grund');
        """);

    [Fact]
    public void Marker_springt_unerwartet() => Check("""
        const { keys, run } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'low', jump: true }));
        eq(keys.slice(7), ['Enter', 'ArrowRight', 'Escape'], 'nach dem ersten Pfeil sofort Esc');
        eq([run.status, run.reason], ['aborted', 'Claudes Effort-Regler zeigt eine unerwartete Stufe.'], 'Grund');
        """);

    [Fact]
    public void Rückfrage_mit_anderer_Stufe() => Check("""
        const { keys, run } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, confirmLevel: 'low' }));
        eq(keys.slice(-2), ['s', 'Escape'], 'Esc statt Enter');
        eq([run.status, run.reason], ['aborted', 'Claudes Rückfrage nennt eine andere Stufe.'], 'Grund');
        """);

    [Fact]
    public void Unbekannter_Bildschirm_nach_Enter() => Check("""
        // Esc nur ins eigene Menü; ein Bild, das sich keinem eigenen Menü zuordnen lässt, bekommt
        // keine Taste. Mit Claudes leerer Eingabezeile ist das Menü zu (abgebrochen), sonst ist das Bild nicht zuzuordnen.
        const quiet = drive({ kind: 'effort', target: 'low' }, fakeClaude({ unknownAfterEnter: true }));
        eq([quiet.keys.slice(7), quiet.run.status, quiet.run.reason],
           [['Enter'], 'unknown', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'nicht zuzuordnen, ohne „Esc to cancel“');
        eq(quiet.elapsed >= 3000 && quiet.elapsed < 3300, true, 'nach menuMs');
        const esc = drive({ kind: 'effort', target: 'low' }, fakeClaude({ unknownAfterEnter: 'esc' }));
        eq([esc.keys.slice(7), esc.run.status, esc.run.reason],
           [['Enter'], 'unknown', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'nur „Esc to cancel“: kein Esc, sofort');
        eq(esc.elapsed < 300, true, 'fremder Dialog: Ende im nächsten Takt (' + esc.elapsed + ' ms)');
        const prompt = drive({ kind: 'effort', target: 'low' }, fakeClaude({ unknownAfterEnter: 'prompt' }));
        eq([prompt.keys.slice(7), prompt.run.status, prompt.run.reason],
           [['Enter'], 'aborted', 'Claudes Effort-Regler nicht erkannt; nichts weiter gesendet.'], 'Eingabezeile wieder da: Menü zu');
        const model = drive({ kind: 'model', target: 'opus' }, fakeClaude({ unknownAfterEnter: true }));
        eq([model.keys.slice(6), model.run.reason], [['Enter'], 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'Modellwahl');
        const modelPrompt = drive({ kind: 'model', target: 'opus' }, fakeClaude({ unknownAfterEnter: 'prompt' }));
        eq([modelPrompt.keys.slice(6), modelPrompt.run.reason], [['Enter'], 'Claudes Modellwahl nicht erkannt; nichts weiter gesendet.'],
           'Modellwahl, Eingabezeile wieder da');
        """);

    [Fact]
    public void Befehl_kommt_nicht_an() => Check("""
        const claude = fakeClaude({ dropTyping: true });
        const dropped = drive({ kind: 'effort', target: 'low' }, claude);
        eq(dropped.keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Backspace', 'Backspace', 'Backspace', 'Backspace'], 'vier Rücktasten für /eff');
        eq([dropped.run.status, dropped.run.reason, claude.state().input], ['aborted', 'Der Befehl kam nicht in Claudes Eingabezeile an.', ''], 'Zeile wieder leer');
        eq(dropped.elapsed >= 1500 && dropped.elapsed < 1600, true, 'nach echoMs');
        const foreign = drive({ kind: 'effort', target: 'low' }, fakeClaude({ foreign: 'Hallo' }));
        eq([foreign.keys.length, foreign.run.status], [7, 'aborted'], 'fremder Text: keine Taste');
        """);

    [Fact]
    public void Vorschlagsliste_mit_anderem_Befehl() => Check("""
        const claude = fakeClaude({ commands: ['/effort-plan', '/effort'] });
        const { keys, run } = drive({ kind: 'effort', target: 'low' }, claude);
        eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', ...Array(7).fill('Backspace')], 'kein Enter, sieben Rücktasten');
        eq([run.status, run.reason, claude.state().input], ['aborted', 'Claudes Vorschlagsliste zeigt einen anderen Befehl.', ''], 'Grund');
        const model = drive({ kind: 'model', target: 'opus' }, fakeClaude({ commands: ['/model-review', '/model'] }));
        eq([model.keys.length, model.run.reason], [12, 'Claudes Vorschlagsliste zeigt einen anderen Befehl.'], 'Modell');
        const none = drive({ kind: 'effort', target: 'low' }, fakeClaude({ commands: [] }));
        eq(none.run.status, 'done', 'ohne Liste weiter wie bisher');
        """);

    [Fact]
    public void Ohne_Ergebniszeile_ungewiss() => Check("""
        const { keys, run, elapsed } = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'high', silent: true }));
        eq(keys[keys.length - 1], 's', 'keine Taste nach s');
        eq([run.status, run.reason], ['unknown', 'Claude hat die Änderung nicht bestätigt; bitte im Terminal prüfen.'], 'ungewiss');
        eq(elapsed >= 3000, true, 'erst nach applyMs');
        const model = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 3, current: 4, silent: true }));
        eq([model.keys.slice(6), model.run.status], [['Enter', 's'], 'unknown'], 'Modell');
        """);

    [Fact]
    public void Alte_Ergebniszeile_anderer_Stufe_zählt_nicht() => Check("""
        for (const alternate of [false, true]) {
          const { run } = drive({ kind: 'effort', target: 'high' }, fakeClaude({ effort: 'high', oldResult: 'low', silent: true, alternate }));
          eq(run.status, 'unknown', 'alte Zeile „low“, Ziel high, alternate ' + alternate);
        }
        """);

    [Fact]
    public void Gleiche_Stufe_zweimal_in_beiden_Bildschirmarten() => Check("""
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ effort: 'high', alternate });
          const first = drive({ kind: 'effort', target: 'low' }, claude);
          const second = drive({ kind: 'effort', target: 'low' }, claude);
          eq([first.run.status, second.run.status, second.run.resultValue], ['done', 'done', 'low'], 'zweimal low, alternate ' + alternate);
          eq(second.keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter', 's'], 'zweites Mal ohne Pfeil, alternate ' + alternate);
          const model = fakeClaude({ selected: 3, current: 3, alternate });
          eq([drive({ kind: 'model', target: 'fable' }, model).run.status, drive({ kind: 'model', target: 'fable' }, model).run.status],
             ['done', 'done'], 'zweimal Fable, alternate ' + alternate);
        }
        // Bewusst hingenommen: Schreibt Claude nichts, gilt eine alte, gleichlautende Zeile als Erfolg.
        eq(drive({ kind: 'effort', target: 'high' }, fakeClaude({ effort: 'high', oldResult: 'high', silent: true })).run.status, 'done',
           'alte gleichlautende Zeile');
        """);

    [Fact]
    public void Ergebnis_im_Vollbild_weit_über_der_Box() => Check("""
        const claude = fakeClaude({ effort: 'high', alternate: true, midConversation: true, history: ['❯ Sag nur ok.', '', '● ok'] });
        const { keys, run } = drive({ kind: 'effort', target: 'xhigh' }, claude);
        eq(keys.slice(7), ['Enter', 'ArrowRight', 's', 'Enter'], 'Pfeil, s, Rückfrage');
        eq([run.status, run.resultValue], ['done', 'xhigh'], 'erfolgreich');
        const s = claude.screen(0), p = readPrompt(s), line = readResultLine(s, p.boxTop);
        eq([s.alternate, line.value, p.boxTop - line.row >= 10], [true, 'xhigh', true], 'Ergebniszeile weit über der Box (' + line.row + '/' + p.boxTop + ')');
        """);

    [Fact]
    public void Esc_Ergebnis_ist_kein_Erfolg() => Check("""
        const effort = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'high', sResult: 'cancel' }));
        eq([effort.run.status, effort.run.reason, effort.keys[effort.keys.length - 1]],
           ['unknown', 'Claude meldet keine Änderung; bitte im Terminal prüfen.', 's'], 'nach s: ⎿  Cancelled ist nicht der Erfolg');
        eq(effort.elapsed >= 3000, true, 'erst nach applyMs');
        const model = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 3, current: 4, sResult: 'cancel', alternate: true }));
        eq([model.run.status, model.run.reason, model.keys[model.keys.length - 1]],
           ['unknown', 'Claude meldet keine Änderung; bitte im Terminal prüfen.', 's'], 'nach s: ⎿  Kept model as …');
        """);

    [Fact]
    public void Vorschlagsliste_unter_der_Box() => Check("""
        const below = (...list) => screen([...promptBox('/effort').slice(0, 3), ...list]);
        eq(readSuggestions(below('  ❯ /effort         Effort', '    /code-review    Review'), 1), { selected: '/effort' }, 'unten, eigene markiert');
        eq(readSuggestions(below('    /effort         Effort', '  ❯ /effort-plan    Plan'), 1), { selected: '/effort-plan' }, 'unten, fremde markiert');
        eq(readSuggestions(below('  ? for shortcuts'), 1), null, 'Hinweiszeile unter der Box ist keine Liste');
        eq(readSuggestions(below('', '  ❯ /effort         Effort'), 1), { selected: '/effort' }, 'auch nicht unmittelbar unter der Linie');
        eq(readSuggestions(screen(promptBox('/effort')), 1), null, 'keine Liste');
        const claude = fakeClaude({ listBelow: true, commands: ['/effort-plan', '/effort'] });
        const { keys, run } = drive({ kind: 'effort', target: 'low' }, claude);
        eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', ...Array(7).fill('Backspace')], 'unten fremd markiert: kein Enter, sieben Rücktasten');
        eq([run.status, run.reason, claude.state().input], ['aborted', 'Claudes Vorschlagsliste zeigt einen anderen Befehl.', ''], 'Grund');
        const own = drive({ kind: 'model', target: 'opus' }, fakeClaude({ listBelow: true, commands: ['/model', '/model-review'] }));
        eq([own.keys.slice(6, 7), own.run.status], [['Enter'], 'done'], 'unten, eigene markiert: weiter');
        """);

    [Fact]
    public void Nach_s_zählt_nur_die_Erfolgszeile_alte_Zeile_wird_übergangen() => Check("""
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ effort: 'high', cancelledFirst: true, alternate });
          const { keys, run, elapsed } = drive({ kind: 'effort', target: 'low' }, claude);
          eq(keys[keys.length - 1], 's', 'letzte Taste s, alternate ' + alternate);
          eq([run.status, run.resultValue, run.reason], ['done', 'low', ''], 'erst Cancelled, dann Erfolgszeile → done, alternate ' + alternate);
          eq(elapsed >= 400 && elapsed < 3000, true, 'wartet auf die Erfolgszeile (' + elapsed + ' ms)');
        }
        const confirmed = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, cancelledFirst: true }));
        eq([confirmed.keys.slice(-2), confirmed.run.status, confirmed.run.resultValue], [['s', 'Enter'], 'done', 'max'], 'auch nach Enter in der Rückfrage');
        """);

    [Fact]
    public void Obergrenze_der_Organisation_ungewiss() => Check("""
        const { keys, run, elapsed } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'medium', cap: 'high' }));
        eq(keys.slice(7), ['Enter', 'ArrowRight', 'ArrowRight', 'ArrowRight', 's'], 'keine Taste nach s');
        eq([run.status, run.reason], ['unknown', 'Claude hat die Stufe begrenzt; bitte im Terminal prüfen.'], 'Grund');
        eq(elapsed >= 3000, true, 'erst nach applyMs');
        """);

    [Fact]
    public void Gesamtzeitgrenze() => Check("""
        const models = Array.from({ length: 20 }, (_, i) => 'Opus ' + (i + 1));
        const { keys, run, elapsed } = drive({ kind: 'model', target: 'haiku' },
          fakeClaude({ models, selected: 1, current: 1, window: 4, arrowDelayMs: 900 }));
        eq([run.status, run.reason, keys[keys.length - 1]], ['aborted', 'Zeitgrenze überschritten.', 'Escape'], 'Esc nach 15 s');
        eq(elapsed >= 15000 && elapsed < 15100, true, 'ab Start gezählt (' + elapsed + ' ms)');
        eq(keys.filter(k => k === 'ArrowDown').length < 19, true, 'Liste nicht zu Ende gesucht');
        """);

    // ---- Modell-Folge ----

    [Fact]
    public void Modell_Folge_sichtbare_Zeile() => Check("""
        const { keys, run } = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, window: 4 }));
        eq(keys, ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 'ArrowDown', 'ArrowDown', 's'], 'Tasten');
        eq([run.status, run.resultValue], ['done', 'Fable 5.1'], 'Ergebnis');
        """);

    [Fact]
    public void Modell_nach_oben() => Check("""
        const { keys, run } = drive({ kind: 'model', target: 'opus' }, fakeClaude({ selected: 4, current: 4, window: 4 }));
        eq(keys.slice(6), ['Enter', 'ArrowUp', 'ArrowUp', 's'], 'zweimal hoch');
        eq([run.status, run.resultValue], ['done', 'Opus 5.5'], 'Ergebnis');
        """);

    [Fact]
    public void Modell_im_Fenster_von_neun_ab_dem_aktuellen() => Check("""
        const cases = { fable: ['ArrowUp', 'ArrowUp'], default: ['ArrowUp', 'ArrowUp', 'ArrowUp', 'ArrowUp'], sonnet: ['ArrowUp'], haiku: [], opus: ['ArrowUp', 'ArrowUp', 'ArrowUp'] };
        for (const target of Object.keys(cases)) {
          const { keys, run } = drive({ kind: 'model', target }, fakeClaude({ models: MODELS_S, current: 5 }));
          eq(keys.slice(7), [...cases[target], 's'], 'Auswahl startet auf Haiku 5.5 (5.), Ziel ' + target);
          eq(run.status, 'done', 'Ergebnis ' + target);
        }
        """);

    [Fact]
    public void Modell_oben_verdeckt_wird_erst_angesehen() => Check("""
        // Aktuelles Modell 12: Fenster 4–12, oben verdeckt. Die erste passende Zeile („Opus 5.5“, 2.) liegt oben; sichtbar
        // sind nur spätere Opus-Zeilen (8., 10.). Die Folge blättert hoch, bis 1. zu sehen ist, und wählt dann 2.
        const claude = fakeClaude({ models: MODELS_S, current: 12 });
        const { keys, run } = drive({ kind: 'model', target: 'opus' }, claude);
        eq(keys.slice(7), [...Array(11).fill('ArrowUp'), 'ArrowDown', 's'], 'hoch bis 1., dann 2.');
        eq([run.status, run.resultValue, claude.state().model], ['done', 'Opus 5.5', 'Opus 5.5'], 'erste passende Zeile');
        """);

    [Fact]
    public void Modell_hinter_plus_N() => Check("""
        const models = [...V2_ITEMS, 'Sonnet 5', 'Haiku 4.5', 'Opus 5', 'Fable 5'];
        const { keys, run } = drive({ kind: 'model', target: 'haiku' }, fakeClaude({ models, selected: 1, current: 4, window: 4 }));
        eq(keys.slice(7), ['ArrowDown', 'ArrowDown', 'ArrowDown', 'ArrowDown', 'ArrowDown', 's'], 'bis Haiku 4.5 (6.)');
        eq([run.status, run.resultValue], ['done', 'Haiku 4.5'], 'Ergebnis');
        """);

    [Fact]
    public void Modell_nicht_in_der_Liste() => Check("""
        const models = [...V2_ITEMS, 'Sonnet 5', 'Opus 5', 'Fable 5', 'Opus 4.8'];
        const { keys, run } = drive({ kind: 'model', target: 'haiku' }, fakeClaude({ models, selected: 1, current: 4, window: 4 }));
        const downs = keys.filter(k => k === 'ArrowDown').length;
        eq([downs, downs <= 4 + 4 + 1, keys[keys.length - 1]], [7, true, 'Escape'], 'bis zum letzten Eintrag, dann Esc');
        eq([run.status, run.reason], ['aborted', 'Modell „Haiku“ nicht in Claudes Liste gefunden.'], 'Grund');
        """);

    [Fact]
    public void Modellwahl_ohne_Sitzungstaste() => Check("""
        const { keys, run } = drive({ kind: 'model', target: 'fable' },
          fakeClaude({ selected: 1, current: 4, footer: '   Enter to confirm · Esc to cancel' }));
        eq(keys, ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 'Escape'], 'nach Enter sofort Esc, kein Pfeil, kein s');
        eq([run.status, run.reason], ['aborted', 'Claudes Modellwahl bietet „nur diese Sitzung“ nicht an.'], 'Grund');
        """);

    [Fact]
    public void Modell_Abweichungen() => Check("""
        const stuck = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, ignoreArrows: true }));
        eq([stuck.keys.slice(7), stuck.run.reason], [['ArrowDown', 'Escape'], 'Claudes Modellwahl reagiert nicht auf die Pfeiltaste.'], 'Pfeil ohne Wirkung');
        const jump = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, jump: true }));
        eq([jump.keys.slice(7), jump.run.reason], [['ArrowDown', 'Escape'], 'Claudes Modellwahl zeigt eine unerwartete Auswahl.'], 'Sprung');
        """);

    // ---- Messung mit Claude Code 2.1.309 nachgespielt ----

    [Fact]
    public void Folgen_aus_Lauf_S_nachgespielt() => Check("""
        const effort = drive({ kind: 'effort', target: 'high' }, replay('S1',
          [['S1', '/ e f f o r t', 'S2'], ['S2', 'Enter', 'S3'], ['S3', 'ArrowRight', 'S4a'], ['S4a', 's', 'S4b']]));
        eq([effort.keys.join(' '), effort.run.status, effort.run.resultValue], ['/ e f f o r t Enter ArrowRight s', 'done', 'high'], 'S1 → S4b');
        const model = drive({ kind: 'model', target: 'haiku' }, replay('S4b',
          [['S4b', '/ m o d e l', 'S6a'], ['S6a', 'Enter', 'S6b'], ['S6b', 's', 'S6e']]));
        eq([model.keys.join(' '), model.run.status, model.run.resultValue], ['/ m o d e l Enter s', 'done', 'Haiku 5.5'], 'S4b → S6e');
        const ask = drive({ kind: 'effort', target: 'xhigh' }, replay('S8b',
          [['S8b', '/ e f f o r t', 'S5a'], ['S5a', 'Enter', 'S9a'], ['S9a', 'ArrowRight', 'S9b'], ['S9b', 's', 'S9c'], ['S9c', 'Enter', 'S9d']]));
        eq([ask.keys.join(' '), ask.run.status, ask.run.resultValue], ['/ e f f o r t Enter ArrowRight s Enter', 'done', 'xhigh'], 'S8b → S9d mit Rückfrage');
        const esc = drive({ kind: 'effort', target: 'max' }, replay('S4b',
          [['S4b', '/ e f f o r t', 'S5a'], ['S5a', 'Enter', 'S5b'], ['S5b', 'ArrowRight Escape', 'S5c']]));
        eq([esc.keys.join(' '), esc.run.status, esc.run.reason],
           ['/ e f f o r t Enter ArrowRight Escape', 'aborted', 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste.'], 'S5b → Esc → S5c');
        """);

    // ---- Eingabe des Nutzers, Protokoll, vorläufige Anzeige ----

    [Fact]
    public void Eingabe_des_Nutzers_bricht_ohne_Taste_ab() => Check("""
        const claude = fakeClaude({ effort: 'high' });
        const { keys, run, now } = drive({ kind: 'effort', target: 'max' }, claude, { takeOverAt: 'Enter' });
        eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter'], 'nach Enter keine Taste');
        eq([run.status, run.reason], ['aborted', 'Abgebrochen: Eingabe im Terminal.'], 'Grund');
        eq(stepSwitch(run, claude.screen(now), now + 50).keys, [], 'ein weiterer Schritt liefert nichts');
        eq(takeOverSwitch(run, 'anders'), { run, keys: [] }, 'beendete Folge bleibt, wie sie ist');
        const fresh = startSwitch({ kind: 'model', target: 'opus' }, screen(promptBox('')), 0).run;
        eq([takeOverSwitch(fresh, 'Claude ist beendet.').run.reason, takeOverSwitch(fresh, 'Claude ist beendet.').keys],
           ['Claude ist beendet.', []], 'eigener Grund, keine Taste');
        """);

    [Fact]
    public void Protokolltext_ohne_Bildschirminhalt() => Check("""
        eq(switchLogText({ kind: 'effort', target: 'high', status: 'done', resultValue: 'high' }), 'Schalter: Effort → high, erfolgreich', 'Effort');
        eq(switchLogText({ kind: 'model', target: 'fable', status: 'aborted', resultValue: null }), 'Schalter: Modell → Fable, abgebrochen', 'Modell');
        eq(switchLogText({ kind: 'effort', target: 'low', status: 'unknown' }), 'Schalter: Effort → low, abgebrochen', 'ungewiss');
        const done = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4 })).run;
        eq([done.resultValue, switchLogText(done)], ['Fable 5.1', 'Schalter: Modell → Fable, erfolgreich'], 'Familie, nie der Name vom Bildschirm');
        """);

    [Fact]
    public void Vorläufiger_Wert_endet_mit_Bestätigung_oder_nach_einer_Runde() => Check("""
        const pending = { kind: 'effort', value: 'low', turnStarted: false };
        eq(settlePending(pending, { effort: 'low', ready: true }), null, 'Claude meldet den Wert');
        const turn = settlePending(pending, { effort: 'high', ready: false });
        eq(turn, { kind: 'effort', value: 'low', turnStarted: true }, 'Runde beginnt');
        eq(settlePending(turn, { effort: 'high', ready: true }), null, 'nach der Runde gilt der Wert der Hooks');
        eq(settlePending(pending, { effort: 'high', ready: true }), pending, 'ohne Runde bleibt er');
        eq(settlePending({ kind: 'model', value: 'Fable 5.1', turnStarted: false }, { model: 'Fable 5.1', modelId: null, ready: true }), null, 'Modell');
        eq([settlePending(null, { ready: true }), settlePending(pending, undefined)], [null, pending], 'ohne Wert, ohne Zustand');
        """);

    // ---- Esc-Ergebnis, Liste unter der Box, stabiles Bild vor Enter, Rückfrage nur ohne Regler und Modellwahl,
    // Fußzeile des Reglers, Schutzzweige ----

    [Fact]
    public void Nach_eigenem_Esc_entscheidet_Claudes_Abbruchzeile() => Check("""
        // Esc schließt, „⎿  Cancelled“ bzw. „⎿  Kept model as …“ kommt erst 400 ms später: abgebrochen erst mit der Zeile.
        const late = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', ignoreArrows: true, escResult: 'late' }));
        eq([late.keys.slice(7), late.run.status, late.run.reason],
           [['Enter', 'ArrowRight', 'Escape'], 'aborted', 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste.'], 'Regler: Esc, dann Cancelled');
        eq(late.elapsed >= 1550 && late.elapsed < 1700, true, 'Regler wartet auf Claudes Abbruchzeile (' + late.elapsed + ' ms)');
        const kept = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, ignoreArrows: true, escResult: 'late' }));
        eq([kept.keys.slice(6), kept.run.status], [['Enter', 'ArrowDown', 'Escape'], 'aborted'], 'Modellwahl: Esc, dann Kept model as …');
        eq(kept.elapsed >= 1550 && kept.elapsed < 1700, true, 'Modellwahl wartet (' + kept.elapsed + ' ms)');
        """);

    [Fact]
    public void Esc_ohne_Abbruchzeile_ungewiss_ohne_zweites_Esc() => Check("""
        const cases = [
          [{ kind: 'effort', target: 'max' }, { effort: 'high', ignoreArrows: true }, 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste.'],
          [{ kind: 'model', target: 'fable' }, { selected: 1, current: 4, ignoreArrows: true }, 'Claudes Modellwahl reagiert nicht auf die Pfeiltaste.'],
          [{ kind: 'effort', target: 'max' }, { effort: 'high', midConversation: true, confirmLevel: 'low' }, 'Claudes Rückfrage nennt eine andere Stufe.'],
        ];
        for (const [request, options, reason] of cases) {
          const stay = drive(request, fakeClaude({ ...options, escResult: 'stay' }));
          eq([stay.keys.filter(k => k === 'Escape').length, stay.keys[stay.keys.length - 1]], [1, 'Escape'], 'Esc ohne Wirkung: genau ein Esc, danach nichts – ' + reason);
          eq([stay.run.status, stay.run.reason], ['unknown', reason + ' Claudes Menü ist nach Esc noch offen; bitte im Terminal prüfen.'],
             'Menü bleibt offen – ' + reason);
          const silent = drive(request, fakeClaude({ ...options, escResult: 'silent' }));
          eq([silent.keys.filter(k => k === 'Escape').length, silent.run.status, silent.run.reason],
             [1, 'unknown', reason + ' Claude meldet keinen Abbruch; bitte im Terminal prüfen.'], 'Menü zu, aber ohne Abbruchzeile – ' + reason);
        }
        const timed = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', ignoreArrows: true, escResult: 'stay' }));
        eq(timed.elapsed >= 4150 && timed.elapsed < 4250, true, 'ungewiss erst applyMs nach dem Esc (' + timed.elapsed + ' ms)');
        """);

    [Fact]
    public void Vorschlagsliste_unter_den_Statuszeilen() => Check("""
        const below = (...list) => screen([...promptBox('/effort').slice(0, 3), ...list]);
        eq(readSuggestions(below('  ctx - | git: -', '  ⏸ manual mode on', '  ❯ /effort-plan    Plan', '    /effort         Effort'), 1), // Zeichen: Claude-Daten
           { selected: '/effort-plan' }, 'unter den Statuszeilen des Nutzers, fremd markiert');
        eq(readSuggestions(below('  ctx - | git: -', '', '    /effort         Effort'), 1), { selected: null }, 'unten ohne Markierung');
        eq(readSuggestions(below('  ctx - | git: -', '  ⏸ manual mode on'), 1), null, 'nur Statuszeilen: keine Liste'); // Zeichen: Claude-Daten
        eq(readSuggestions(screen(['  ❯ /effort         Effort', ...promptBox('/effort').slice(0, 3), '  ❯ /effort-plan    Plan']), 1),
           { selected: null }, 'oben und unten verschieden markiert: keine eindeutige Markierung');
        eq(readSuggestions(screen(['  ❯ /effort         Effort', ...promptBox('/effort').slice(0, 3), '', '  ❯ /effort         Effort']), 1),
           { selected: '/effort' }, 'oben und unten gleich markiert');
        const claude = fakeClaude({ listBelow: true, statusLines: ['  ctx - | git: -', '  ⏸ manual mode on'], commands: ['/effort-plan', '/effort'] }); // Zeichen: Claude-Daten
        const { keys, run } = drive({ kind: 'effort', target: 'low' }, claude);
        eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', ...Array(7).fill('Backspace')], 'Liste unter den Statuszeilen, fremd markiert: kein Enter');
        eq([run.status, run.reason, claude.state().input], ['aborted', 'Claudes Vorschlagsliste zeigt einen anderen Befehl.', ''], 'Grund');
        const own = drive({ kind: 'model', target: 'opus' },
          fakeClaude({ listBelow: true, statusLines: ['  ctx - | git: -'], commands: ['/model', '/model-review'] }));
        eq([own.keys.slice(6, 7), own.run.status], [['Enter'], 'done'], 'unter der Statuszeile, eigene markiert: weiter');
        """);

    [Fact]
    public void Enter_erst_wenn_Eingabezeile_und_Liste_zwei_Takte_gleich_sind() => Check("""
        const claude = fakeClaude();
        const first = startSwitch({ kind: 'effort', target: 'low' }, claude.screen(0), 0);
        for (const k of first.keys) claude.press(k.key, 0);
        const seen = stepSwitch(first.run, claude.screen(50), 50);
        eq(seen.keys, [], 'erster Takt mit dem Befehl: noch kein Enter');
        eq(stepSwitch(seen.run, claude.screen(80), 80).keys, [], 'gleiches Bild nach 30 ms: noch kein Enter');
        eq(stepSwitch(seen.run, claude.screen(100), 100).keys.map(k => k.key), ['Enter'], 'gleiches Bild im nächsten Takt: Enter');
        // Die Liste erscheint einen Takt nach dem Echo und markiert einen anderen Befehl.
        const late = fakeClaude({ commands: ['/effort-plan', '/effort'], listDelayMs: 100 });
        const { keys, run } = drive({ kind: 'effort', target: 'low' }, late);
        eq(keys, ['/', 'e', 'f', 'f', 'o', 'r', 't', ...Array(7).fill('Backspace')], 'kein Enter, sieben Rücktasten');
        eq([run.status, run.reason, late.state().input], ['aborted', 'Claudes Vorschlagsliste zeigt einen anderen Befehl.', ''], 'abgebrochen');
        const own = drive({ kind: 'effort', target: 'low' }, fakeClaude({ listDelayMs: 100 }));
        eq([own.keys.slice(7, 8), own.run.status], [['Enter'], 'done'], 'eigene Liste kommt spät: Enter, sobald das Bild steht');
        """);

    [Fact]
    public void Rückfrage_Text_im_Gespräch_bei_offenem_Regler_kein_Enter() => Check("""
        // Im Vollbildmodus bleibt Gesprächstext stehen. Steht dort „Change effort level?“ mit „❯ 1. Yes, switch to <ziel>“,
        // während der Regler noch offen ist (s ohne Wirkung), darf kein Enter hinausgehen: Enter im Regler speichert.
        const history = ['❯ Was fragt Claude?', '', '   Change effort level?', '   ❯ 1. Yes, switch to high'];
        for (const alternate of [false, true]) {
          const { keys, run } = drive({ kind: 'effort', target: 'high' }, fakeClaude({ effort: 'high', ignoreS: true, alternate, history }));
          eq(keys.slice(7), ['Enter', 's', 'Escape'], 'kein Enter nach s, Esc erst nach applyMs (alternate ' + alternate + ')');
          eq([run.status, run.reason], ['aborted', 'Claude hat die Auswahl nicht übernommen.'], 'Grund (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Rückfrage_Text_bei_nicht_mehr_erkanntem_Regler_mit_Fußzeile_kein_Enter() => Check("""
        // Nach s bleibt der Regler offen, wird aber nicht mehr erkannt (Kopfzeile fehlt); seine Fußzeile trägt „Esc to cancel“
        // und „s for this session only“. Steht im Gespräch die Rückfrage, darf kein Enter hinausgehen.
        const history = ['❯ Was fragt Claude?', '', '   Change effort level?', '   ❯ 1. Yes, switch to high'];
        const { keys, run } = drive({ kind: 'effort', target: 'high' },
          fakeClaude({ effort: 'high', ignoreS: true, headLostAfterS: true, alternate: true, history }));
        eq(keys.includes('Enter') && keys.indexOf('Enter') > 7, false, 'kein Enter nach s: ' + keys.join(','));
        eq(run.status === 'done', false, 'nicht erledigt');
        // Gegenprobe: ohne Fußzeile (Menü wirklich zu) geht Enter in der Rückfrage weiter.
        const ok = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true }));
        eq([ok.keys.slice(-2), ok.run.status], [['s', 'Enter'], 'done'], 'Gegenprobe');
        """);

    [Fact]
    public void Regler_ohne_Sitzungstaste() => Check("""
        eq([readEffortMenu(screen(effortMenu('high'))).sessionKey, readEffortMenu(screen(effortMenu('high', { footer: EFFORT_FOOTER_NO_S }))).sessionKey,
            readEffortMenu(screen(effortMenu('high').slice(0, -1))).sessionKey, readEffortMenu(S9b).sessionKey],
           [true, false, false, true], 'Fußzeile mit s, ohne s, ohne Fußzeile, Messung 2.1.309');
        for (const target of ['low', 'high']) {
          const { keys, run } = drive({ kind: 'effort', target }, fakeClaude({ effort: 'high', effortFooter: EFFORT_FOOTER_NO_S }));
          eq(keys.slice(7), ['Enter', 'Escape'], 'nach Enter sofort Esc, kein Pfeil, kein s (' + target + ')');
          eq([run.status, run.reason], ['aborted', 'Claudes Effort-Regler bietet „nur diese Sitzung“ nicht an.'], 'Grund (' + target + ')');
        }
        """);

    [Fact]
    public void Rückfrage_ohne_markiertes_Yes() => Check("""
        const claude = fakeClaude({ effort: 'high', midConversation: true, confirmNo: true });
        const { keys, run } = drive({ kind: 'effort', target: 'max' }, claude);
        eq(keys.slice(7), ['Enter', 'ArrowRight', 'ArrowRight', 's', 'Escape'], 'Esc statt Enter');
        eq([run.status, run.reason, claude.state().effort], ['aborted', 'In Claudes Rückfrage ist „Yes“ nicht markiert.', 'high'], 'Grund, Stufe unverändert');
        """);

    [Fact]
    public void Rückfrage_bleibt_nach_Enter_offen() => Check("""
        const { keys, run, elapsed } = drive({ kind: 'effort', target: 'max' },
          fakeClaude({ effort: 'high', midConversation: true, ignoreConfirmEnter: true }));
        eq(keys.slice(7), ['Enter', 'ArrowRight', 'ArrowRight', 's', 'Enter', 'Escape'], 'nach applyMs Esc, kein zweites Enter');
        eq([run.status, run.reason], ['aborted', 'Claudes Rückfrage blieb offen.'], 'Grund');
        eq(elapsed >= 3300, true, 'Esc erst applyMs nach dem Enter (' + elapsed + ' ms)');
        """);

    [Fact]
    public void s_ohne_Wirkung_dann_Esc() => Check("""
        const effort = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'high', ignoreS: true }));
        eq([effort.keys.slice(-2), effort.run.status, effort.run.reason],
           [['s', 'Escape'], 'aborted', 'Claude hat die Auswahl nicht übernommen.'], 'Regler');
        eq(effort.elapsed >= 3250, true, 'Esc erst applyMs nach s (' + effort.elapsed + ' ms)');
        const model = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 3, current: 4, ignoreS: true }));
        eq([model.keys.slice(6), model.run.status, model.run.reason],
           [['Enter', 's', 'Escape'], 'aborted', 'Claude hat die Auswahl nicht übernommen.'], 'Modellwahl');
        """);

    [Fact]
    public void Zeitgrenze_nach_s_und_in_der_Rückfrage() => Check("""
        const apply = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'high', ignoreS: true }), { spentMs: 13000 });
        eq([apply.keys.slice(-2), apply.run.status, apply.run.reason], [['s', 'Escape'], 'aborted', 'Zeitgrenze überschritten.'], 'nach s');
        eq(apply.elapsed >= 2000 && apply.elapsed < 2100, true, 'nach s: 15 s ab Start (13 s + ' + apply.elapsed + ' ms)');
        const ask = drive({ kind: 'effort', target: 'max' },
          fakeClaude({ effort: 'high', midConversation: true, ignoreConfirmEnter: true }), { spentMs: 13000 });
        eq([ask.keys.slice(-3), ask.run.status, ask.run.reason], [['s', 'Enter', 'Escape'], 'aborted', 'Zeitgrenze überschritten.'], 'in der Rückfrage');
        eq(ask.elapsed >= 2000 && ask.elapsed < 2100, true, 'Rückfrage: 15 s ab Start (13 s + ' + ask.elapsed + ' ms)');
        """);

    // ---- Esc nur ins eigene Menü, keine Taste bei fremdem Dialog ----

    [Fact]
    public void Freigabedialog_aus_Lauf_S_ist_fremd() => Check("""
        eq([foreignDialog(S10b), offersEsc(S10b), readPrompt(S10b).found], [true, true, false], 'S10b: fremd, „Esc to cancel“, keine Eingabezeile');
        eq([readEffortMenu(S10b), readModelMenu(S10b), readEffortConfirm(S10b)], [null, null, null], 'S10b: kein eigenes Menü');
        eq(Object.keys(REAL).filter(k => k !== 'S10b').filter(k => foreignDialog(REAL[k])), [], 'Messung 2.1.309: Regler, Modellwahl, Rückfrage, Box nicht fremd');
        const over = screen([...PERMISSION, ...effortMenu('high')]), under = screen([...effortMenu('high'), ...PERMISSION]);
        eq([readEffortMenu(over) !== null, foreignDialog(over), readEffortMenu(under) !== null, foreignDialog(under)], [true, true, true, true],
           'Regler erkannt und zugleich fremder Dialog darüber bzw. darunter');
        eq(foreignDialog(screen(['   ←/→ to adjust · Enter to confirm · Esc to cancel'])), true, 'Fußzeile ohne Menü und ohne „nur diese Sitzung“: fremd');
        eq(foreignDialog(screen(['  Esc to cancel', '  s for this session only'])), true, '„nur diese Sitzung“ muss in derselben Zeile stehen');
        eq([foreignDialog(screen(effortMenu('high', { footer: EFFORT_FOOTER_NO_S }))),
            foreignDialog(screen(modelMenu({ footer: '   Enter to confirm · Esc to cancel' })))], [false, false],
           'Fußzeile eines erkannten Reglers bzw. einer erkannten Modellwahl ohne „nur diese Sitzung“ gehört zum eigenen Menü');
        const footless = screen([...effortMenu('high').slice(0, -1), ...PERMISSION]);
        eq([readEffortMenu(footless).sessionKey, foreignDialog(footless)], [false, true],
           'Regler ohne Fußzeile, Dialog darunter: dessen „Esc to cancel“ gilt nicht als Fußzeile des Reglers (eine Linie beendet die Suche)');
        eq(foreignDialog(screen(['✻ Thinking… (esc to interrupt)', ...promptBox('')])), false, '„esc to interrupt“ ist kein Dialog'); // Zeichen: Claude-Daten
        """);

    [Fact]
    public void Freigabedialog_statt_Menü_keine_Taste() => Check("""
        for (const alternate of [false, true]) {
          const effort = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', alternate, permission: { on: 'Enter', place: 'instead' } }));
          eq([effort.keys.slice(7), effort.run.status, effort.run.reason],
             [['Enter'], 'unknown', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'Regler: keine Taste in den Dialog (alternate ' + alternate + ')');
          eq(effort.elapsed < 300, true, 'Ende im nächsten Takt, nicht erst nach menuMs (' + effort.elapsed + ' ms)');
          const model = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, alternate, permission: { on: 'Enter', place: 'instead' } }));
          eq([model.keys.slice(6), model.run.status], [['Enter'], 'unknown'], 'Modellwahl (alternate ' + alternate + ')');
        }
        const replayed = drive({ kind: 'effort', target: 'high' }, replay('S4b', [['S4b', '/ e f f o r t', 'S5a'], ['S5a', 'Enter', 'S10b']]));
        eq([replayed.keys.join(' '), replayed.run.status, replayed.run.reason],
           ['/ e f f o r t Enter', 'unknown', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'nachgespielt: S5a → S10b');
        """);

    [Fact]
    public void Freigabedialog_über_oder_unter_offenem_Regler_keine_Taste() => Check("""
        for (const place of ['above', 'below']) {
          for (const alternate of [false, true]) {
            const opened = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', alternate, permission: { on: 'Enter', place } }));
            eq([opened.keys.slice(7), opened.run.status, opened.run.reason],
               [['Enter'], 'unknown', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'mit dem Regler: kein Pfeil (' + place + ', ' + alternate + ')');
            const moving = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', alternate, permission: { on: 'ArrowRight', place } }));
            eq([moving.keys.slice(7), moving.run.status], [['Enter', 'ArrowRight'], 'unknown'], 'nach dem ersten Pfeil: kein zweiter, kein Esc (' + place + ', ' + alternate + ')');
            const stuck = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', alternate, ignoreArrows: true, permission: { on: 'ArrowRight', place, delayMs: 900 } }));
            eq([stuck.keys.slice(7), stuck.run.status], [['Enter', 'ArrowRight'], 'unknown'], 'Pfeil ohne Wirkung, Dialog vor stepMs: kein Esc (' + place + ', ' + alternate + ')');
          }
          const model = drive({ kind: 'model', target: 'fable' }, fakeClaude({ selected: 1, current: 4, permission: { on: 'ArrowDown', place } }));
          eq([model.keys.slice(6), model.run.status], [['Enter', 'ArrowDown'], 'unknown'], 'Modellwahl (' + place + ')');
          const ask = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, permission: { on: 's', place } }));
          eq([ask.keys.slice(-1), ask.run.status], [['s'], 'unknown'], 'Rückfrage mit Dialog: kein Enter (' + place + ')');
        }
        """);

    [Fact]
    public void Esc_nur_ins_eigene_Menü() => Check("""
        // Regler ohne erkennbaren Marker, aber mit eigener Fußzeile („Esc to cancel“ und „s for this session only“): Esc.
        const footer = drive({ kind: 'effort', target: 'low' }, fakeClaude({ markers: 0 }));
        eq([footer.keys.slice(7), footer.run.status, footer.run.reason], [['Enter', 'Escape'], 'aborted', 'Claudes Effort-Regler nicht erkannt; Esc gesendet.'],
           'eigene Fußzeile: Esc, dann Claudes Abbruchzeile');
        // Gegenprobe: ohne erkannten Regler ist eine Fußzeile ohne „nur diese Sitzung“ fremd – kein Esc.
        const plain = drive({ kind: 'effort', target: 'low' }, fakeClaude({ markers: 0, effortFooter: EFFORT_FOOTER_NO_S }));
        eq([plain.keys.slice(7), plain.run.status], [['Enter'], 'unknown'], 'Fußzeile ohne „nur diese Sitzung“: keine Taste');
        // Nach dem eigenen Esc erscheint ein fremder Dialog: keine Taste, sofort ungewiss.
        const after = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', ignoreArrows: true, escResult: 'stay', permission: { on: 'Escape', place: 'below' } }));
        eq([after.keys.slice(7), after.run.status, after.run.reason],
           [['Enter', 'ArrowRight', 'Escape'], 'unknown', 'Claudes Effort-Regler reagiert nicht auf die Pfeiltaste. Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'],
           'Dialog nach dem eigenen Esc');
        eq(after.elapsed < 1400, true, 'ohne applyMs abzuwarten (' + after.elapsed + ' ms)');
        """);

    [Fact]
    public void Esc_to_cancel_im_Gespräch_sperrt_den_Start() => Check("""
        // Fehlalarm, aber sicher: Zitiert das Gespräch „Esc to cancel“ ohne „nur diese Sitzung“, geht keine Taste hinaus.
        for (const alternate of [false, true]) {
          const { keys, run } = drive({ kind: 'effort', target: 'low' }, fakeClaude({ alternate, history: ['● Im Dialog steht: Esc to cancel · Tab to amend'] }));
          eq([keys, run.status, run.reason], [[], 'aborted', 'Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'], 'kein Tippen (alternate ' + alternate + ')');
        }
        eq(startSwitch({ kind: 'model', target: 'opus' }, S10b, 0).keys, [], 'S10b beim Start: keine Taste');
        """);

    // ---- Claude ist mitten in der Folge nicht mehr bereit (Messung 2.1.309: /effort und /model lösen kein
    // Hook-Ereignis aus, ready false heißt also Freigabe, Frage oder Arbeit) ----

    [Fact]
    public void Nicht_mehr_bereit_beendet_ohne_Taste() => Check("""
        const go = startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('')), 0).run;
        const ready = { hooks: 'ok', ready: true, notReady: null };
        eq(stopIfNotReady(go, ready), { run: go, keys: [] }, 'bereit: Folge läuft weiter');
        const held = stopIfNotReady(go, { ...ready, ready: false, notReady: 'permission' });
        eq([held.run.status, held.run.reason, held.run.phase, held.keys], ['unknown', 'Freigabe offen; bitte im Terminal prüfen.', 'end', []],
           'Grund des Trackers');
        eq(stopIfNotReady(go, { ...ready, ready: false, notReady: 'working' }).run.reason, 'Claude arbeitet; bitte im Terminal prüfen.',
           'Code working');
        eq(stopIfNotReady(go, { ...ready, ready: false, notReady: 'zukunft' }).run.reason,
           'Claude wartet auf eine Freigabe oder arbeitet; bitte im Terminal prüfen.', 'unbekannter Code: bisheriger Satz');
        eq(stopIfNotReady(go, { ...ready, ready: false, notReady: '  ' }).run.reason,
           'Claude wartet auf eine Freigabe oder arbeitet; bitte im Terminal prüfen.', 'ohne Grund');
        eq([stopIfNotReady(go, null).run.status, stopIfNotReady(go, { hooks: 'ok' }).run.status], ['unknown', 'unknown'], 'ohne Zustand bzw. ohne ready');
        eq(stopIfNotReady(held.run, { ...ready, ready: false }), { run: held.run, keys: [] }, 'beendete Folge bleibt, wie sie ist');
        eq(stepSwitch(held.run, screen(promptBox('/effort')), 50).keys, [], 'danach keine Taste');
        """);

    // ---- Rückfrage beim Modellwechsel (Claude Code 2.1.310) ----

    [Fact]
    public void Rückfrage_beim_Modellwechsel_wird_erkannt() => Check("""
        eq(readModelConfirm(M5), { name: 'Sonnet 5.5', yesSelected: true, cache: true }, 'Abzug 2.1.310, 131 Spalten');
        eq(readModelConfirm(N1), { name: 'Opus 5.5 (default)', yesSelected: true, cache: true }, 'Abzug 2.1.310, 84 Spalten, Hinweis umbrochen');
        eq(readModelConfirm(screen(modelConfirm('Sonnet 5.5', { yes: false }))).yesSelected, false, '„No“ markiert');
        eq(readModelConfirm(screen(modelConfirm('Haiku 5.5', { oneLine: true }))), { name: 'Haiku 5.5', yesSelected: true, cache: true },
           'beide Optionen in einer Zeile');
        eq(readModelConfirm(screen(modelConfirm('Sonnet 5.5', { hook: true }))).cache, false, 'Rückfrage eines PreModelSwitch-Hooks');
        eq([M1, M3, M4, M6, S9c].map(readModelConfirm), [null, null, null, null, null], 'keine Modell-Rückfrage');
        eq([readEffortConfirm(M5), readEffortConfirm(N1)], [null, null], 'die Effort-Rückfrage ist eine andere');
        eq([offersEsc(M5), foreignDialog(M5), readPrompt(M5).found, readModelMenu(M5)], [false, false, false, null],
           'ohne Fußzeile, nicht fremd, ersetzt die Box');
        eq(matchesFamily('Opus 5.5 (default)', 'opus'), true, 'Name mit „(default)“ gehört zur Familie');
        """);

    [Fact]
    public void Modellwechsel_mitten_im_Gespräch_bestätigt_die_Rückfrage() => Check("""
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, midConversation: true, alternate });
          const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq(keys, ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 'ArrowUp', 's', 'Enter'], 'Pfeil, s, Enter in der Rückfrage (alternate ' + alternate + ')');
          eq([run.status, run.resultValue, claude.state().model, claude.state().mode], ['done', 'Sonnet 5.5', 'Sonnet 5.5', 'prompt'],
             'gewechselt (alternate ' + alternate + ')');
        }
        // Ziel Standard: Claude nennt das Standardmodell („Opus 5.5 (default)“), die Erfolgsregel nimmt jeden Namen.
        const standard = drive({ kind: 'model', target: 'default' }, fakeClaude({ current: 5, midConversation: true, confirmName: 'Default (recommended)' }));
        eq([standard.keys.slice(-2), standard.run.status], [['s', 'Enter'], 'done'], 'Standard');
        """);

    [Fact]
    public void Modellwechsel_nachgespielt_aus_der_Messung_2_1_310() => Check("""
        const steps = [['M1', '/ m o d e l', 'M2'], ['M2', 'Enter', 'M3'], ['M3', 'ArrowUp', 'M4'], ['M4', 's', 'M5'], ['M5', 'Enter', 'M6']];
        const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, replay('M1', steps));
        eq([keys.join(' '), run.status, run.resultValue], ['/ m o d e l Enter ArrowUp s Enter', 'done', 'Sonnet 5.5'], 'M1 → M6 mit Rückfrage');
        // Bleibt die Rückfrage nach s stehen, geht genau ein Enter hinaus, und nach applyMs Esc (zurück in die Modellwahl).
        const stuck = drive({ kind: 'model', target: 'sonnet' }, replay('M1', steps.slice(0, 4)));
        eq([stuck.keys.slice(-3), stuck.run.status], [['s', 'Enter', 'Escape'], 'unknown'], 'Rückfrage bleibt: ein Enter, dann Esc');
        """);

    [Fact]
    public void Schmales_Terminal_Rückfrage_mit_umbrochenem_Hinweis() => Check("""
        const apply = target => ({ ...startSwitch({ kind: 'model', target }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 });
        eq(stepSwitch(apply('default'), N1, 100).keys.map(k => k.key), ['Enter'], 'N1, Ziel Standard: Enter');
        eq(stepSwitch(apply('default'), N1, 100).run.phase, 'confirm', 'danach wartet die Folge auf das Ergebnis');
        eq(stepSwitch(apply('sonnet'), N1, 100).keys.map(k => k.key), ['Escape'], 'N1, Ziel Sonnet: Esc statt Enter');
        const wrapped = drive({ kind: 'model', target: 'fable' }, fakeClaude({ current: 5, midConversation: true, confirmWrap: true }));
        eq([wrapped.keys.slice(-2), wrapped.run.status, wrapped.run.resultValue], [['s', 'Enter'], 'done', 'Fable 5.1'], 'umbrochener Hinweis');
        """);

    [Fact]
    public void Rückfrage_mit_anderem_Modell_oder_No_kein_Enter() => Check("""
        const other = fakeClaude({ current: 5, midConversation: true, confirmName: 'Opus 5.5' });
        const a = drive({ kind: 'model', target: 'sonnet' }, other);
        eq(a.keys.slice(7), ['ArrowUp', 's', 'Escape', 'Escape'], 'Esc in die Rückfrage, zurück in der Modellwahl ein zweites Esc');
        eq([a.run.status, a.run.reason, other.state().model, other.state().mode],
           ['aborted', 'Claudes Rückfrage nennt ein anderes Modell.', 'Haiku 5.5', 'prompt'], 'abgebrochen, Modell unverändert, Menü zu');
        const no = fakeClaude({ current: 5, midConversation: true, confirmNo: true });
        const b = drive({ kind: 'model', target: 'sonnet' }, no);
        eq(b.keys.slice(7), ['ArrowUp', 's', 'Escape', 'Escape'], '„No“ markiert: Esc statt Enter');
        eq([b.run.status, b.run.reason, no.state().model], ['aborted', 'In Claudes Rückfrage ist „Yes“ nicht markiert.', 'Haiku 5.5'], 'Grund');
        // Esc ohne Wirkung: nur ein Esc, danach keine Taste, ungewiss.
        const stay = drive({ kind: 'model', target: 'sonnet' }, fakeClaude({ current: 5, midConversation: true, confirmNo: true, escResult: 'stay' }));
        eq([stay.keys.slice(-2), stay.run.status, stay.run.reason],
           [['s', 'Escape'], 'unknown', 'In Claudes Rückfrage ist „Yes“ nicht markiert. Claudes Menü ist nach Esc noch offen; bitte im Terminal prüfen.'],
           'Rückfrage bleibt nach Esc: kein zweites Esc');
        """);

    [Fact]
    public void Rückfrage_bleibt_nach_Enter_offen_beim_Modell() => Check("""
        const claude = fakeClaude({ current: 5, midConversation: true, ignoreConfirmEnter: true });
        const { keys, run, elapsed } = drive({ kind: 'model', target: 'sonnet' }, claude);
        eq(keys.slice(7), ['ArrowUp', 's', 'Enter', 'Escape', 'Escape'], 'nach applyMs Esc, zurück in der Modellwahl Esc, kein zweites Enter');
        eq([run.status, run.reason, claude.state().model], ['aborted', 'Claudes Rückfrage blieb offen.', 'Haiku 5.5'], 'Grund');
        eq(elapsed >= 3000, true, 'Esc erst applyMs nach dem Enter (' + elapsed + ' ms)');
        """);

    [Fact]
    public void Rückfrage_eines_Hooks_ohne_Taste() => Check("""
        const claude = fakeClaude({ current: 5, midConversation: true, confirmHook: true });
        const { keys, run, elapsed } = drive({ kind: 'model', target: 'sonnet' }, claude);
        eq(keys.slice(-1), ['s'], 'nach s keine Taste');
        eq([run.status, run.reason, claude.state().mode],
           ['unknown', 'Claudes Rückfrage stammt nicht vom Prompt-Cache (etwa von einem Hook); bitte im Terminal entscheiden.', 'modelConfirm'],
           'Rückfrage bleibt dem Nutzer');
        eq(elapsed < 300, true, 'sofort, nicht erst nach applyMs (' + elapsed + ' ms)');
        """);

    [Fact]
    public void Rückfrage_beim_Modell_nur_ohne_offenes_Menü() => Check("""
        // Im Vollbildmodus kann der Text der Rückfrage im Gespräch stehen, während die Modellwahl offen bleibt (s ohne
        // Wirkung): kein Enter, nach applyMs Esc in die Modellwahl.
        const history = ['❯ Was fragt Claude?', '', '   Switch model?', '   Your next response will be slower and use more tokens',
          '   ❯ 1. Yes, switch to Sonnet 5.5'];
        for (const alternate of [false, true]) {
          const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, fakeClaude({ current: 5, ignoreS: true, alternate, history }));
          eq(keys.slice(7), ['ArrowUp', 's', 'Escape'], 'kein Enter nach s (alternate ' + alternate + ')');
          eq([run.status, run.reason], ['aborted', 'Claude hat die Auswahl nicht übernommen.'], 'Grund (alternate ' + alternate + ')');
        }
        // Nur die Fußzeile der Modellwahl ist noch zu sehen (Menü nicht mehr erkannt): auch dann kein Enter. Die Rückfrage
        // steht an Claudes Stelle (unter der Kante, ohne Box darunter), nur die Fußzeile sperrt.
        const run = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        const footerOnly = screen([EDGE, '   Switch model?', '   Your next response will be slower and use more tokens', '   ❯ 1. Yes, switch to Sonnet 5.5',
          '', '   Enter to set as default · s to use this session only · Esc to cancel']);
        eq(readModelConfirm(footerOnly) !== null, true, 'Rückfrage erkannt');
        eq(stepSwitch(run, footerOnly, 100).keys, [], 'Fußzeile „Esc to cancel“ + „s to use this session only“ sperrt Enter');
        """);

    [Fact]
    public void Abbruchzeilen_von_2_1_310() => Check("""
        // 2.1.310: „Kept effort level as <Stufe>“ (getippte Form /effort <stufe> nach Abbruch der Rückfrage) gilt wie
        // „Cancelled“ bzw. „Kept model as …“ als Abbruchzeile.
        eq(readResultLine(screen(['  ⎿  Kept effort level as high', ...promptBox()]), 1), { type: 'kept', value: null, row: 0 }, 'Kept effort level as');
        eq(readResultLine(screen(['  ⎿  Cancelled', '  ⎿  Kept effort level as xhigh', ...promptBox()]), 2).type, 'kept', 'die unterste gilt');
        const escaped = { ...startSwitch({ kind: 'effort', target: 'max' }, screen(promptBox('')), 0).run, phase: 'escaped', phaseAt: 0,
          reason: 'Claudes Rückfrage nennt eine andere Stufe.' };
        const end = stepSwitch(escaped, screen(['❯ /effort', '  ⎿  Kept effort level as high', ...promptBox()]), 100);
        eq([end.run.status, end.run.reason, end.keys], ['aborted', 'Claudes Rückfrage nennt eine andere Stufe.', []], 'nach eigenem Esc: abgebrochen');
        // Programmtext 2.1.310: Esc in der Effort-Rückfrage führt zurück in den Regler; ein zweites Esc schließt ihn.
        const back = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, confirmLevel: 'low', confirmEscBack: true }));
        eq([back.keys.slice(-3), back.run.status, back.run.reason], [['s', 'Escape', 'Escape'], 'aborted', 'Claudes Rückfrage nennt eine andere Stufe.'],
           'zurück im Regler: zweites Esc, dann „Cancelled“');
        // Ein zweites Esc nur nach einem Esc in die Rückfrage: Esc im Regler ohne Wirkung bleibt bei einem Esc.
        const once = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', ignoreArrows: true, escResult: 'stay' }));
        eq(once.keys.filter(k => k === 'Escape').length, 1, 'Esc im Regler: kein zweites Esc');
        """);

    // ---- Rückfrage nur an Claudes Stelle, Untertitel, unbekannte Abschlusszeile, zweites Esc ----

    [Fact]
    public void Rückfrage_gilt_nur_direkt_unter_der_Kante_und_ohne_Box_darunter() => Check("""
        // Claude zeichnet die Rückfrage als Rahmen: Kopf direkt unter der Kante „▔…“ ab Spalte 0 (Abzüge M5, N1, S9c), die
        // Eingabebox ist dann weg. Ein Zitat im Gesprächstext steht eingerückt und über der Box.
        const asked = { name: 'Sonnet 5.5', yesSelected: true, cache: true };
        eq(readModelConfirm(screen(['● ok', ...modelConfirm('Sonnet 5.5')])), asked, 'Kante direkt über dem Kopf');
        eq(readModelConfirm(screen([EDGE, '', ...modelConfirm('Sonnet 5.5').slice(1)])), asked, 'Leerzeile zwischen Kante und Kopf');
        eq(readModelConfirm(screen(['▔'.repeat(60) + ' ◉ xhigh · /effort ▔', ...modelConfirm('Sonnet 5.5').slice(1)])), asked,
           'Kante mit Text darin (so trägt sie der Regler in 2.1.310)');
        eq(readModelConfirm(screen(['  ' + '▔'.repeat(40), ...modelConfirm('Sonnet 5.5').slice(1)])), null, 'eingerückte Kante: Zitat');
        eq(readModelConfirm(screen(['● ok', ...modelConfirm('Sonnet 5.5').slice(1)])), null, 'ohne Kante');
        eq(readModelConfirm(screen(quoteModel('Sonnet 5.5'))), null, 'Zitat ohne Kante');
        eq(readModelConfirm(screen([...quoteModel('Sonnet 5.5'), ...promptBox()])), null, 'Zitat über der Box');
        eq(readModelConfirm(screen([...QUOTE_MODEL_EDGE, ...promptBox()])), null, 'Zitat mit Kante ab Spalte 0, aber Box darunter');
        eq(readModelConfirm(screen([...quoteModel('Opus 5.5'), ...modelConfirm('Sonnet 5.5')])), asked, 'Zitat und echte Rückfrage: nur die echte');
        eq(readEffortConfirm(screen(['● ok', ...confirm('high')])), { level: 'high', yesSelected: true }, 'Effort: Kante direkt über dem Kopf');
        eq(readEffortConfirm(screen([...quoteEffort('high'), ...promptBox()])), null, 'Effort: Zitat über der Box');
        eq(readEffortConfirm(screen([EDGE, '   Change effort level?', '   ❯ 1. Yes, switch to high', ...promptBox()])), null,
           'Effort: Kante ab Spalte 0, aber Box darunter');
        eq(readEffortConfirm(screen([...quoteEffort('low'), ...confirm('high')])), { level: 'high', yesSelected: true }, 'Effort: nur die echte');
        eq([readModelConfirm(M5).name, readModelConfirm(N1).name, readEffortConfirm(S9c).level], ['Sonnet 5.5', 'Opus 5.5 (default)', 'xhigh'],
           'Abzüge 2.1.310 und 2.1.309');
        """);

    [Fact]
    public void Zitierte_Rückfrage_im_Gespräch_löst_keine_Taste_aus() => Check("""
        // Claude fragt nicht nach (Cache kalt, nach /clear, zweiter Wechsel ohne neue Ausgabe), im Gespräch steht aber ein
        // Zitat der Rückfrage: kein Enter, kein Esc, der Wechsel ist gelungen.
        const unmarked = quoteModel('Sonnet 5.5').map(l => l.replace('❯', ' '));
        const quotes = [['Zitat', quoteModel('Sonnet 5.5')], ['Zitat ohne ❯', unmarked], ['Zitat mit Kante', QUOTE_MODEL_EDGE]];
        for (const [label, history] of quotes) {
          for (const alternate of [false, true]) {
            const claude = fakeClaude({ current: 5, history, alternate });
            const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, claude);
            eq(keys.slice(6), ['Enter', 'ArrowUp', 's'], 'nach s keine Taste (' + label + ', alternate ' + alternate + ')');
            eq([run.status, run.resultValue, claude.state().model], ['done', 'Sonnet 5.5', 'Sonnet 5.5'], 'erfolgreich (' + label + ', alternate ' + alternate + ')');
          }
        }
        // Ziel Standard: zu ihm passte jeder Name im Zitat.
        const standard = drive({ kind: 'model', target: 'default' }, fakeClaude({ current: 5, history: quoteModel('Haiku 5.5') }));
        eq([standard.keys.slice(-1), standard.run.status], [['s'], 'done'], 'Standard');
        """);

    [Fact]
    public void Effort_Wechsel_mit_zitierter_Rückfrage_im_Gespräch() => Check("""
        const histories = [['Modell-Rückfrage', quoteModel('Sonnet 5.5')], ['Effort-Rückfrage mit dem Ziel', quoteEffort('low')],
          ['beide, andere Stufe', [...quoteModel('Opus 5.5'), '', ...quoteEffort('medium')]]];
        for (const [label, history] of histories) {
          for (const alternate of [false, true]) {
            const { keys, run } = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'high', history, alternate }));
            eq(keys.slice(7), ['Enter', 'ArrowLeft', 'ArrowLeft', 's'], 'nach s keine Taste (' + label + ', alternate ' + alternate + ')');
            eq([run.status, run.resultValue], ['done', 'low'], 'erfolgreich (' + label + ', alternate ' + alternate + ')');
          }
        }
        """);

    [Fact]
    public void Zitierte_und_echte_Rückfrage_nur_die_echte_zählt() => Check("""
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, midConversation: true, history: quoteModel('Opus 5.5'), alternate });
          const model = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([model.keys.slice(7), model.run.status, model.run.resultValue, claude.state().model],
             [['ArrowUp', 's', 'Enter'], 'done', 'Sonnet 5.5', 'Sonnet 5.5'], 'Modell: Enter in der echten Rückfrage (alternate ' + alternate + ')');
          const effort = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, history: quoteEffort('low'), alternate }));
          eq([effort.keys.slice(-2), effort.run.status, effort.run.resultValue], [['s', 'Enter'], 'done', 'max'],
             'Effort: Enter in der echten Rückfrage (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Untertitel_der_Rückfrage_an_fester_Stelle() => Check("""
        // Der Untertitel steht direkt unter dem Kopf: „Your next response …“ (Prompt-Cache) oder „A PreModelSwitch hook
        // asked you to confirm“ (Hook, Programmtext 2.1.310); der Grund des Hooks steht im Körper, gekürzt auf 7 Zeilen.
        const cacheText = ['   Your next response will be slower – so steht es im Grund des Hooks.'];
        eq(readModelConfirm(screen(modelConfirm('Sonnet 5.5', { hook: true, reason: cacheText }))), { name: 'Sonnet 5.5', yesSelected: true, cache: false },
           'Grund des Hooks mit dem Text des Caches bleibt die Rückfrage eines Hooks');
        const long = Array.from({ length: 7 }, (_, i) => '   Grund des Hooks, Zeile ' + (i + 1));
        eq(readModelConfirm(screen(modelConfirm('Sonnet 5.5', { hook: true, reason: long }))), { name: 'Sonnet 5.5', yesSelected: true, cache: false },
           'langer Grund: „Yes“ 11 Zeilen unter dem Kopf');
        eq(readModelConfirm(screen([EDGE, '   Switch model?', '   A PreModelSwitch hook asked you to confirm', '', ...long])),
           { name: null, yesSelected: false, cache: false }, 'Hook, Optionen nicht zu sehen: trotzdem die Rückfrage eines Hooks');
        const wrapped = [EDGE, '   Switch model?', '   Your next response will be', '   slower and use more tokens', '',
          '   This conversation is cached for the current model.', '', '   ❯ 1. Yes, switch to Sonnet 5.5', '     2. No, go back'];
        eq(readModelConfirm(screen(wrapped)).cache, true, 'Untertitel des Caches umbrochen (schmales Terminal)');
        const claude = fakeClaude({ current: 5, midConversation: true, confirmHook: true, confirmReason: long });
        const { keys, run, elapsed } = drive({ kind: 'model', target: 'sonnet' }, claude);
        eq([keys.slice(-1), run.status, run.reason, claude.state().mode],
           [['s'], 'unknown', 'Claudes Rückfrage stammt nicht vom Prompt-Cache (etwa von einem Hook); bitte im Terminal entscheiden.', 'modelConfirm'],
           'langer Grund des Hooks: keine Taste');
        eq(elapsed < 300, true, 'sofort, nicht erst nach applyMs (' + elapsed + ' ms)');
        """);

    [Fact]
    public void Unbekannte_Abschlusszeile_unter_alter_Erfolgszeile_ist_ungewiss() => Check("""
        // Claudes Abschlusszeilen beginnen mit „⎿“; die unterste entscheidet. Eine unbekannte („The model changed while you
        // were confirming; pick again“, „Model switch cancelled“, Programmtext 2.1.310) macht eine ältere Erfolgszeile
        // nicht zum Erfolg.
        const changed = screen(['❯ /model', '  ⎿  Set model to Sonnet 5.5 for this session only', '', '❯ /model',
          '  ⎿  The model changed while you were confirming; pick again', ...promptBox()]);
        eq(readResultLine(changed, 5), { type: 'other', value: null, row: 4 }, 'unbekannte Abschlusszeile unter der alten Erfolgszeile');
        eq(readResultLine(screen(['  ⎿  Set effort level to xhigh (this session only): Deeper reasoning than high, just',
          '     below maximum (on supported models)', ...promptBox()]), 2), { type: 'effort', value: 'xhigh', row: 0 }, 'umbrochene Fortsetzung zählt nicht');
        eq(readResultLine(S8b, 34), { type: 'kept', value: null, row: 16 }, 'Gesprächstext ohne „⎿“ zählt nicht');
        const history = ['❯ /model', '  ⎿  Set model to Sonnet 5.5 for this session only', '', '❯ Sag nur ok.', '', '● ok'];
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, midConversation: true, confirmChanged: true, history, alternate });
          const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([keys.slice(-2), run.status, run.reason, claude.state().model],
             [['s', 'Enter'], 'unknown', 'Claude hat die Änderung nicht bestätigt; bitte im Terminal prüfen.', 'Haiku 5.5'],
             '„pick again“ ist kein Erfolg (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Höchstens_ein_zweites_Esc_und_nur_ins_erkannte_Menü() => Check("""
        // Esc in der Rückfrage führt zurück ins Menü, Esc dort wirkt nicht: genau zwei Esc, danach keine Taste.
        const model = drive({ kind: 'model', target: 'sonnet' }, fakeClaude({ current: 5, midConversation: true, confirmNo: true, menuEscResult: 'stay' }));
        eq([model.keys.slice(7), model.run.status, model.run.reason],
           [['ArrowUp', 's', 'Escape', 'Escape'], 'unknown',
            'In Claudes Rückfrage ist „Yes“ nicht markiert. Claudes Menü ist nach Esc noch offen; bitte im Terminal prüfen.'], 'Modellwahl');
        const effort = drive({ kind: 'effort', target: 'max' },
          fakeClaude({ effort: 'high', midConversation: true, confirmLevel: 'low', confirmEscBack: true, menuEscResult: 'stay' }));
        eq([effort.keys.slice(-3), effort.keys.filter(k => k === 'Escape').length, effort.run.status], [['s', 'Escape', 'Escape'], 2, 'unknown'], 'Regler');
        // Nach dem ersten Esc stehen Modellwahl und Rückfrage zugleich da: kein zweites Esc.
        const escaped = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'escaped', phaseAt: 0,
          reason: 'In Claudes Rückfrage ist „Yes“ nicht markiert.', escInto: 'confirm', escAgain: false };
        eq(stepSwitch(escaped, screen([...modelMenu(), ...modelConfirm('Sonnet 5.5')]), 100).keys, [], 'Modellwahl und Rückfrage: kein zweites Esc');
        eq(stepSwitch(escaped, screen(modelMenu()), 100).keys.map(k => k.key), ['Escape'], 'nur die Modellwahl: zweites Esc');
        eq(stepSwitch({ ...escaped, escAgain: true }, screen(modelMenu()), 100).keys, [], 'nach dem zweiten Esc kein drittes');
        eq(stepSwitch({ ...escaped, escInto: 'menu' }, screen(modelMenu()), 100).keys, [], 'erstes Esc ging ins Menü: kein zweites');
        // Nach dem ersten Esc erscheint ein fremder Dialog über der Modellwahl: keine Taste, sofort ungewiss.
        const foreign = drive({ kind: 'model', target: 'sonnet' },
          fakeClaude({ current: 5, midConversation: true, confirmNo: true, permission: { on: 'Escape', place: 'above' } }));
        eq([foreign.keys.slice(7), foreign.run.status, foreign.run.reason],
           [['ArrowUp', 's', 'Escape'], 'unknown', 'In Claudes Rückfrage ist „Yes“ nicht markiert. Claude zeigt einen anderen Dialog; bitte im Terminal prüfen.'],
           'fremder Dialog nach dem ersten Esc');
        """);

    [Fact]
    public void Zeitgrenze_in_der_Rückfrage_eines_Hooks_hingenommen() => Check("""
        // Bewusst hingenommen (Spezifikation 9.26): Ist die Zeitgrenze schon überschritten, wenn nach s die Rückfrage eines
        // Hooks dasteht, geht Esc hinein („No, go back“, zurück in die Modellwahl) – kein Wechsel, nichts gespeichert.
        const apply = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 14000 };
        const hook = screen(modelConfirm('Sonnet 5.5', { hook: true }));
        const late = stepSwitch(apply, hook, SWITCH_TIMEOUTS.totalMs);
        eq([late.keys.map(k => k.key), late.run.reason, late.run.escInto], [['Escape'], 'Zeitgrenze überschritten.', 'confirm'], 'nach der Zeitgrenze: Esc');
        const early = stepSwitch(apply, hook, 14100);
        eq([early.keys, early.run.status], [[], 'unknown'], 'vor der Zeitgrenze: keine Taste');
        """);

    // ---- Rückfrage mit Fußzeile (Claude Code 2.1.335) ----

    [Fact]
    public void Rückfrage_mit_Fußzeile_von_2_1_335_ist_kein_fremder_Dialog() => Check("""
        // Abzug des Leads am 2026-12-03 (Claude Code 2.1.335, Haiku → Sonnet mitten im Gespräch; 316 Spalten, hier 120):
        // unter den Optionen steht „Enter to confirm · Esc to cancel“. Bis dahin galt diese Zeile als fremder Dialog, und
        // die Folge endete nach s ohne Taste mit „Claude zeigt einen anderen Dialog“.
        const C = 120, edge = '▔'.repeat(C);
        const r335 = screen(['❯ Sag nur ok.', '', '● ok', '', '✻ Cogitated for 2s · done 16:51', '', edge, '  Switch model?',   // Zeichen: Claude-Daten
          '  Your next response will be slower and use more tokens', '',
          '  This conversation is cached for the current model. Switching to Sonnet 5.5 means the full history gets re-read.', '',
          '  ❯ 1. Yes, switch to Sonnet 5.5', '    2. No, go back', '', '  Enter to confirm · Esc to cancel'], { cols: C, rows: 40 });
        eq(readModelConfirm(r335), { name: 'Sonnet 5.5', yesSelected: true, cache: true }, 'Rückfrage erkannt');
        eq(foreignDialog(r335), false, 'ihre Fußzeile gehört zur Rückfrage');
        const apply = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        const step = stepSwitch(apply, r335, 100);
        eq([step.keys.map(k => k.key), step.run.phase], [['Enter'], 'confirm'], 'Enter in der Rückfrage');
        eq(foreignDialog(screen(confirm('high', { footer: CONFIRM_FOOTER_335 }))), false, 'Effort-Rückfrage mit Fußzeile (angenommen wie beim Modell)');
        eq(foreignDialog(screen(modelConfirm('Sonnet 5.5', { hook: true, footer: CONFIRM_FOOTER_335 }))), false, 'Rückfrage eines Hooks mit Fußzeile');
        """);

    [Fact]
    public void Wechsel_mit_Fußzeile_der_Rückfrage_wie_2_1_335() => Check("""
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, midConversation: true, confirmFooter: true, alternate });
          const model = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([model.keys.slice(7), model.run.status, model.run.resultValue, claude.state().model],
             [['ArrowUp', 's', 'Enter'], 'done', 'Sonnet 5.5', 'Sonnet 5.5'], 'Modell (alternate ' + alternate + ')');
          const effort = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', midConversation: true, confirmFooter: true, alternate }));
          eq([effort.keys.slice(-2), effort.run.status, effort.run.resultValue], [['s', 'Enter'], 'done', 'max'], 'Effort (alternate ' + alternate + ')');
          // Die Rückfrage nennt ein anderes Modell: Esc zurück in die Modellwahl, ein zweites Esc schließt sie (wie gemessen).
          const other = drive({ kind: 'model', target: 'sonnet' },
            fakeClaude({ current: 5, midConversation: true, confirmFooter: true, confirmName: 'Opus 5.5', alternate }));
          eq([other.keys.slice(-3), other.run.status], [['s', 'Escape', 'Escape'], 'aborted'], 'fremdes Modell (alternate ' + alternate + ')');
          // Rückfrage eines Hooks: keine Taste, die Frage gehört dem Nutzer.
          const hook = drive({ kind: 'model', target: 'sonnet' },
            fakeClaude({ current: 5, midConversation: true, confirmFooter: true, confirmHook: true, alternate }));
          eq([hook.keys.slice(-1), hook.run.status, hook.run.reason],
             [['s'], 'unknown', 'Claudes Rückfrage stammt nicht vom Prompt-Cache (etwa von einem Hook); bitte im Terminal entscheiden.'],
             'Hook: die Rückfrage gehört dem Nutzer, nicht „anderer Dialog“ (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Regler_von_2_1_335_bietet_s_to_use_this_session_only() => Check("""
        // Abzug des Leads am 2026-12-03 (Claude Code 2.1.335, Haiku 5.5 mit drei Stufen; Spalten hier um 120 verschoben):
        // die Fußzeile des Reglers lautet wie die der Modellwahl „s to use this session only“ (2.1.309: „s for this session
        // only“). Bis dahin endete die Folge mit Esc und „Claudes Effort-Regler bietet „nur diese Sitzung“ nicht an.“
        const pad = '       ';
        const r335 = screen([EDGE, '  Effort', '', pad + 'Faster', pad + '──────────▲────────────', pad + 'low     medium     high', '',   // Zeichen: Claude-Daten
          pad + '               The default effort for this model', '', '', '  ←/→ to adjust · s to use this session only · Enter to save · Esc to cancel']);
        eq(readEffortMenu(r335), { levels: ['low', 'medium', 'high'], current: 'medium', row: 5, sessionKey: true }, 'Regler erkannt, Sitzungstaste da');
        eq(foreignDialog(r335), false, 'kein fremder Dialog');
        for (const alternate of [false, true]) {
          const { keys, run } = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', effortFooter: EFFORT_FOOTER_335, alternate }));
          eq([keys.slice(-2), run.status, run.resultValue], [['ArrowRight', 's'], 'done', 'max'], 'Effort mit der Fußzeile von 2.1.335 (alternate ' + alternate + ')');
        }
        """);

    // ---- Kleine Fußzeilen (Claude Code 2.1.353) ----

    [Fact]
    public void Regler_von_2_1_353_mit_kleiner_Fußzeile() => Check("""
        // Messung M10 des Leads am 2026-12-20 (Claude Code 2.1.353, Haiku 5.5, 236 Spalten; m10-bilder.txt, Bild 3): Claude
        // schreibt die Tastenhinweise klein („enter to save · esc to cancel“), über dem Regler steht eine Linie „─“ statt
        // der Kante „▔“. Bis dahin fand die Folge die Fußzeile nicht, `sessionKey` war false, und sie endete 208 ms nach
        // dem Klick mit Esc und „Claudes Effort-Regler bietet „nur diese Sitzung“ nicht an.“
        const C = 236, pad = ' '.repeat(87);
        const r353 = screen(['❯ /effort', '', '─'.repeat(C), '  Effort', '', pad + 'Faster' + ' '.repeat(29) + 'Smarter',   // Zeichen: Claude-Daten
          pad + '──────────▲───────────────────────────────      Ultracode  off',   // Zeichen: Claude-Daten
          pad + 'low     medium     high     xhigh      max      tab to toggle', '',
          ' '.repeat(102) + 'The default effort for this model', '', '', EFFORT_FOOTER_353], { cols: C });
        eq(readEffortMenu(r353), { levels: ['low', 'medium', 'high', 'xhigh', 'max'], current: 'medium', row: 7, sessionKey: true },
           'Regler erkannt, Sitzungstaste da');
        eq([foreignDialog(r353), ownMenu(r353), offersEsc(r353)], [false, true, true], 'eigenes Menü, kein fremder Dialog');
        for (const alternate of [false, true]) {
          const { keys, run } = drive({ kind: 'effort', target: 'low' }, fakeClaude({ effort: 'medium', effortFooter: EFFORT_FOOTER_353, alternate }));
          eq([keys.slice(-2), run.status, run.resultValue], [['ArrowLeft', 's'], 'done', 'low'], 'Effort mit der Fußzeile von 2.1.353 (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Modellwahl_von_2_1_353_mit_kleiner_Fußzeile() => Check("""
        // Messung M10 des Leads am 2026-12-20 (Claude Code 2.1.353, Haiku 5.5, 236 Spalten; m10-bilder.txt, Bild 3):
        // Fußzeile klein, „▸ More models“ statt „… +N models“, die Effort-Zeile steht in der Modellwahl. Bis dahin erkannte
        // die Folge die Modellwahl nicht und endete nach 3 s ohne eigenes Menü („Claude zeigt einen anderen Dialog“); die
        // Modellwahl blieb offen.
        const C = 236;
        const m353 = screen(['❯ /model', '', '─'.repeat(C), '  Select model',   // Zeichen: Claude-Daten
          '  Your pick is the default for new sessions. For other models, use --model.', '',
          '    1.  Default (recommended)  Opus 5.5 · For complex work and everyday tasks',
          '    2.  Opus 5.5               For complex work and everyday tasks',
          '    3.  Fable 5.2              For your toughest challenges',
          '    4.  Sonnet 5.5             Most efficient for simpler tasks',
          '  ❯ 5.  Haiku 5.5 ✔            Fastest for quick answers',
          '    ▸   More models', '', '  ◐ Medium effort (default) ←/→ to adjust', '', SESSION_FOOTER_353], { cols: C });   // Zeichen: Claude-Daten
        const menu = readModelMenu(m353);
        eq(menu && [menu.items.map(i => i.label), menu.items.filter(i => i.current).map(i => i.number),
          menu.items.filter(i => i.selected).map(i => i.number), menu.hidden, menu.sessionKey],
           [['Default (recommended)', 'Opus 5.5', 'Fable 5.2', 'Sonnet 5.5', 'Haiku 5.5'], [5], [5], 0, true], 'Modellwahl erkannt, Sitzungstaste da');
        eq([foreignDialog(m353), ownMenu(m353)], [false, true], 'eigenes Menü, kein fremder Dialog');
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, footer: SESSION_FOOTER_353, alternate });
          const { keys, run } = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([keys.slice(-2), run.status, run.resultValue, claude.state().model], [['ArrowUp', 's'], 'done', 'Sonnet 5.5', 'Sonnet 5.5'],
             'Modell mit der Fußzeile von 2.1.353 (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Kleine_Fußzeilen_fremder_Dialoge_bleiben_fremd() => Check("""
        // Claude Code 2.1.353 baut alle Tastenhinweise klein (Programmtext: „Esc to cancel“ 0×, „esc to cancel“ ja). Freigabedialog
        // und „Change effort level?“ sind in 2.1.353 nicht gemessen (**Annahme**: wie bisher, nur klein; „Switch model?“ gemessen
        // in M10 am 2026-12-20). Ein fremder Dialog mit kleiner
        // Fußzeile bleibt fremd, sonst ginge eine Taste hinein; die Rückfrage mit kleiner Fußzeile gehört zum eigenen Menü.
        eq([foreignDialog(screen(PERMISSION_353)), offersEsc(screen(PERMISSION_353))], [true, true], 'Freigabedialog klein');
        eq(foreignDialog(screen([...promptBox(''), ' esc to cancel · tab to amend'])), true, 'fremde Zeile unter der Box');
        eq(foreignDialog(screen([...effortMenu('high', { footer: EFFORT_FOOTER_353 }), ...PERMISSION_353])), true, 'Freigabedialog unter dem Regler');
        eq(foreignDialog(screen([...modelMenu({ footer: SESSION_FOOTER_353 }), ...PERMISSION_353])), true, 'Freigabedialog unter der Modellwahl');
        eq([offersEsc(screen(['✻ Thinking… (esc to interrupt)', ...promptBox('')])),   // Zeichen: Claude-Daten
          foreignDialog(screen(['✻ Thinking… (esc to interrupt)', ...promptBox('')]))], [false, false], '„esc to interrupt“ ist kein Dialog');   // Zeichen: Claude-Daten
        const apply = { ...startSwitch({ kind: 'effort', target: 'low' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        eq(stepSwitch(apply, screen(PERMISSION_353), 100).keys, [], 'keine Taste in den Freigabedialog');
        for (const place of ['above', 'below']) {
          const moving = drive({ kind: 'effort', target: 'max' },
            fakeClaude({ effort: 'high', effortFooter: EFFORT_FOOTER_353, permission: { on: 'ArrowRight', place, lines: PERMISSION_353 } }));
          eq([moving.keys.slice(7), moving.run.status], [['Enter', 'ArrowRight'], 'unknown'], 'Dialog nach dem Pfeil: kein s, kein Esc (' + place + ')');
        }
        eq([foreignDialog(screen(confirm('high', { footer: CONFIRM_FOOTER_353 }))),
          foreignDialog(screen(modelConfirm('Sonnet 5.5', { footer: CONFIRM_FOOTER_353 })))], [false, false], 'Rückfragen mit kleiner Fußzeile');
        eq(foreignDialog(screen([...modelConfirm('Sonnet 5.5', { footer: CONFIRM_FOOTER_353 }), ...PERMISSION_353])), true, 'Freigabedialog unter der Rückfrage');
        for (const alternate of [false, true]) {
          const effort = drive({ kind: 'effort', target: 'max' },
            fakeClaude({ effort: 'high', effortFooter: EFFORT_FOOTER_353, midConversation: true, confirmFooter: CONFIRM_FOOTER_353, alternate }));
          eq([effort.keys.slice(-2), effort.run.status, effort.run.resultValue], [['s', 'Enter'], 'done', 'max'], 'Effort mitten im Gespräch (alternate ' + alternate + ')');
          const claude = fakeClaude({ current: 5, footer: SESSION_FOOTER_353, midConversation: true, confirmFooter: CONFIRM_FOOTER_353, alternate });
          const model = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([model.keys.slice(-3), model.run.status, claude.state().model], [['ArrowUp', 's', 'Enter'], 'done', 'Sonnet 5.5'], 'Modell mitten im Gespräch (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Rückfrage_von_2_1_353_unter_einer_Linie() => Check("""
        // Abzug des Leads am 2026-12-20 (Claude Code 2.1.353, Haiku → Sonnet mitten im Gespräch, M10 mit -M10Gespraech;
        // 316 Spalten, hier 120): Über der Rückfrage steht eine Linie `─` (U+2500) wie der Rand der Eingabebox statt der
        // Kante `▔`, die Fußzeile ist klein. Bis dahin galt die Rückfrage als fremder Dialog, die Folge endete nach s ohne
        // Taste mit „Claude zeigt einen anderen Dialog“.
        const C = 120, line = '─'.repeat(C);
        const r353 = screen(['❯ Sag nur ok.', '', '● ok', '', '✻ Sautéed for 1s · done 15:42', '', '❯ /model', '', line,   // Zeichen: Claude-Daten
          '  Switch model?', '  Your next response will be slower and use more tokens', '',
          '  This conversation is cached for the current model. Switching to Sonnet 5.5 means the full history gets re-read.', '',
          '  ❯ 1. Yes, switch to Sonnet 5.5', '    2. No, go back', '', '  enter to confirm · esc to cancel'], { cols: C, rows: 40 });
        eq(readModelConfirm(r353), { name: 'Sonnet 5.5', yesSelected: true, cache: true }, 'Rückfrage erkannt');
        eq(foreignDialog(r353), false, 'kein fremder Dialog');
        const apply = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        const step = stepSwitch(apply, r353, 100);
        eq([step.keys.map(k => k.key), step.run.phase], [['Enter'], 'confirm'], 'Enter in der Rückfrage');
        // Beim Effort fragt 2.1.353 mitten im Gespräch nicht mehr (M10); käme die Rückfrage, dann wohl ebenso (**Annahme**).
        eq(readEffortConfirm(screen(confirm('high', { edge: RULE, footer: CONFIRM_FOOTER_353 }))), { level: 'high', yesSelected: true },
          'Effort-Rückfrage unter einer Linie');
        for (const alternate of [false, true]) {
          const claude = fakeClaude({ current: 5, footer: SESSION_FOOTER_353, midConversation: true, confirmFooter: CONFIRM_FOOTER_353,
            confirmEdge: RULE, alternate });
          const model = drive({ kind: 'model', target: 'sonnet' }, claude);
          eq([model.keys.slice(-3), model.run.status, claude.state().model], [['ArrowUp', 's', 'Enter'], 'done', 'Sonnet 5.5'],
            'Modell mitten im Gespräch (alternate ' + alternate + ')');
          const effort = drive({ kind: 'effort', target: 'max' }, fakeClaude({ effort: 'high', effortFooter: EFFORT_FOOTER_353,
            midConversation: true, confirmFooter: CONFIRM_FOOTER_353, confirmEdge: RULE, alternate }));
          eq([effort.keys.slice(-2), effort.run.status, effort.run.resultValue], [['s', 'Enter'], 'done', 'max'],
            'Effort mitten im Gespräch (alternate ' + alternate + ')');
        }
        """);

    [Fact]
    public void Linie_unter_der_Eingabebox_ist_keine_Kante() => Check("""
        // Seit 2.1.353 sieht die Kante aus wie der Rand der Eingabebox (`─` ab Spalte 0). Eine Zeile unter der Box (Fußzeile,
        // Statuszeile des Nutzers) ist nie der Kopf einer Rückfrage, auch wenn darunter „1. Yes …“ steht.
        const inputBox = promptBox('').slice(0, 3);
        const modelBelow = screen([...inputBox, '  Switch model?', '  Your next response will be slower and use more tokens', '',
          '  ❯ 1. Yes, switch to Sonnet 5.5']);
        eq(readModelConfirm(modelBelow), null, 'Modell: unter der Box');
        eq(readEffortConfirm(screen([...inputBox, '', '  Change effort level?', '  ❯ 1. Yes, switch to high'])), null,
          'Effort: unter der Box, Leerzeile dazwischen');
        eq(readModelConfirm(screen([RULE, ...QUOTE_MODEL_EDGE.slice(1), ...promptBox()])), null, 'Zitat unter einer Linie, Box darunter');
        const apply = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        eq(stepSwitch(apply, modelBelow, 100).keys.map(k => k.key).includes('Enter'), false, 'kein Enter');
        """);

    [Fact]
    public void Fußzeile_zählt_nur_unter_einer_erkannten_Rückfrage() => Check("""
        // Nur die Fußzeile unter einer Rückfrage an Claudes Stelle gehört zum eigenen Menü. Ein Freigabedialog unter oder
        // über der Rückfrage, ein Zitat mit Fußzeile über der Box und eine Fußzeile ohne Rückfrage bleiben fremd.
        eq(foreignDialog(screen([...modelConfirm('Sonnet 5.5', { footer: CONFIRM_FOOTER_335 }), ...PERMISSION])), true, 'Freigabedialog unter der Rückfrage');
        eq(foreignDialog(screen([...PERMISSION, ...modelConfirm('Sonnet 5.5', { footer: CONFIRM_FOOTER_335 })])), true, 'Freigabedialog über der Rückfrage');
        eq(foreignDialog(screen([...quoteModel('Sonnet 5.5'), '', '     Enter to confirm · Esc to cancel', ...promptBox()])), true, 'Zitat mit Fußzeile über der Box');
        eq(foreignDialog(screen([EDGE, '   Etwas anderes?', '   ❯ 1. Ja', '', CONFIRM_FOOTER_335])), true, 'Fußzeile ohne Rückfrage');
        const foreign = drive({ kind: 'model', target: 'sonnet' },
          fakeClaude({ current: 5, midConversation: true, confirmFooter: true, permission: { on: 's', place: 'below' } }));
        eq([foreign.keys.slice(-1), foreign.run.status], [['s'], 'unknown'], 'Freigabedialog nach s: keine Taste');
        // Eine Rückfrage ohne eigene Fußzeile (2.1.310; Effort in 2.1.335 nicht gemessen) übernimmt nie das
        // „Esc to cancel“ eines Dialogs darunter – auch wenn dieser nicht mit einer reinen Linie „─“ beginnt (Kante,
        // Linie mit Titel, keine Linie). Sonst ginge Enter in den Dialog und gäbe ein Werkzeug frei.
        const dialog = [' Do you want to proceed?', ' ❯ 1. Yes', '   2. No', '', ' Esc to cancel · Tab to amend'];
        const applyModel = { ...startSwitch({ kind: 'model', target: 'sonnet' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        const applyEffort = { ...startSwitch({ kind: 'effort', target: 'high' }, screen(promptBox('')), 0).run, phase: 'apply', phaseAt: 0 };
        for (const [label, top] of [['Kante', EDGE], ['Linie mit Titel', '── Permission ' + '─'.repeat(40)], ['ohne Linie', '']]) {
          const m = screen([...modelConfirm('Sonnet 5.5'), top, ...dialog]);
          eq([foreignDialog(m), stepSwitch(applyModel, m, 100).keys], [true, []], 'Modell-Rückfrage ohne Fußzeile, Dialog darunter: ' + label);
          const e = screen([...confirm('high'), top, ...dialog]);
          eq([foreignDialog(e), stepSwitch(applyEffort, e, 100).keys], [true, []], 'Effort-Rückfrage ohne Fußzeile, Dialog darunter: ' + label);
        }
        // Nur der gemessene Wortlaut direkt unter den Optionen zählt.
        eq(foreignDialog(screen([...modelConfirm('Sonnet 5.5'), '', '   Esc to cancel · Tab to amend'])), true, 'fremder Wortlaut unter den Optionen');
        eq(foreignDialog(screen([...modelConfirm('Sonnet 5.5'), '', '', CONFIRM_FOOTER_335])), true, 'zwei Leerzeilen: nicht mehr die Fußzeile der Rückfrage');
        """);

    // ---- Selbstprüfung des falschen Claude ----

    [Fact]
    public void Falsches_Claude_meldet_verbotene_Tasten() => Check("""
        const claude = fakeClaude();
        for (const k of ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter', 'Enter', 'Tab']) claude.press(k, 0);
        eq(claude.violations, ['Enter im Regler', 'Tab im Regler'], 'Regler');
        const model = fakeClaude();
        for (const k of ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 'ArrowRight', 'Enter']) model.press(k, 0);
        eq(model.violations, ['ArrowRight in der Modellwahl', 'Enter in der Modellwahl'], 'Modellwahl');
        const r = replay('S3', []);
        r.press('Enter');
        eq(r.violations, ['Enter in S3'], 'nachgespielter Regler');
        const foreign = fakeClaude({ commands: ['/effort-plan', '/effort'] });
        for (const k of ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter']) foreign.press(k, 0);
        eq(foreign.violations, ['Enter auf fremdem Vorschlag /effort-plan'], 'Enter übernähme einen fremden Vorschlag');
        const noS = fakeClaude({ effortFooter: EFFORT_FOOTER_NO_S });
        for (const k of ['/', 'e', 'f', 'f', 'o', 'r', 't', 'Enter', 's']) noS.press(k, 0);
        eq(noS.violations, ['s im Regler ohne „s for this session only“'], 's ohne Sitzungstaste');
        const hook = fakeClaude({ current: 5, midConversation: true, confirmHook: true });
        for (const k of ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 's', 'Enter']) hook.press(k, 0);
        eq(hook.violations, ['Enter in der Rückfrage eines Hooks'], 'Enter in der Rückfrage eines Hooks');
        const other = fakeClaude({ current: 5, midConversation: true, confirmName: 'Opus 5.5' });
        for (const k of ['/', 'm', 'o', 'd', 'e', 'l', 'Enter', 's', 'Enter']) other.press(k, 0);
        eq(other.violations, ['Enter in der Rückfrage mit fremdem Modell'], 'Enter bei fremdem Modell');
        const m3 = replay('M3', []);
        m3.press('Enter');
        eq(m3.violations, ['Enter in M3'], 'nachgespielte Modellwahl 2.1.310');
        """);
}
