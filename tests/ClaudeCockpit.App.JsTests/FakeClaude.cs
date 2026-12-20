// FakeClaude.cs – Test-Helfer für picker-sequence.js und model-switch.js: Claudes Bildschirme und ein falsches Claude
// Stand: 2026-12-20
namespace ClaudeCockpit.App.JsTests;

internal static class FakeClaude
{
    internal const string Script = """
        // ---- Bildschirme bauen: je Zeichen eine Zelle; marks je Spalte d = gedimmt (SGR 2), i = invers ----
        const W = 80, H = 24;
        const RULE = '─'.repeat(W), EDGE = '▔'.repeat(W);
        const sp = n => ' '.repeat(n);
        function row(text = '', marks = '', width = W) {
          const cs = Array.from(text);
          const cells = [], dim = [], inverse = [];
          for (let x = 0; x < Math.max(width, cs.length); x++) {
            cells.push(x < cs.length ? cs[x] : ' ');
            dim.push(marks[x] === 'd');
            inverse.push(marks[x] === 'i');
          }
          return { cells, dim, inverse };
        }
        const asRow = (line, width) => typeof line === 'string' ? row(line, '', width) : Array.isArray(line) ? row(line[0], line[1], width) : line;
        // Zeilen ab Zeile 0, unten aufgefüllt; mehr Zeilen als Platz → die obersten fallen weg, top steigt (Hauptbildschirm).
        function screen(lines, { top = 0, alternate = false, rows = H, cols = W } = {}) {
          let list = lines.map(l => asRow(l, cols));
          if (list.length > rows) { top += list.length - rows; list = list.slice(list.length - rows); }
          while (list.length < rows) list.push(row('', '', cols));
          return { top, alternate, rows: list };
        }
        const promptBox = (text = '', marks = '') => [RULE, ['❯ ' + text, '  ' + marks], RULE, '  ? for shortcuts'];

        // Regler wie 2.1.309: Marker ▲ in der Spurlinie, dahinter „Ultracode  off“; plain = Markerzeile wie V2;
        // footer = Fußzeile (Standard wie 2.1.309 mit „s for this session only“).
        const EFFORT_FOOTER = '   ←/→ to adjust · Enter to confirm · s for this session only · Esc to cancel';
        const EFFORT_FOOTER_NO_S = '   ←/→ to adjust · Enter to confirm · Esc to cancel';
        // Fußzeile des Reglers in 2.1.335 (Messung des Leads am 2026-12-03): „s to use this session only“ wie die Modellwahl.
        const EFFORT_FOOTER_335 = '   ←/→ to adjust · s to use this session only · Enter to save · Esc to cancel';
        // Fußzeile des Reglers in 2.1.353 (Messung M10 des Leads am 2026-12-20): Tastenhinweise klein.
        const EFFORT_FOOTER_353 = '  ←/→ to adjust · s to use this session only · enter to save · esc to cancel';
        function effortMenu(level, { levels = EFFORT_LEVELS, markers = 1, head = true, plain = false, footer = EFFORT_FOOTER } = {}) {
          let scale = sp(3);
          const at = {};
          levels.forEach((w, i) => { if (i) scale += sp(5); at[w] = scale.length; scale += w; });
          const end = scale.length;
          const track = Array.from(sp(3) + (plain ? sp(end - 3) : '─'.repeat(end - 3)));
          if (markers >= 1) track[at[level] + Math.floor((level.length - 1) / 2)] = '▲';
          if (markers >= 2) track[end - 1] = '▲';
          return [EDGE, head ? '   Effort' : '', '', '   Faster' + sp(Math.max(2, end - 16)) + 'Smarter',
            track.join('') + (plain ? '' : sp(6) + 'Ultracode  off'), scale + sp(6) + 'Tab to toggle', '',
            '   The default effort for this model', '', '', footer];
        }

        // Modellwahl wie 2.1.309: Spalte 3 trägt ❯ (Auswahl), ↑ (oben geht es weiter) oder ↓ (unten geht
        // es weiter); Beschreibung ab Spalte 32; ✔ hinter dem aktuellen Modell. Beschriftung „Name  Beschreibung“.
        const V2_ITEMS = ['Default (recommended)  Opus 5.5 · Best for everyday, complex tasks', 'Opus 5.5', 'Fable 5.1', 'Sonnet 5.5'];
        const SESSION_FOOTER = '   Enter to set as default · s to use this session only · Esc to cancel';
        // Fußzeile der Modellwahl in 2.1.353 (Messung M10 des Leads am 2026-12-20): Tastenhinweise klein.
        const SESSION_FOOTER_353 = '  ↑/↓ to navigate · s to use this session only · enter to save · esc to cancel';
        function itemLine(n, label, { selected, current, up = false, down = false }) {
          const cut = label.indexOf('  ');
          const name = cut < 0 ? label : label.slice(0, cut), desc = cut < 0 ? '' : label.slice(cut).trim();
          const mark = n === selected ? '❯' : up ? '↑' : down ? '↓' : ' ';
          const text = name + (n === current ? ' ✔' : '');
          return '   ' + mark + ' ' + (n + '.').padEnd(4) + (desc ? text.padEnd(23) + desc : text);
        }
        function modelMenu({ selected = 1, current = 4, items = V2_ITEMS, hidden = 4, offset = 0, footer = SESSION_FOOTER } = {}) {
          return [EDGE, '   Select model', '   Switch between Claude models. Your pick becomes the default for new sessions.', '',
            ...items.map((label, i) => itemLine(offset + i + 1, label,
              { selected, current, up: i === 0 && offset > 0, down: i === items.length - 1 && hidden > 0 })),
            ...(hidden > 0 ? ['      … +' + hidden + ' models'] : []), '', '   ● High effort ←/→ to adjust', '', footer];
        }

        // Fußzeile der Rückfragen in Claude Code 2.1.335 (Messung des Leads am 2026-12-03, Abzug „Switch model?“); 2.1.310
        // und 2.1.309 zeigten keine.
        const CONFIRM_FOOTER_335 = '   Enter to confirm · Esc to cancel';
        // 2.1.353: wie 2.1.335, nur klein (Programmtext: „Enter to confirm“ 0×; gemessen für „Switch model?“ in M10 des
        // Leads am 2026-12-20, für „Change effort level?“ **Annahme** – 2.1.353 fragt dort mitten im Gespräch nicht mehr).
        const CONFIRM_FOOTER_353 = '   enter to confirm · esc to cancel';
        const withFooter = footer => (footer ? ['', footer] : []);

        // Rückfrage „Change effort level?“ (S9c: ohne Fußzeile „Esc to cancel“); extra = weitere umbrochene Zeilen;
        // footer = Fußzeile unter den Optionen (CONFIRM_FOOTER_335; für Effort angenommen wie beim Modell, nicht gemessen);
        // edge = Kante darüber (EDGE `▔`, seit 2.1.353 RULE `─`).
        function confirm(level, { yes = true, oneLine = false, extra = 0, footer = null, edge = EDGE } = {}) {
          const options = oneLine ? ['   ❯ 1. Yes, switch to ' + level + ' · 2. No, go back']
            : [(yes ? '   ❯ ' : '     ') + '1. Yes, switch to ' + level, (yes ? '     ' : '   ❯ ') + '2. No, go back'];
          return [edge, '   Change effort level?', '   Your next response will be slower and use more tokens', '',
            '   This conversation is cached for the current effort level. Switching to ' + level,
            '   means the full history gets re-read on your next message.', ...Array(extra).fill('   (umbrochen)'), '', ...options,
            ...withFooter(footer)];
        }

        // Rückfrage „Switch model?“ wie 2.1.310 (Abzug des Rauchtests; ohne Fußzeile, kein „Esc to cancel“). hook = Variante,
        // bei der ein PreModelSwitch-Hook des Nutzers fragt (Untertitel und Text des Hooks statt des Cache-Hinweises,
        // Programmtext 2.1.310); reason = Zeilen des Hook-Grunds (Claude kürzt ihn auf 7 Zeilen); wrap = Hinweis umbrochen
        // wie bei 84 Spalten; oneLine = beide Optionen in einer Zeile; footer = Fußzeile unter den Optionen wie 2.1.335;
        // edge = Kante darüber (EDGE `▔`, seit 2.1.353 RULE `─`, Messung M10 am 2026-12-20).
        function modelConfirm(name, { yes = true, hook = false, reason = null, wrap = false, oneLine = false, footer = null, edge = EDGE } = {}) {
          const hint = hook ? (reason || ['   Der Hook des Projekts möchte eine Bestätigung.'])
            : wrap ? ['   This conversation is cached for the current model. Switching to', '   ' + name + ' means the full history gets re-read on your next message.']
            : ['   This conversation is cached for the current model. Switching to ' + name + ' means the full history gets re-read', '   on your next message.'];
          const options = oneLine ? ['   ❯ 1. Yes, switch to ' + name + ' · 2. No, go back']
            : [(yes ? '   ❯ ' : '     ') + '1. Yes, switch to ' + name, (yes ? '     ' : '   ❯ ') + '2. No, go back'];
          return [edge, '   Switch model?', hook ? '   A PreModelSwitch hook asked you to confirm' : '   Your next response will be slower and use more tokens',
            '', ...hint, '', ...options, ...withFooter(footer)];
        }

        // Zitate der Rückfragen im Gesprächstext (etwa Claudes Antwort über einen Bildschirmabzug): eingerückt wie Claudes
        // Text; QUOTE_MODEL_EDGE sogar mit einer Kante ab Spalte 0 direkt über dem Kopf (schärfster Fall, nur die Box
        // darunter verrät das Zitat).
        const quoteModel = name => ['● Im Abzug steht:', '', '     Switch model?', '     Your next response will be slower and use more tokens', '',
          '     ❯ 1. Yes, switch to ' + name, '       2. No, go back'];
        const quoteEffort = level => ['● Im Abzug steht:', '', '     Change effort level?', '     Your next response will be slower and use more tokens', '',
          '     ❯ 1. Yes, switch to ' + level, '       2. No, go back'];
        const QUOTE_MODEL_EDGE = [EDGE, '   Switch model?', '   Your next response will be slower and use more tokens', '',
          '   ❯ 1. Yes, switch to Sonnet 5.5', '     2. No, go back'];

        // Ergebniszeilen wie 2.1.309 (Effort mit Anhang „: <Beschreibung>“, Modell ohne Backticks). Beschreibungen von
        // high und xhigh aus der Messung mit 2.1.309, die übrigen erfunden.
        const DESC = { low: 'Quick, straightforward implementation', medium: 'Balanced approach',
          high: 'Comprehensive implementation with extensive testing and documentation',
          xhigh: 'Deeper reasoning than high, just below maximum (on supported models)', max: 'Maximum capability' };
        const effortResult = level => '  ⎿  Set effort level to ' + level + ' (this session only): ' + DESC[level];
        const modelResult = name => '  ⎿  Set model to ' + name + ' for this session only';

        // Freigabedialog wie 2.1.309 (auf 80 Spalten gekürzt): Esc dort lehnt das Werkzeug ab, Enter gäbe
        // es frei, ↓ wählte „always allow“.
        const PERMISSION = [RULE, ' PowerShell command', ' Create empty file probe.txt in working directory', '╌'.repeat(W),
          ' New-Item -ItemType File -Path "probe.txt"', '╌'.repeat(W), ' Do you want to proceed?', ' ❯ 1. Yes',
          '   2. Yes, and always allow access to C:\\Temp\\c-lauf-s from this project', '   3. No', '',
          ' Esc to cancel · Tab to amend'];
        // **Annahme** für 2.1.353 (nicht gemessen): derselbe Dialog mit kleiner Fußzeile (Programmtext: „Esc to cancel“ 0×).
        const PERMISSION_353 = [...PERMISSION.slice(0, -1), ' esc to cancel · tab to amend'];

        // ---- Falsches Claude: Eingabezeile, Vorschlagsliste, Regler, Modellwahl, Rückfrage; Ergebnisse im Gesprächsteil ----
        // Hauptbildschirm (alternate false): das Gespräch steht über der Box und schiebt sie nach unten. Vollbildmodus
        // (alternate true, wie beim Owner): das Gespräch wächst von oben, Box bzw. Menü stehen unten.
        // Abweichungen: levels, models, window (Fenster der Modellwahl, Standard 9), selected/current (Nummern; die
        // Auswahl startet auf current), footer, commands (Vorschlagsliste, erster markiert), placeholder (grau),
        // ignoreArrows, jump (ein Pfeil springt zwei), arrowDelayMs, dropTyping (zeigt nur „/eff“), foreign (fremder Text),
        // silent (nach s ohne Ergebniszeile), sResult 'cancel' (s wirkt wie Esc), cap (Obergrenze), midConversation
        // (s → Rückfrage), confirmLevel, unknownAfterEnter (true | 'esc'), oldResult, history, listBelow (Vorschlagsliste
        // unter der Box statt darüber), cancelledFirst (nach s zuerst ein altes „Cancelled“, 400 ms später die Erfolgszeile).
        // effortFooter (Fußzeile des Reglers; s ohne „s for this session only“ ist ein Verstoß), ignoreS
        // (s ohne Wirkung in Regler und Modellwahl), confirmNo („No“ markiert; Enter dort geht zurück in den Regler),
        // ignoreConfirmEnter (Enter in der Rückfrage ohne Wirkung), escResult (Esc in Regler, Modellwahl, Rückfrage:
        // Standard schließt mit „⎿  Cancelled“ bzw. „⎿  Kept model as …“; 'stay' = Esc ohne Wirkung, 'silent' = schließt
        // ohne Zeile, 'late' = Zeile erst 400 ms später), listDelayMs (Vorschlagsliste erscheint erst so lange nach der
        // letzten getippten Taste), statusLines (Zeilen unter der Box statt „? for shortcuts“, z. B. die Statuszeile des
        // Nutzers; mit listBelow stehen sie zwischen Box und Liste).
        // headLostAfterS (mit ignoreS: nach s fehlt dem Regler die Kopfzeile „Effort“, die Fußzeile bleibt).
        // Modellwahl mit midConversation: s → Rückfrage „Switch model?“ (2.1.310) mit dem Namen der Auswahl bzw. confirmName;
        // Enter dort wechselt (mit confirmNo zurück in die Modellwahl, mit ignoreConfirmEnter ohne Wirkung), Esc führt
        // zurück in die Modellwahl (Rauchtest und Programmtext 2.1.310; escResult 'stay' = ohne Wirkung); confirmHook =
        // Rückfrage eines PreModelSwitch-Hooks (confirmReason = Zeilen seines Grunds), confirmWrap = Hinweis umbrochen,
        // confirmChanged = „Yes“ endet mit „⎿  The model changed while you were confirming; pick again“ (Programmtext
        // 2.1.310). Enter in der Rückfrage eines Hooks oder bei fremdem Namen ist ein Verstoß. confirmEscBack: Esc in der
        // Effort-Rückfrage führt zurück in den Regler (Programmtext 2.1.310) statt wie bisher angenommen mit „⎿  Cancelled“
        // zu schließen. menuEscResult 'stay': Esc in Regler und Modellwahl ohne Wirkung, Esc in der Rückfrage wirkt.
        // confirmFooter: beide Rückfragen mit der Fußzeile „Enter to confirm · Esc to cancel“ wie 2.1.335 (true) bzw. mit
        // dieser Fußzeile (Text, etwa CONFIRM_FOOTER_353). confirmEdge: Kante über beiden Rückfragen (Standard EDGE `▔`,
        // RULE `─` wie 2.1.353).
        // permission { on, place, delayMs, lines } – nach der ersten Taste `on` erscheint der Freigabedialog
        // (lines, Standard PERMISSION) statt des Bildschirms (place 'instead'), über ihm ('above') oder unter ihm ('below'); jede Taste
        // danach ist ein Verstoß (der Dialog hat den Fokus). markers (Marker des Reglers, 0 = nicht erkennbar),
        // unknownAfterEnter 'prompt' (Enter öffnet kein Menü, die leere Eingabezeile ist wieder da).
        // violations: Enter/Tab/fremde Tasten in Regler, Modellwahl, Rückfrage, Freigabedialog oder fremdem Bildschirm;
        // Enter in der Eingabezeile, das einen anderen als den getippten Befehl aus der Vorschlagsliste übernähme.
        const V2_MODELS = [...V2_ITEMS, 'Haiku 5.5', 'Haiku 4.5', 'Sonnet 5', 'Opus 5'];
        function fakeClaude(o = {}) {
          const levels = o.levels || EFFORT_LEVELS, models = o.models || V2_MODELS, win = o.window || 9;
          const footer = o.footer || SESSION_FOOTER, commands = o.commands || ['/effort', '/model', '/code-review'];
          const effortFooter = o.effortFooter || EFFORT_FOOTER;
          const confirmFooter = o.confirmFooter === true ? CONFIRM_FOOTER_335 : o.confirmFooter || null;
          const confirmEdge = o.confirmEdge || EDGE;
          const st = { mode: 'prompt', input: '', effort: o.effort || 'high', at: 0, sel: 0, off: 0, cur: (o.current || 4) - 1,
            ask: null, conv: (o.history || []).slice(), listAt: 0 };
          if (o.oldResult) st.conv.push('', '❯ /effort', effortResult(o.oldResult));
          const due = [], violations = [];
          let version = 0, cached = null, cachedVersion = -1;
          const nameOf = i => models[i].split('  ')[0];
          const say = (command, result) => st.conv.push('', '❯ ' + command, result);
          const toPrompt = () => { st.mode = 'prompt'; st.input = ''; };
          // Spätere Änderung des Bildschirms (nach Zeit sortiert, damit screen(now) sie in der richtigen Reihenfolge ausführt).
          const dueAt = (at, fn) => { due.push({ at, fn }); due.sort((a, b) => a.at - b.at); };
          const later = (now, fn) => { if (o.arrowDelayMs) dueAt(now + o.arrowDelayMs, fn); else fn(); };
          const listFor = input => input.startsWith('/') ? commands.filter(c => c.startsWith(input)) : [];
          const typed = now => { st.listAt = now + (o.listDelayMs || 0); if (o.listDelayMs) dueAt(st.listAt, () => {}); };
          // Esc in Regler, Modellwahl oder Rückfrage (escResult).
          function escape(now, command, line) {
            if (o.escResult === 'stay') return;
            toPrompt();
            if (o.escResult === 'silent') return;
            if (o.escResult === 'late') return dueAt(now + 400, () => say(command, line));
            say(command, line);
          }
          function moveModel(d) {
            const n = models.length;
            let s = st.sel + d;
            if (s < 0) { s = n - 1; st.off = Math.max(0, n - win); }
            else if (s >= n) { s = 0; st.off = 0; }
            else if (s < st.off) st.off = s;
            else if (s >= st.off + win) st.off = s - win + 1;
            st.sel = s;
          }
          function finishEffort(level, now = 0) {
            toPrompt();
            if (o.cancelledFirst) {
              say('/effort', '  ⎿  Cancelled');
              dueAt(now + 400, () => { st.effort = level; say('/effort', effortResult(level)); });
              return;
            }
            if (o.sResult === 'cancel') return say('/effort', '  ⎿  Cancelled');
            if (o.silent) { st.effort = level; return; }
            if (o.cap && EFFORT_LEVELS.indexOf(level) > EFFORT_LEVELS.indexOf(o.cap)) {
              st.effort = o.cap;
              return say('/effort', "  ⎿  Effort '" + level + "' exceeds the cap for Opus 5.5 set by your settings or organization; set to '" + o.cap + "' instead");
            }
            st.effort = level;
            say('/effort', effortResult(level));
          }
          function finishModel(i) {
            toPrompt();
            if (o.sResult === 'cancel') return say('/model', '  ⎿  Kept model as ' + nameOf(st.cur));
            if (o.silent) { st.cur = i; return; }
            st.cur = i;
            say('/model', modelResult(nameOf(i)));
          }
          function press(key, now = 0) {
            version++;
            if (st.dialog) { violations.push(key + ' im Freigabedialog'); return; }
            handle(key, now);
            if (o.permission && !st.dialogDue && key === o.permission.on) {
              st.dialogDue = true;
              dueAt(now + (o.permission.delayMs || 0), () => { st.dialog = o.permission.place; });
            }
          }
          function handle(key, now) {
            const bad = where => { violations.push(key + ' ' + where); };
            switch (st.mode) {
              case 'prompt': {
                if (key === 'Enter') {
                  const list = listFor(st.input);
                  const command = list.length ? list[0] : st.input;
                  if (command !== st.input) bad('auf fremdem Vorschlag ' + command);
                  if ((command === '/effort' || command === '/model') && o.unknownAfterEnter === 'prompt') return toPrompt();
                  if ((command === '/effort' || command === '/model') && o.unknownAfterEnter) { st.mode = 'unknown'; st.input = ''; return; }
                  if (command === '/effort') { st.mode = 'slider'; st.at = Math.max(0, levels.indexOf(st.effort)); st.input = ''; return; }
                  if (command === '/model') {
                    st.mode = 'model'; st.input = '';
                    st.sel = (o.selected || st.cur + 1) - 1;
                    st.off = Math.max(0, st.sel - win + 1);
                    return;
                  }
                  if (command) st.conv.push('', '❯ ' + command);
                  return toPrompt();
                }
                if (key === 'Backspace') { st.input = st.input.slice(0, -1); typed(now); return; }
                if (key.length === 1) {
                  if (o.foreign) { st.input = o.foreign; return; }
                  if (o.dropTyping && st.input.length >= 4) return;
                  st.input += key;
                  typed(now);
                }
                return;
              }
              case 'slider':
                if (key === 'ArrowLeft' || key === 'ArrowRight') {
                  if (o.ignoreArrows) return;
                  const d = (key === 'ArrowRight' ? 1 : -1) * (o.jump ? 2 : 1);
                  return later(now, () => { st.at = Math.min(levels.length - 1, Math.max(0, st.at + d)); });
                }
                if (key === 's') {
                  if (!/s for this session only|s to use this session only/.test(effortFooter)) return bad('im Regler ohne „s for this session only“');
                  if (o.ignoreS) { st.sPressed = true; return; }
                  const level = levels[st.at];
                  if (o.midConversation) { st.mode = 'confirm'; st.ask = o.confirmLevel || level; return; }
                  return finishEffort(level, now);
                }
                if (key === 'Escape') return o.menuEscResult === 'stay' ? undefined : escape(now, '/effort', '  ⎿  Cancelled');
                return bad('im Regler');
              case 'model':
                if (key === 'ArrowUp' || key === 'ArrowDown') {
                  if (o.ignoreArrows) return;
                  const d = (key === 'ArrowDown' ? 1 : -1) * (o.jump ? 2 : 1);
                  return later(now, () => moveModel(d));
                }
                if (key === 's' && footer.includes('s to use this session only')) {
                  if (o.ignoreS) return;
                  if (o.midConversation) { st.mode = 'modelConfirm'; st.askModel = o.confirmName || nameOf(st.sel); return; }
                  return finishModel(st.sel);
                }
                if (key === 'Escape') return o.menuEscResult === 'stay' ? undefined : escape(now, '/model', '  ⎿  Kept model as ' + nameOf(st.cur));
                return bad('in der Modellwahl');
              case 'confirm':
                if (key === 'Enter') {
                  if (o.ignoreConfirmEnter) return;
                  if (o.confirmNo) { st.mode = 'slider'; return; }   // „2. No, go back“: zurück in den Regler
                  return finishEffort(st.ask, now);
                }
                // Annahme (Prüfzeile 2a-M6): Esc schließt die Rückfrage wie den Regler mit „⎿  Cancelled“; mit confirmEscBack
                // wie im Programmtext 2.1.310 zurück in den Regler.
                if (key === 'Escape' && o.confirmEscBack) { if (o.escResult !== 'stay') st.mode = 'slider'; return; }
                if (key === 'Escape') return escape(now, '/effort', '  ⎿  Cancelled');
                return bad('in der Rückfrage');
              case 'modelConfirm':
                if (key === 'Enter') {
                  if (o.confirmHook) return bad('in der Rückfrage eines Hooks');
                  if (o.confirmNo) { st.mode = 'model'; return; }   // „2. No, go back“: zurück in die Modellwahl
                  if (st.askModel !== nameOf(st.sel)) return bad('in der Rückfrage mit fremdem Modell');
                  if (o.ignoreConfirmEnter) return;
                  if (o.confirmChanged) { toPrompt(); return say('/model', '  ⎿  The model changed while you were confirming; pick again'); }
                  return finishModel(st.sel);
                }
                if (key === 'Escape') { if (o.escResult !== 'stay') st.mode = 'model'; return; }
                return bad('in der Rückfrage');
              default:
                if (key === 'Escape' && o.unknownAfterEnter === 'esc') return toPrompt();
                return bad('im fremden Bildschirm');
            }
          }
          function render(now) {
            let dyn;
            if (st.mode === 'prompt') {
              const shown = now >= st.listAt ? listFor(st.input) : [];
              const list = shown.map((c, i) => (i ? '    ' : '  ❯ ') + c.padEnd(20) + 'Beschreibung');
              const line = st.input ? ['❯ ' + st.input, '']
                : o.placeholder ? ['❯ ' + o.placeholder, '  ' + 'd'.repeat(o.placeholder.length)] : ['❯ ', ''];
              const under = o.statusLines || ['  ? for shortcuts'];
              dyn = o.listBelow ? [RULE, line, RULE, ...(o.statusLines || []), ...list] : [...list, RULE, line, RULE, ...under];
            } else if (st.mode === 'slider') dyn = effortMenu(levels[st.at], { levels, footer: effortFooter, markers: o.markers ?? 1, head: !(o.headLostAfterS && st.sPressed) });
            else if (st.mode === 'model') {
              dyn = modelMenu({ items: models.slice(st.off, st.off + win), offset: st.off, selected: st.sel + 1, current: st.cur + 1,
                hidden: Math.max(0, models.length - st.off - win), footer });
            } else if (st.mode === 'confirm') dyn = confirm(st.ask, { yes: !o.confirmNo, footer: confirmFooter, edge: confirmEdge });
            else if (st.mode === 'modelConfirm') {
              dyn = modelConfirm(st.askModel, { yes: !o.confirmNo, hook: !!o.confirmHook, reason: o.confirmReason || null, wrap: !!o.confirmWrap,
                footer: confirmFooter, edge: confirmEdge });
            }
            else dyn = ['   Etwas ganz anderes', o.unknownAfterEnter === 'esc' ? '   Esc to cancel' : ''];
            const dialog = (o.permission && o.permission.lines) || PERMISSION;
            if (st.dialog === 'instead') dyn = dialog;
            else if (st.dialog === 'above') dyn = [...dialog, ...dyn];
            else if (st.dialog === 'below') dyn = [...dyn, ...dialog];
            if (!o.alternate) return screen([...st.conv, ...dyn]);
            const room = H - dyn.length;
            const lines = room > 0 ? st.conv.slice(Math.max(0, st.conv.length - room)) : [];
            while (lines.length < room) lines.push('');
            return screen([...lines, ...dyn], { alternate: true });
          }
          return {
            violations,
            press,
            screen(now = 0) {
              while (due.length && due[0].at <= now) { due.shift().fn(); version++; }
              if (cachedVersion !== version) { cached = render(now); cachedVersion = version; }
              return cached;
            },
            state: () => ({ mode: st.mode, input: st.input, effort: st.effort, model: nameOf(st.cur) }),
          };
        }

        // startSwitch, dann alle 50 ms stepSwitch mit claude.screen(); jede Taste an claude.press. Ende bei status ≠ running
        // oder nach 20 s. takeOverAt = Taste, nach der die nächste Runde takeOverSwitch statt stepSwitch ruft; spentMs =
        // so viel Zeit hat die Folge schon verbraucht (startedAt früher, für die Gesamtzeitgrenze in späten Phasen).
        function drive(request, claude, { takeOverAt = null, spentMs = 0 } = {}) {
          let now = 10000;
          const start = now, keys = [];
          const send = ks => { for (const k of ks) { keys.push(k.key); claude.press(k.key, now); } };
          let step = startSwitch(request, claude.screen(now), now);
          send(step.keys);
          let run = spentMs ? { ...step.run, startedAt: step.run.startedAt - spentMs } : step.run;
          while (run.status === 'running' && now - start < 20000) {
            now += SWITCH_TICK_MS;
            if (takeOverAt !== null && keys.includes(takeOverAt)) { step = takeOverSwitch(run); send(step.keys); run = step.run; break; }
            step = stepSwitch(run, claude.screen(now), now);
            send(step.keys);
            run = step.run;
          }
          eq(claude.violations, [], 'keine verbotene Taste in Claudes Menüs (' + request.kind + ' → ' + request.target + ')');
          return { keys, run, now, elapsed: now - start, claude };
        }

        // ---- Messung mit Claude Code 2.1.309, 131 × 39, Vollbildmodus (Alternativbildschirm). Zeilen wörtlich aus den Abzügen;
        // Marken nur, wo die Regeln sie lesen (d); farbige Zellen tragen keine Marke (die Regeln lesen keine Farbe). ----
        const SW = 131, SH = 39;
        const LINE = '─'.repeat(SW), TOP = '▔'.repeat(SW);
        function real(rowsByY) {
          const lines = [];
          for (let y = 0; y < SH; y++) lines.push(rowsByY[y] === undefined ? '' : rowsByY[y]);
          return screen(lines, { alternate: true, rows: SH, cols: SW });
        }
        const head = effort => ({ 1: ' ▐▛███▛█   Claude Code v2.1.309',
          2: '▝▜██████▀  Haiku 5.5' + (effort ? ' with ' + effort + ' effort' : '') + ' · Claude Max',
          3: ' ▝▝   ▝▝   ~\\AppData\\Local\\Temp\\Cockpit Prüfung\\c-lauf-s' });
        const shown = text => ({ 33: sp(129 - text.length) + text });   // Effort-Anzeige rechts über der Box
        const box = (ctx = '  ctx - | git: -', mode = '  ⏸ manual mode on · ← 1 agent') => ({ 34: LINE, 35: '❯', 36: LINE, 37: ctx, 38: mode });
        const CTX = '  ctx 55,9k/1M (6%) | git: -', MANUAL = '  ⏸ manual mode on';
        const NBSP = ' ';   // 2.1.309: nach ❯ steht in der Eingabezeile mit Text ein geschütztes Leerzeichen
        const TALK = {
          6: '❯ /effort', 7: '  ⎿  Set effort level to high (this session only): Comprehensive implementation with extensive testing and documentation',
          9: '❯ /effort', 10: '  ⎿  Cancelled',
          12: '❯ /model', 13: '  ⎿  Set model to Haiku 5.5 for this session only',
          15: '❯ /model', 16: '  ⎿  Kept model as Haiku 5.5',
          18: '❯ Sag nur ok.', 20: '● ok', 22: '✻ Cooked for 3s · done 20:10',
          24: '❯ /effort', 25: '  ⎿  Set effort level to xhigh (this session only): Deeper reasoning than high, just below maximum (on supported models)',
        };
        const talk = last => Object.fromEntries(Object.entries(TALK).filter(([y]) => Number(y) <= last));
        const REVIEW = '    /code-review' + sp(40) + '3 free /ultrareview · Review the current diff or a PR for bugs and';
        const LIST_EFFORT = { 31: '  ❯ /effort' + sp(45) + 'Set effort level for model usage', 32: REVIEW, 33: sp(56) + 'cleanups' };
        const LIST_MODEL = { 29: '  ❯ /model' + sp(46) + 'Set the AI model for Claude Code (currently Haiku 5.5)',
          30: '    /auto-mode-setup' + sp(36) + 'Teach auto mode about your environment, plus optional rule tweaks', 31: REVIEW,
          32: sp(56) + 'cleanups', 33: '    /update-config' + sp(38) + 'Change settings: hooks, permissions, environment variables' };
        const SCALE = sp(35) + 'low' + sp(5) + 'medium' + sp(5) + 'high' + sp(5) + 'xhigh' + sp(6) + 'max' + sp(6) + 'Tab to toggle';
        const slider = (marker, hint) => ({ 28: TOP, 29: '   Effort', 31: sp(35) + 'Faster' + sp(29) + 'Smarter',
          32: sp(35) + '─'.repeat(marker - 35) + '▲' + '─'.repeat(76 - marker) + sp(6) + 'Ultracode  off', 33: SCALE, 35: hint,
          38: '   ←/→ to adjust · Enter to confirm · s for this session only · Esc to cancel' });
        const DEFAULT_HINT = sp(49) + 'The default effort for this model';
        const cost = x => sp(42) + '~' + x + 'x the estimated cost of medium (the default)';
        // Modelle der Liste in der Messung (1–10 gesehen); 11–13 hinter „… +3 models“ nicht gesehen, Namen erfunden.
        const MODELS_S = ['Default (recommended)  Opus 5.5 · Best for everyday, complex tasks', 'Opus 5.5  For complex work and everyday tasks',
          'Fable 5.1  For your toughest challenges', 'Sonnet 5.5  Most efficient for simpler tasks', 'Haiku 5.5  Fastest for quick answers',
          'Haiku 4.5  Fastest for quick answers', 'Sonnet 5  Efficient for routine tasks', 'Opus 5  Best for everyday, complex tasks',
          'Fable 5  Most capable for your hardest and longest-running tasks', 'Opus 4.8  Best for everyday, complex tasks',
          'Sonnet 4.6  Erfunden', 'Haiku 4  Erfunden', 'Opus 4.1  Erfunden'];
        function picker(first, selected, hidden, effortLine) {
          const rows = { 18: TOP, 19: '   Select model',
            20: '   Switch between Claude models. Your pick becomes the default for new sessions. For other/previous model names, specify with',
            21: '   --model.' };
          for (let i = 0; i < 9; i++) {
            const n = first + i;
            rows[23 + i] = itemLine(n, MODELS_S[n - 1], { selected, current: 5, up: i === 0 && first > 1, down: i === 8 && hidden > 0 });
          }
          return { ...rows, 32: '      … +' + hidden + ' models', 34: effortLine, 36: '   Use /fast to turn on Fast mode (Opus 5.5).', 38: SESSION_FOOTER };
        }
        const S1 = real({ ...head(), ...shown('◐ medium · /effort'), ...box(), 35: ['❯' + NBSP + 'Try "fix lint errors"', '  ' + 'd'.repeat(21)] });
        const S2 = real({ ...head(), ...LIST_EFFORT, ...box(undefined, MANUAL), 35: '❯' + NBSP + '/effort' });
        const S3 = real({ ...head(), ...slider(45, DEFAULT_HINT) });
        const S4a = real({ ...head(), ...slider(55, cost('1.9')) });
        const S4b = real({ ...head('high'), ...talk(7), ...shown('● high · /effort'), ...box() });
        const S5a = real({ ...head('high'), ...talk(7), ...LIST_EFFORT, ...box(undefined, MANUAL), 35: '❯' + NBSP + '/effort' });
        const S5b = real({ ...head('high'), ...talk(7), ...slider(55, cost('1.9')) });
        const S5c = real({ ...head('high'), ...talk(10), ...shown('● high · /effort'), ...box() });
        const S6a = real({ ...head('high'), ...talk(10), ...LIST_MODEL, ...box(undefined, MANUAL), 35: '❯' + NBSP + '/model' });
        const S6b = real({ ...head('high'), ...talk(10), ...picker(1, 5, 4, '   ● High effort ←/→ to adjust') });
        const S6c5 = real({ ...head('high'), ...talk(10), ...picker(2, 10, 3, '   ● High effort (default) ←/→ to adjust') });
        const S6d = real({ ...head('high'), ...talk(10), ...picker(2, 5, 3, '   ● High effort ←/→ to adjust') });
        const S6e = real({ ...head('high'), ...talk(13), ...shown('● high · /effort'), ...box() });
        const S7b = real({ ...head('high'), ...talk(16), ...shown('● high · /effort'), ...box() });
        const S8b = real({ ...head('high'), ...talk(22), ...box(CTX) });
        const S9a = real({ ...head('high'), ...talk(22), ...slider(55, cost('1.9')) });
        const S9b = real({ ...head('high'), ...talk(22), ...slider(65, cost('3.9')) });
        const S9c = real({ ...head('high'), ...talk(22), 29: TOP, 30: '   Change effort level?',
          31: '   Your next response will be slower and use more tokens',
          33: '   This conversation is cached for the current effort level. Switching to xhigh means the full history gets re-read on your next',
          34: '   message.', 36: '   ❯ 1. Yes, switch to xhigh', 37: '     2. No, go back' });
        const S9d = real({ ...head('xhigh'), ...talk(25), ...shown('◉ xhigh · /effort'), ...box(CTX) });
        // S10b: Freigabedialog statt der Eingabebox (Abzug abzug-S10b-dialog.json, Zeilen 2–38 wörtlich).
        const S10b = real({ 2: '❯ /model', 3: '  ⎿  Kept model as Haiku 5.5', 5: '❯ Sag nur ok.', 7: '● ok', 9: '✻ Cooked for 3s · done 20:10',
          11: '❯ /effort', 12: TALK[25], 14: '❯ Führe mit dem PowerShell-Werkzeug Get-Date aus.', 16: '  Ran 1 shell command',
          18: '● Die aktuelle Zeit lautet Freitag, 23. Oktober 2026, 20:12:11.', 20: '✻ Brewed for 5s · done 20:12',
          22: '❯ Lege mit dem PowerShell-Werkzeug per New-Item die leere Datei probe.txt an.',
          24: '  Creating empty file probe.txt in working directory', 25: '  ⎿  $ New-Item -ItemType File -Path "probe.txt"',
          27: LINE, 28: ' PowerShell command', 29: ' Create empty file probe.txt in working directory', 30: '╌'.repeat(SW),
          31: ' New-Item -ItemType File -Path "probe.txt"', 32: '╌'.repeat(SW), 33: ' Do you want to proceed?', 34: ' ❯ 1. Yes',
          35: '   2. Yes, and always allow access to C:\\Users\\x\\AppData\\Local\\Temp\\Cockpit Prüfung\\c-lauf-s from this project',
          36: '   3. No', 38: ' Esc to cancel · Tab to amend' });
        // ---- Messung mit Claude Code 2.1.310 (Rauchtest des Leads, 2026-10-24): Modellwechsel Haiku → Sonnet mitten im
        // Gespräch, 131 × 39, Vollbildmodus; Zeilen wörtlich aus den Textabzügen (ohne Zellmarken). M1 leere Eingabezeile,
        // M2 „/model“ mit Vorschlagsliste, M3 Modellwahl (Haiku), M4 nach ↑ (Sonnet), M5 Rückfrage nach s, M6 nach „Yes“
        // (Ergebniszeile wie nach /clear gemessen). N1: Rückfrage bei 84 Spalten mit umbrochenem Hinweis (Ziel Standard). ----
        const head310 = { 1: ' ▐▛███▛█   Claude Code v2.1.310', 2: '▝▜██████▀  Haiku 5.5 with low effort · Claude Max',
          3: ' ▝▝   ▝▝   ~\\AppData\\Local\\Temp\\Cockpit Prüfung\\2a-cdp' };
        const TALK310 = { 6: '❯ /effort', 7: '  ⎿  Set effort level to low (this session only): Quick, straightforward implementation with minimal overhead',
          9: '❯ Sag nur ok.', 11: '● Ok.', 13: '✻ Cogitated for 2s · done 9:29', 15: '❯ /model', 16: '  ⎿  Kept model as Haiku 5.5' };
        const box310 = (text = '') => ({ 34: LINE, 35: '❯ ' + text, 36: LINE, 37: '  ctx 56,1k/1M (6%) | git: -', 38: '  ⏸ manual mode on' });
        const picker310 = selected => {
          const rows = { 18: TOP, 19: '   Select model',
            20: '   Switch between Claude models. Your pick becomes the default for new sessions. For other/previous model names, specify with',
            21: '   --model.', 32: '      … +4 models', 34: '   ○ Low effort ←/→ to adjust', 36: '   Use /fast to turn on Fast mode (Opus 5.5).',
            38: '   Enter to set as default · s to use this session only · Esc to cancel' };
          for (let i = 0; i < 9; i++) rows[23 + i] = itemLine(i + 1, MODELS_S[i], { selected, current: 5, down: i === 8 });
          return rows;
        };
        const M1 = real({ ...head310, ...TALK310, ...box310() });
        const M2 = real({ ...head310, ...TALK310, ...box310('/model'),
          29: '  ❯ /model' + sp(46) + 'Set the AI model for Claude Code (currently Haiku 5.5)',
          30: '    /auto-mode-setup' + sp(36) + 'Teach auto mode about your environment, plus optional rule tweaks', 31: REVIEW,
          32: sp(56) + 'cleanups', 33: '    /update-config' + sp(38) + 'Change settings: hooks, permissions, environment variables' });
        const M3 = real({ ...head310, ...TALK310, ...picker310(5) });
        const M4 = real({ ...head310, ...TALK310, ...picker310(4) });
        const M5 = real({ ...head310, ...TALK310, 29: TOP, 30: '   Switch model?                ',
          31: '   Your next response will be slower and use more tokens',
          33: '   This conversation is cached for the current model. Switching to Sonnet 5.5 means the full history gets re-read on your next',
          34: '   message.', 36: '   ❯ 1. Yes, switch to Sonnet 5.5', 37: '     2. No, go back' });
        const M6 = real({ ...head310, ...TALK310, 18: '❯ /model', 19: '  ⎿  Set model to Sonnet 5.5 for this session only',
          33: sp(114) + '○ low · /effort', 34: LINE, 35: '❯ ', 36: LINE, 37: '  ctx 56,1k/1M (6%) | git: -', 38: '  ⏸ manual mode on' });
        const NW = 84;
        const N1 = screen(Array.from({ length: SH }, (_, y) => ({
          0: '  ⎿  Set effort level to xhigh (this session only): Deeper reasoning than high, just',
          1: '     below maximum (on supported models)', 3: '❯ /effort', 4: '  ⎿  Cancelled',
          28: '✻ Crunched for 18s · done 9:37', 29: '▔'.repeat(NW), 30: '   Switch model?                ',
          31: '   Your next response will be slower and use more tokens',
          33: '   This conversation is cached for the current model. Switching to Opus 5.5 ',
          34: '   (default) means the full history gets re-read on your next message.',
          36: '   ❯ 1. Yes, switch to Opus 5.5 (default)', 37: '     2. No, go back' })[y] ?? ''), { alternate: true, rows: SH, cols: NW });
        const REAL = { S1, S2, S3, S4a, S4b, S5a, S5b, S5c, S6a, S6b, S6c5, S6d, S6e, S7b, S8b, S9a, S9b, S9c, S9d, S10b, M1, M2, M3, M4, M5, M6, N1 };
        const MENUS = ['S3', 'S4a', 'S5b', 'S6b', 'S6c5', 'S6d', 'S9a', 'S9b', 'M3', 'M4'];
        const DIALOGS = ['S10b'];

        // Spielt Abzüge nach: auf eine Tastenfolge (Tasten mit Leerzeichen getrennt) hin wechselt der Bildschirm wie in
        // der Messung; sonst bleibt er stehen. Enter oder Tab in Regler oder Modellwahl und jede Taste im Freigabedialog zählen
        // als Verstoß.
        function replay(start, steps) {
          let current = start, pending = [];
          const violations = [];
          return {
            violations,
            screen: () => REAL[current],
            press(key) {
              if (MENUS.includes(current) && (key === 'Enter' || key === 'Tab')) violations.push(key + ' in ' + current);
              if (DIALOGS.includes(current)) violations.push(key + ' in ' + current);
              pending.push(key);
              const hit = steps.find(([from, keys]) => from === current && keys === pending.join(' '));
              if (hit) { current = hit[2]; pending = []; }
            },
          };
        }

        // ---- Sitzungswechsel (Plan Unendlich-Sitzung Teil 1, Task 9): Vorlagen aus den Rohdaten der Messung M3/M5 (Abzüge
        // screen-C1-1-getippt und screen-C1-2-vor-enter, Claude Code 2.1.337, 316 Spalten): Vorschlagszeile
        // „  ❯ /clear“ mit der Beschreibung ab Spalte 59, direkt über der oberen Linie; Eingabezeile „❯ /clear“; Statuszeile
        // „  ctx 51,9k/1M (13%) | git: -“ und Fußzeile „  ⏸ manual mode on · 1 shell, 1 monitor“ unter der Box. Die Rohdateien
        // liegen nicht im Repository, die Tests lesen keine Dateien. **Annahme** (nicht in den Rohdaten): alles, was die Tests
        // zusätzlich bauen – zweite markierte Zeile der Liste, Vim-Hinweiszeile, umbrochene Eingabe, Dialog statt Box. ----
        const SW_LIST_CLEAR = '  ❯ /clear' + sp(49) + 'Start a new session with empty context; loops carry over, and the old one stays in /resume';
        const SW_LIST_CLEAR_ALL = '  ❯ /clear-all' + sp(45) + 'Annahme: zweite markierte Zeile';
        const SW_CTX = '  ctx 51,9k/1M (13%) | git: -';
        const SW_FOOT = '  ⏸ manual mode on · 1 shell, 1 monitor';
        const SW_TALK = ['● OK', '', '✻ Churned for 1s · done 11:16 · 1 shell, 1 monitor still running', ''];
        // Bildschirm mit Eingabebox wie in der Messung: `typed` in der Eingabezeile (marks = Zellmarken ab Spalte 2), `list` über
        // der oberen Linie, `lines` = Zeilen der Eingabe (statt typed, z. B. umbrochen), `below` = Zeilen unter der Fußzeile.
        function swScreen(typed = '', { list = [], marks = '', lines = null, below = [] } = {}) {
          const input = lines || [['❯' + (typed ? ' ' + typed : ''), '  ' + marks]];
          return screen([...SW_TALK, ...list, RULE, ...input, RULE, SW_CTX, SW_FOOT, ...below], { alternate: true, cols: 160 });
        }

        """;
}
