// VoiceButtonTests.cs – Tests für voice-button.js
// Zweck: prüft die reinen Regeln ohne DOM und Uhr: Modus, Takt der Leertasten, Erkennung von Claudes Diktat-Zeilen, Abbruch ohne
//        Diktat nach DETECT_MS, Aufräumen nur der eigenen Leerzeichen (über die Cursorspalte), Sperre wie beim Schalter
//        und das Einschalten (/voice hold). Eingaben: gebaute Bildschirme aus FakeClaude.cs (Cursor von Hand ergänzt);
//        die Tests lesen keine Dateien. cursorAtPromptStart. Seit der
//        „Diktat einschalten“ zweistufig,
//        Sperre, solange Claudes Diktat noch zu sehen ist, schärferer Fall „listening…“ in der Box.
// Stand: 2026-12-10
namespace ClaudeCockpit.App.JsTests;

public sealed class VoiceButtonTests
{
    private static void Check(string body) => JsModule.Load("picker-sequence.js", "voice-button.js").Check(FakeClaude.Script + body);

    // Bildschirme: Eingabebox mit Fußzeile; listening/Transcribing in der Zeile über der Box, keep holding in der Fußzeile.
    private const string Screens = """
        const atCursor = (s, x, y) => ({ ...s, cursor: { x, y } });
        const vbox = (text = '', footer = '  ? for shortcuts', above = '') =>
          screen(['Gespräch', above, RULE, '❯ ' + text, RULE, footer]);
        const idle = vbox();
        const warming = vbox('', '  ⏸ manual mode on · keep holding…'); // Zeichen: Claude-Daten
        const listening = vbox('', '  ? for shortcuts', sp(70) + 'listening…');
        const transcribing = vbox('', '  ? for shortcuts', sp(70) + 'Transcribing…');
        """;

    [Fact]
    public void Cursor_aus_dem_Puffer() => Check("""
        const api = { getChars: () => 'x', getWidth: () => 1, isDim: () => 0, isInverse: () => 0 };
        const buf = extra => ({ type: 'normal', baseY: 0, getNullCell: () => ({ ...api }), getLine: () => ({ getCell: () => ({ ...api }) }), ...extra });
        eq(readScreenRows(buf({ cursorX: 3, cursorY: 1 }), 2, 2).cursor, { x: 3, y: 1 }, 'Cursor');
        eq(readScreenRows(buf({}), 2, 2).cursor, null, 'ohne Cursor');
        """);

    [Fact]
    public void Modus_normalisiert() => Check("""
        eq(VOICE_MODES, ['hold', 'toggle'], 'Modi');
        eq([normalizeMode('toggle'), normalizeMode('hold'), normalizeMode('x'), normalizeMode(null), normalizeMode(undefined)],
           ['toggle', 'hold', 'hold', 'hold', 'hold'], 'normalisiert');
        """);

    [Fact]
    public void Fußzeile_erkannt() => Check(Screens + """
        eq([voiceFooter(idle), voiceFooter(warming), voiceFooter(listening), voiceFooter(transcribing)],
           ['none', 'warming', 'listening', 'transcribing'], 'vier Zustände');
        eq(voiceFooter(vbox('', '  ? for shortcuts', sp(70) + 'No speech detected.')), 'none', 'keine Sprache');
        eq(voiceFooter(screen(['Wir sagen listening… im Text', '  keep holding… steht hier nur', ...promptBox('')])), 'none', 'Zitat im Gespräch');
        eq(voiceFooter(screen(['listening…'])), 'none', 'ohne Eingabezeile nie');
        eq(voiceFooter(vbox('listening…')), 'none', 'getippt in der Eingabebox');
        eq(voiceFooter(screen(['Claude sagt:', sp(70) + 'listening…', '', RULE, '❯ ', RULE, '  ? for shortcuts'])), 'none', 'in Claudes Ausgabe, nicht direkt über der Box');
        eq(voiceFooter(screen([RULE, '❯ eins', '  keep holding…', '  Transcribing…', RULE, '  ? for shortcuts'])), 'none', 'Fortsetzungszeile der Eingabe');
        eq(voiceFooter(screen(['', RULE, '❯ eins', '  listening…', RULE, '  ? for shortcuts'])), 'none', 'Fortsetzungszeile nur „listening…“ (eine Suche ab boxTop − 3 mit Gleichheit hätte getroffen)');
        eq(voiceFooter(screen(['  listening…', '', RULE, '❯ ', RULE, '  ? for shortcuts'])), 'none', 'zwei Zeilen über der Box');
        eq(voiceFooter(screen([RULE, '❯ ', RULE, '  ⏸ manual mode on · keep holding…'])), 'warming', 'Fußzeile direkt unter der Box'); // Zeichen: Claude-Daten
        eq([voiceFooter(null), voiceFooter(undefined), voiceFooter({}), voiceFooter({ rows: 5 })], ['none', 'none', 'none', 'none'], 'ungültiger Bildschirm');
        """);

    [Fact]
    public void Takt_nach_Messung() => Check(Screens + """
        eq([FIRST_REPEAT_MS, REPEAT_MS, DETECT_MS], [0, 33, 1500], 'Konstanten');
        let rec = startRecording('hold', 1000);
        const run = [];
        for (const t of [1000, 1010, 1032, 1033, 1065, 1066, 1099, 1200]) {
          const r = tickRecording(rec, idle, t);
          rec = r.rec;
          run.push([t, r.keys]);
        }
        eq(run, [[1000, 1], [1010, 0], [1032, 0], [1033, 1], [1065, 0], [1066, 1], [1099, 1], [1200, 3]],
           'erste Taste sofort, danach je 33 ms (verspätete Takte holen auf)');
        eq(rec.sent, 7, 'Zahl gesendet');
        eq(startRecording('toggle', 5).mode, 'toggle', 'Modus im Lauf');
        eq(startRecording('x', 5).mode, 'hold', 'Modus normalisiert');
        """);

    [Fact]
    public void Diktat_aus_nach_DETECT_MS() => Check(Screens + """
        let rec = startRecording('hold', 0);
        let r = tickRecording(rec, idle, 0); rec = r.rec;
        r = tickRecording(rec, idle, 1499); rec = r.rec;
        eq(r.stop, null, 'vor DETECT_MS kein Ende');
        r = tickRecording(rec, idle, 1500); rec = r.rec;
        eq([r.stop, r.keys], ['off', 0], 'nach DETECT_MS ohne Fußzeile: aus, keine Taste mehr');
        r = tickRecording(rec, idle, 1600);
        eq([r.stop, r.keys], ['off', 0], 'bleibt aus');
        for (const [name, s] of [['warming', warming], ['listening', listening], ['transcribing', transcribing]]) {
          let q = startRecording('hold', 0);
          q = tickRecording(q, s, 100).rec;
          const late = tickRecording(q, idle, 5000);
          eq(late.stop, null, name + ': einmal gesehen heißt an');
        }
        let w = startRecording('hold', 0);
        w = tickRecording(w, warming, 1499).rec;
        eq(tickRecording(w, warming, 4000).stop, null, 'mit keep holding nie aus');
        """);

    [Fact]
    public void Aufräumen_nur_eigene_Leerzeichen() => Check(Screens + """
        // Start: leere Eingabe, Cursor in Spalte 2 der Zeile 3 (Messnotiz: leer = Spalte 2). Danach n Leerzeichen getippt.
        const startScreen = atCursor(vbox(''), 2, 3);
        const after = (typed, x, y = 3) => atCursor(vbox(typed), x, y);
        const rec = n => ({ ...startRecording('hold', 0, startScreen), sent: n });
        eq(startRecording('hold', 0, startScreen).start, { x: 2, y: 3 }, 'Start merkt den Cursor');
        eq(startRecording('hold', 0, vbox('')).start, null, 'ohne Cursor kein Start');
        eq(startRecording('hold', 0).start, null, 'ohne Bildschirm');
        eq(cleanupKeys(rec(12), after(sp(12), 14)), 12, 'Bewegung genau n, nur Leerzeichen dazwischen');
        eq(cleanupKeys(rec(12), after(sp(11), 13)), 0, 'Bewegung kleiner als n (Tasten verschluckt)');
        eq(cleanupKeys(rec(12), after(sp(13), 15)), 0, 'Bewegung größer als n');
        eq(cleanupKeys(rec(12), after('', 40)), 0, 'Cursor weit rechts vom Text ohne passende Bewegung: leere Zellen zählen nicht');
        eq(cleanupKeys(rec(12), after('hallo', 14)), 0, 'Text statt Leerzeichen dazwischen');
        eq(cleanupKeys(rec(12), after(sp(12), 14, 2)), 0, 'Zeilenwechsel');
        eq(cleanupKeys(rec(12), after(sp(12), 2, 4)), 0, 'Zeilenumbruch, Cursor am Anfang der nächsten Zeile');
        eq(cleanupKeys(rec(12), vbox(sp(12))), 0, 'ohne Cursor nie');
        eq(cleanupKeys(rec(12), null), 0, 'ohne Bildschirm');
        eq(cleanupKeys({ ...startRecording('hold', 0), sent: 12 }, after(sp(12), 14)), 0, 'ohne Startposition nie');
        eq(cleanupKeys(rec(0), after('', 2)), 0, 'nichts gesendet');
        // Vortext: Cursor beim Start hinter „hallo“
        const withText = atCursor(vbox('hallo'), 7, 3);
        const recText = { ...startRecording('hold', 0, withText), sent: 5 };
        eq(cleanupKeys(recText, atCursor(vbox('hallo' + sp(5)), 12, 3)), 5, 'Vortext, 5 Leerzeichen');
        eq(cleanupKeys(recText, atCursor(vbox('hallo' + sp(4) + 'x'), 12, 3)), 0, 'Zeichen dazwischen');
        eq(cleanupKeys(recText, atCursor(vbox('hallo' + sp(5) + 'x'), 12, 3)), 0, 'Text rechts vom Cursor');
        """);

    [Fact]
    public void Sperre_wie_der_Schalter() => Check("""
        const ok = { hooks: 'ok', ready: true, notReady: null };
        const empty = readPrompt(screen(promptBox('')));
        const lock = f => voiceLock({ sessionState: ok, prompt: empty, claudeRunning: true, switchRunning: false, overlayOpen: false, ...f });
        eq(lock({}), null, 'frei');
        eq(lock({ claudeRunning: false, sessionState: undefined }), 'Claude läuft nicht.', 'Claude beendet');
        eq(lock({ sessionState: undefined }), 'Claude hat sich noch nicht gemeldet.', 'ohne session-state');
        eq(lock({ sessionState: { ...ok, hooks: 'off', ready: false } }), 'Ohne Cockpit-Hooks nicht verfügbar.', 'hooks off');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: 'working' } }), 'Claude arbeitet.', 'arbeitet');
        eq(lock({ sessionState: { ...ok, ready: false, notReady: '' } }), 'Claude ist nicht bereit.', 'Freigabe/Frage ohne Grund');
        eq(lock({ prompt: { found: false } }), 'Claudes Eingabezeile ist nicht zu sehen.', 'keine Eingabezeile');
        eq(lock({ switchRunning: true }), 'Der Schalter für Modell und Effort tippt gerade.', 'Schalter läuft');
        eq(lock({ sessionSwitchRunning: true }), 'Der Sitzungswechsel tippt gerade.', 'Sitzungswechsel läuft (Task 10)');
        eq(lock({ sessionSwitchRunning: false }), null, 'ohne Sitzungswechsel frei');
        eq(typeof lock({ overlayOpen: true }), 'string', 'Overlay offen');
        eq(lock({ prompt: readPrompt(screen(promptBox('abc'))) }), null, 'getippter Text sperrt nicht');
        // Schluss-Review K1: Zeigt Claude sein Diktat noch (etwa „Transcribing…“ kurz nach dem Loslassen), startet der Knopf nicht.
        for (const f of ['warming', 'listening', 'transcribing']) eq(lock({ footer: f }), 'Claudes Diktat läuft noch.', 'Diktat zu sehen: ' + f);
        eq([lock({ footer: 'none' }), lock({ footer: undefined })], [null, null], 'ohne Diktat-Zustand frei');
        eq(lock({ footer: 'listening', sessionState: { ...ok, ready: false, notReady: 'permission' } }), 'Freigabe offen.', 'der Grund aus session-state geht vor');
        """);

    // readPrompt().typed schneidet Leerzeichen ab – „leer“ gilt zusätzlich nur, wenn Claudes
    // Cursor direkt nach der Eingabemarke steht.
    [Fact]
    public void Leer_nur_mit_dem_Cursor_direkt_nach_der_Eingabemarke() => Check("""
        const at = (s, x, y) => ({ ...s, cursor: { x, y } });
        const empty = screen(promptBox(''));
        eq(cursorAtPromptStart(at(empty, 2, 1)), true, 'leer: Cursor in Spalte 2 der Eingabezeile');
        eq(cursorAtPromptStart(at(screen(promptBox('   ')), 5, 1)), false, 'nur Leerzeichen: Cursor weiter rechts');
        eq(cursorAtPromptStart(at(empty, 3, 1)), false, 'Cursor eine Spalte weiter');
        eq(cursorAtPromptStart(at(empty, 2, 0)), false, 'andere Zeile');
        eq(cursorAtPromptStart(empty), false, 'ohne Cursor gesperrt');
        eq(cursorAtPromptStart(at(screen(['Gespräch']), 2, 0)), false, 'ohne Eingabezeile');
        eq(cursorAtPromptStart(at(screen([RULE, '❯ ', RULE, '  ? for shortcuts']), 2, 1)), true, '2.1.328: U+00A0 nach ❯');
        eq(cursorAtPromptStart(at(screen(['Gespräch', RULE, '  ❯ ', RULE]), 4, 2)), true, 'Eingabemarke eingerückt');
        eq([cursorAtPromptStart(null), cursorAtPromptStart({ rows: 3 })], [false, false], 'ungültiger Bildschirm');
        """);

    [Fact]
    public void Einschalten_nur_bei_leerer_Eingabe() => Check("""
        const empty = readPrompt(screen(promptBox('')));
        eq(canEnable({ prompt: empty, lock: null }), true, 'leer und frei');
        eq(canEnable({ prompt: readPrompt(screen(promptBox('abc'))), lock: null }), false, 'getippt');
        eq(canEnable({ prompt: readPrompt(screen(promptBox('Nein', 'dddd'))), lock: null }), true, 'grauer Vorschlag zählt als leer');
        eq(canEnable({ prompt: { found: false, typed: '' }, lock: null }), false, 'keine Eingabezeile');
        eq(canEnable({ prompt: empty, lock: 'Claude arbeitet.' }), false, 'gesperrt');
        eq(ENABLE_TEXT_KEYS.map(k => k.key).join('|'), '/|v|o|i|c|e| |h|o|l|d', 'Tasten ohne Enter (Ruling RF-1: Enter erst nach der Prüfung)');
        eq(ENABLE_TEXT_KEYS[6], { key: ' ', code: 'Space', keyCode: 32 }, 'Leertaste');
        eq(SPACE_KEY, { key: ' ', code: 'Space', keyCode: 32 }, 'SPACE_KEY');
        eq(Object.keys(VOICE_TEXTS), ['button', 'recording', 'hold', 'toggle', 'enable', 'off'], 'Textschlüssel');
        eq(VOICE_TEXTS.button, 'Diktat', 'Text');
        eq([VOICE_TEXTS.recording, plainWords(VOICE_TEXTS.recording)], ['Aufnahme', 'Aufnahme'], 'Text der Aufnahme: ein Wort ohne Zeichen der Oberfläche');
        """);

    // „Diktat einschalten“ zweistufig wie der Schalter (stepEcho in picker-sequence.js) –
    // erst /voice hold tippen, Enter erst, wenn zwei Lesungen im Abstand von mindestens ENABLE_TICK_MS genau diesen Text an
    // der eigenen Stelle zeigen (Cursor genau 11 Spalten weiter, nichts rechts davon) und eine sichtbare Vorschlagsliste
    // /voice markiert; bei Sperre oder Dialog sofort Schluss ohne Taste; sonst nach ENABLE_ECHO_MS ohne Enter, die eigenen
    // Zeichen nur entfernen, wenn sie genau so dastehen.
    [Fact]
    public void Einschalten_zweistufig_Enter_erst_nach_dem_Echo() => Check("""
        const at = (s, x, y) => ({ ...s, cursor: { x, y } });
        const ebox = (text, below = []) => screen(['Gespräch', '', RULE, '❯ ' + text, RULE, '  ⏸ manual mode on', ...below]); // Zeichen: Claude-Daten
        const empty = at(ebox(''), 2, 3);
        const typed = (below = []) => at(ebox('/voice hold', below), 13, 3);
        eq([ENABLE_COMMAND, ENABLE_TICK_MS, ENABLE_ECHO_MS], ['/voice hold', 50, 1500], 'Befehl und Zeiten wie der Schalter');
        eq(Object.keys(ENABLE_REASONS), ['echo', 'suggestion', 'foreign'], 'Gründe');
        let run = startEnable(empty, 0);
        eq(run.start, { x: 2, y: 3 }, 'Start merkt den Cursor');
        let r = stepEnable(run, typed(), 50, null);
        eq([r.done, r.keys], [null, []], 'erste Lesung mit Echo: noch kein Enter');
        eq(stepEnable(r.run, typed(), 99, null).done, null, 'zweite Lesung nach weniger als ENABLE_TICK_MS: noch kein Enter');
        r = stepEnable(r.run, typed(), 100, null);
        eq([r.done, r.keys.map(k => k.key)], ['sent', ['Enter']], 'zwei gleiche Lesungen im Abstand: Enter');
        // Vorschlagsliste unter der Box: /voice markiert → Enter; ein anderer Befehl markiert → Rücktasten, kein Enter.
        const list = marked => typed(['  ❯ ' + marked + '   Beschreibung', '    /voices   anderer Befehl']);
        const twice = (s, lock = null) => { const a = stepEnable(startEnable(empty, 0), s, 50, lock); return a.done !== null ? a : stepEnable(a.run, s, 100, lock); };
        eq(twice(list('/voice')).done, 'sent', 'Liste markiert /voice: Enter');
        r = twice(list('/voice-memo'));
        eq([r.done, r.why, r.reason, r.keys.length, r.keys.every(k => k.key === 'Backspace')],
           ['aborted', 'suggestion', ENABLE_REASONS.suggestion, 11, true], 'anderer Befehl markiert: die eigenen 11 Zeichen entfernt, kein Enter');
        // Kein Echo (ein Zeichen kam nicht an): warten bis ENABLE_ECHO_MS, dann ohne jede Taste (der Text steht nicht genau so da).
        const lost = at(ebox('voice hold'), 12, 3);
        r = stepEnable(startEnable(empty, 0), lost, 50, null);
        r = stepEnable(r.run, lost, 100, null);
        eq(r.done, null, 'kein Echo: warten');
        r = stepEnable(r.run, lost, 1499, null);
        eq(r.done, null, 'vor ENABLE_ECHO_MS: warten');
        r = stepEnable(r.run, lost, 1500, null);
        eq([r.done, r.why, r.reason, r.keys], ['aborted', 'echo', ENABLE_REASONS.echo, []], 'kein Echo: Abbruch ohne Enter und ohne Rücktaste');
        // Spätes Echo: Enter nach zwei gleichen Lesungen.
        r = stepEnable(startEnable(empty, 0), at(ebox('/voi'), 6, 3), 50, null);
        r = stepEnable(r.run, typed(), 400, null);
        eq(r.done, null, 'erstes vollständiges Echo: noch nicht');
        r = stepEnable(r.run, typed(), 450, null);
        eq(r.done, 'sent', 'spätes Echo: Enter');
        // Nicht genau: Leerzeichen dahinter, Text rechts vom Cursor, Vortext, andere Zeile, nur gedimmt (Vorschlag).
        for (const [name, s] of [
          ['Leerzeichen dahinter', at(ebox('/voice hold '), 14, 3)],
          ['Text rechts vom Cursor', at(ebox('/voice holdx'), 13, 3)],
          ['Vortext', at(ebox('x/voice hold'), 14, 3)],
          ['andere Zeile', at(ebox('/voice hold'), 13, 2)],
          ['nur gedimmt', at(screen(['Gespräch', '', RULE, ['❯ /voice hold', '  ddddddddddd'], RULE, '  ⏸ manual mode on']), 13, 3)], // Zeichen: Claude-Daten
        ]) {
          let q = stepEnable(startEnable(empty, 0), s, 50, null);
          q = stepEnable(q.run, s, 100, null);
          eq(q.done, null, name + ': kein Enter');
          q = stepEnable(q.run, s, 1500, null);
          eq([q.done, q.keys], ['aborted', []], name + ': Abbruch ohne Taste');
        }
        // Sperre aus session-state oder Dialog: sofort Schluss, keine Taste – auch keine Rücktaste (nichts in einen Dialog).
        r = stepEnable(startEnable(empty, 0), typed(), 50, 'Freigabe offen.');
        eq([r.done, r.why, r.reason, r.keys], ['aborted', 'lock', 'Freigabe offen.', []], 'Sperre: sofort Schluss ohne Taste');
        r = stepEnable(startEnable(empty, 0), typed(), 50, null);
        r = stepEnable(r.run, typed(), 100, 'Claude arbeitet.');
        eq([r.done, r.why, r.keys], ['aborted', 'lock', []], 'Sperre vor dem Enter: kein Enter');
        r = stepEnable(startEnable(empty, 0), at(screen(['Gespräch', ...PERMISSION]), 0, 10), 50, null);
        eq([r.done, r.why, r.reason, r.keys], ['aborted', 'foreign', ENABLE_REASONS.foreign, []], 'Dialog: sofort Schluss ohne Taste');
        eq(stepEnable(startEnable(empty, 0), null, 50, null).done, null, 'ohne Bildschirm: warten');
        // Liste erscheint und verschwindet bis zur Zeitgrenze: kein Enter; steht der eigene Text genau so da, wird er entfernt.
        let w = { run: startEnable(empty, 0), done: null };
        for (let t = 50; t < 1500 && w.done === null; t += 50) w = stepEnable(w.run, (t / 50) % 2 ? list('/voice') : typed(), t, null);
        eq(w.done, null, 'wechselnde Ansicht: kein Enter');
        w = stepEnable(w.run, typed(), 1500, null);
        eq([w.done, w.why, w.keys.length, w.keys.every(k => k.key === 'Backspace')], ['aborted', 'echo', 11, true], 'Zeitgrenze mit genauem Echo: entfernt');
        // Ohne Cursor beim Start nie Enter.
        r = stepEnable(startEnable(ebox(''), 0), typed(), 50, null);
        r = stepEnable(r.run, typed(), 100, null);
        eq([startEnable(ebox(''), 0).start, r.done], [null, null], 'ohne Startpunkt: kein Enter');
        """);

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery("?lang=en", "picker-sequence.js", "voice-button.js").Check(FakeClaude.Script + body);

    // Texte, Sperre und Gründe englisch; Claudes Bildschirmtext („listening…“, „Transcribing…“,
    // „keep holding…“) und die Tasten bleiben wortgleich (Namen der Modi nach Claude Codes Doku zu /voice, Seite „Voice dictation“).
    [Fact]
    public void Gruende_englisch() => CheckEn("""
        const german = /[äöüÄÖÜß„“]|\b(Claude[s]? (ist|hat|zeigt|läuft|nicht)|nicht|Eingabe|Diktat|Schalter|Menü|Dialog ist)\b/;
        const all = [];
        for (const [name, value] of Object.entries(VOICE_TEXTS)) all.push(['ui.' + name, value]);
        for (const [name, value] of Object.entries(ENABLE_REASONS)) all.push(['enable.' + name, value]);
        eq(all.length, 9, 'alle Texte gelesen');
        eq(all.filter(([, text]) => german.test(text)).map(([name]) => name), [], 'nichts Deutsches');
        eq(Object.keys(VOICE_TEXTS), ['button', 'recording', 'hold', 'toggle', 'enable', 'off'], 'Schlüssel wie im Deutschen');
        eq([VOICE_TEXTS.button, VOICE_TEXTS.recording, VOICE_TEXTS.hold, VOICE_TEXTS.toggle, VOICE_TEXTS.enable],
           ['Dictation', 'Recording', 'Hold to record', 'Click to start, click to stop', 'Turn on dictation (/voice hold)'], 'Menü und Knopf');
        eq(VOICE_TEXTS.off, 'Claude\'s dictation is off – choose "Turn on dictation" in the menu or enter /voice hold.', 'Hinweis „Diktat aus“');
        eq(ENABLE_REASONS.foreign, 'Claude is showing a dialog.', 'Grund Dialog');
        const ok = { hooks: 'ok', ready: true, notReady: null };
        const empty = readPrompt(screen(promptBox('')));
        const lock = f => voiceLock({ sessionState: ok, prompt: empty, claudeRunning: true, switchRunning: false, overlayOpen: false, ...f });
        eq(lock({ switchRunning: true }), 'The model and effort switch is typing.', 'Schalter läuft');
        eq(lock({ sessionSwitchRunning: true }), 'The session switch is typing.', 'Sitzungswechsel läuft');
        eq(lock({ overlayOpen: true }), 'A menu or dialog is open.', 'Menü offen');
        for (const f of ['warming', 'listening', 'transcribing']) eq(lock({ footer: f }), 'Claude\'s dictation is still running.', 'Diktat zu sehen: ' + f);
        eq(lock({ claudeRunning: false, sessionState: undefined }), 'Claude is not running.', 'Grund des Schalters englisch');
        // Claudes Bildschirmtext wird weiter wortgleich erkannt, auch bei englischer Oberfläche.
        const dots = String.fromCharCode(0x2026); // Zeichen der Wächterliste nicht im Quelltext vergleichen (SymbolCouplingTests)
        const pause = String.fromCodePoint(0x23F8); // Zeichen: Claude-Daten
        const mon = '  ' + pause + ' manual mode on';
        const rows = (above, footer) => screen(['Gespräch', above, RULE, '❯ ', RULE, footer]);
        eq([voiceFooter(rows('listening' + dots, mon)), voiceFooter(rows('Transcribing' + dots, mon)),
            voiceFooter(rows('', mon + ' · keep holding' + dots)), voiceFooter(rows('Zuhören' + dots, mon))],
           ['listening', 'transcribing', 'warming', 'none'], 'Vergleich mit Claudes Text unverändert');
        eq(ENABLE_TEXT_KEYS.map(k => k.key).join(''), '/voice hold', 'Tasten unverändert');
        """);
}
