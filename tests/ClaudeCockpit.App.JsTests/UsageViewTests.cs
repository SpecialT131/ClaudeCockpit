// UsageViewTests.cs – Tests für usage-view.js (Inhalt des Reiters „Nutzung“) an einem Schein-DOM
// Zweck: alle Abschnitte in der Reihenfolge des Entwurfs,
//        Kopf mit Zuwachs („+4 % seit 10:12“), Suche über alle Listen, „groß“ als .file-tag und „≈“, der Hinweis ohne
//        /context und die Zahlen mit /context, „wird nachgelesen …“,
//        Hook-Rückfall als „–“, Dateimenü (Liste usage) an Zeilen mit Pfad, „Zusammenfassung kopieren“ → clipboard-write,
//        Bildlauf über scrollWithin, Ruhe (unveränderte Abschnitte bleiben, Bericht wartet unter der Maus), Fokus beim
//        Neuaufbau, Esc im Suchfeld, Quelltext ohne innerHTML und scrollIntoView. Zeitzone Europe/Berlin, „jetzt“ ist
//        Di 2026-11-10 11:43 (Ortszeit). Knopf „dock“ in der Suchzeile und currentSection.
//        Seit 2026-11-13 misst der Test langer Listen Arbeit (erzeugte Knoten) und Wachstum statt absoluter Wanduhrzeit.
// Stand: 2026-12-09
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class UsageViewTests
{
    private const string FakeDom = """
        class FakeText {
          constructor(t) { this.data = String(t); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          contains(other) { return other === this; }
        }
        const scrolled = [];
        // Zeitgeber (Entprellen der Suche, 150 ms): advance(ms) lässt fällige Zeitgeber laufen
        const timers = [];
        let clock = 0;
        globalThis.setTimeout = (fn, ms) => { const t = { fn, at: clock + ms }; timers.push(t); return t; };
        globalThis.clearTimeout = t => { const i = timers.indexOf(t); if (i >= 0) timers.splice(i, 1); };
        const advance = ms => { clock += ms; for (const t of timers.filter(x => x.at <= clock)) { timers.splice(timers.indexOf(t), 1); t.fn(); } };
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = ''; this.value = '';
            this.scrollTop = 0; this.scrollHeight = 0; this.clientHeight = 0; this.rect = null;
            this.styles = {}; this.style = { setProperty: (k, v) => { this.styles[k] = v; } };
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { const p = this.parentNode; return p ? p.childNodes[p.childNodes.indexOf(this) + 1] ?? null : null; }
          insertBefore(node, ref) {
            if (node.parentNode) node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) { if (c.contains(document.activeElement)) document.activeElement = document.body; c.parentNode = null; }
            this.childNodes = [];
            this.append(...nodes);
          }
          remove() { if (this.parentNode) { this.parentNode.childNodes.splice(this.parentNode.childNodes.indexOf(this), 1); this.parentNode = null; } }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ type, target: this, prevented: false, preventDefault() { this.prevented = true; }, stopPropagation() {} }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          focus() { document.activeElement = this; }
          select() {}
          getBoundingClientRect() { return this.rect ?? { top: 0, left: 0, right: 0, bottom: 0 }; }
          scrollIntoView(options) { scrolled.push([this, options]); }
          get classList() {
            const self = this;
            return { contains: c => self.className.split(' ').includes(c) };
          }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const byTag = (root, tag) => walk(root, n => n.tagName === tag);
        const section = (root, id) => walk(root, n => n.tagName === 'SECTION' && n.dataset.section === id)[0];
        const rowsOf = (root, id) => byTag(section(root, id), 'TR').filter(tr => tr.parentNode.tagName === 'TBODY');
        const cellText = tr => byTag(tr, 'TD').map(td => td.textContent);

        const now = Date.parse('2026-11-10T11:43:00+01:00');
        const bars = {
          windows: [{ name: 'seven_day', percent: 58, resetsAt: '2026-11-13T16:00:00+01:00', at: '2026-11-10T11:43:00+01:00',
                      firstPercent: 54, firstAt: '2026-11-10T10:12:00+01:00' }],
          context: { tokens: 62000, windowSize: 200000, percent: 31, at: '2026-11-10T11:43:00+01:00' },
          forwarding: true, forwardingNote: null };
        const mkReport = extra => ({
          top: [
            { kind: 'read', name: 'spezifikation.md', path: 'C:\\p\\docs\\spezifikation.md', totalTokens: 360000, tokensPerLoad: 40000, count: 9, big: true, approx: true },
            { kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 117600, tokensPerLoad: 9800, count: 12, big: false, approx: false },
          ],
          agents: [
            { group: 'Hauptsitzung', kind: 'main', runs: 1, models: ['opus'], new: 210000, cached: 3100000, share: 0.41 },
            { group: 'code-reviewer', kind: 'subagent', runs: 4, models: ['opus'], new: 165000, cached: 1900000, share: 0.32 },
            { group: 'review-team', kind: 'teammate', runs: 1, models: ['sonnet'], new: 1000, cached: 2000, share: 0.01 },
          ],
          instructions: [
            { path: 'C:\\p\\CLAUDE.md', count: 12, by: [], reasons: ['Start', '/compact'], tokensPerLoad: 9800, approx: false, big: false,
              kinds: ['Project', 'User'], triggers: ['C:\\p\\src\\a.cs', 'C:\\p\\src\\sehr\\langer\\ordner\\b.cs'] },
            { path: 'C:\\p\\regeln_\\rules\\tests.md', count: 3, by: [], reasons: ['Regel'], tokensPerLoad: 600, approx: true, big: false, kinds: [], triggers: [] },
          ],
          reads: [
            { path: 'C:\\p\\docs\\spezifikation.md', count: 9, by: [{ group: 'code-reviewer', count: 4 }, { group: 'Hauptsitzung', count: 2 }],
              reasons: [], tokensPerLoad: 40000, approx: true, big: true },
            { path: 'C:\\p\\src\\AgentTracker.cs', count: 5, by: [{ group: 'code-reviewer', count: 5 }], reasons: [], tokensPerLoad: 12000, approx: true, big: true },
          ],
          context: { last: null, lastAt: null, skillNames: ['review', 'init'], mcpServerNames: ['github'] },
          charsPerToken: 2, calibrated: false, hookFallback: false, ...extra });
        const sent = [];
        const notices = [];
        const menus = [];
        const fileMenu = { show: (row, place) => { menus.push([row, place]); return true; } };
        const setup = () => {
          const root = new FakeElement('section');
          const view = createUsageView(root, { send: (t, f) => sent.push([t, f]), fileMenu, notice: t => notices.push(t), now: () => now });
          return { root, view, search: one(root, 'usage-search__input'), scroll: one(root, 'usage-scroll') };
        };
        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-view.js", "usage-summary.js", "usage-format.js", "icons.js")
            .Check(FakeDom + body);

    [Fact]
    public void Zeigt_alle_Abschnitte_in_Reihenfolge() => Check("""
        const { root, view, scroll } = setup();
        view.setBars(bars);
        view.update(mkReport(), false);
        eq(scroll.childNodes.map(n => n.className.split(' ')[0]),
           ['usage-search', 'usage-head', 'usage-note', 'usage-section', 'usage-section', 'usage-section', 'usage-section', 'usage-section', 'usage-foot'],
           'Suche, Kopf, Hinweis, fünf Abschnitte, Fuß');
        eq(byTag(root, 'H3').map(h => h.textContent),
           ['Größte Posten', 'Nach Agentenart', 'Dateien – von Claude selbst geladen', 'Dateien – mit Read gelesen', 'Kontext (wie /context)'], 'Überschriften');
        eq(rowsOf(root, 'top').map(cellText)[1], ['Anweisung', 'CLAUDE.md', '12×', '10k', '118k'], 'Zeile „Größte Posten“');
        eq(rowsOf(root, 'agents').map(cellText).map(c => c.slice(0, 5)),
           [['Hauptsitzung', '–', 'opus', '210k', '3,1M'], ['code-reviewer', '4', 'opus', '165k', '1,9M'], ['review-team Teammate', '1', 'sonnet', '1k', '2k']], 'Agentenarten');
        eq(cellText(rowsOf(root, 'agents')[0])[5], '41 %', 'Anteil');
        eq(cellText(rowsOf(root, 'instructions')[0]), ['C:\\p\\CLAUDE.md', '12×', 'Project, User', 'Start, /compact',
           'C:\\p\\src\\a.cs, C:\\p\\src\\sehr\\langer\\ordner\\b.cs', '10k'], 'geladene Dateien mit Art und Auslöser');
        eq(cellText(rowsOf(root, 'instructions')[1]).slice(2, 5), ['–', 'Regel', '–'], 'ohne Art und Auslöser: „–“');
        eq(cellText(rowsOf(root, 'reads')[0]), ['C:\\p\\docs\\spezifikation.md', '9×', 'code-reviewer 4, Hauptsitzung 2', '≈ 40k groß'], 'gelesene Dateien');
        eq(byTag(root, 'BUTTON').filter(b => b.className === 'button usage-copy').map(b => b.textContent), ['Zusammenfassung kopieren'], 'Knopf im Fuß');
        """);

    [Fact]
    public void Kopf_mit_Zuwachs_seit() => Check("""
        const { root, view } = setup();
        view.setBars(bars);
        const head = one(root, 'usage-head').textContent;
        eq(head.includes('Woche 58 % (+4 % seit 10:12 · neu Fr 16:00 · Stand 11:43)'), true, 'Woche mit Zuwachs seit: ' + head);
        eq(head.includes('Kontext 31 % (62k von 200k · Stand 11:43)'), true, 'Kontext mit Belegung: ' + head);
        view.setBars({ ...bars, windows: [{ ...bars.windows[0], firstAt: null }] });
        eq(one(root, 'usage-head').textContent.includes('seit'), false, 'ohne erste Zeit kein Zuwachs');
        view.setBars({ ...bars, windows: [{ ...bars.windows[0], firstPercent: 70 }] });
        eq(one(root, 'usage-head').textContent.includes('+'), false, 'nach einer Rücksetzung (Rückgang) kein Zuwachs');
        view.setBars(null);
        eq(one(root, 'usage-head').textContent.startsWith('Woche –'), true, 'ohne Daten Strich, nie 0 %');
        """);

    [Fact]
    public void Suche_filtert_alle_Listen() => Check("""
        const { root, view, search } = setup();
        view.update(mkReport({ context: { last: { model: 'opus', usedTokens: 62000, windowTokens: 200000, categories: [{ name: 'System prompt', tokens: 8000, approx: false }],
          memoryFiles: [{ name: 'C:\\p\\CLAUDE.md', detail: 'Project', tokens: 9800, approx: false }], skills: [{ name: 'review', detail: 'Plugin', tokens: 300, approx: false }],
          mcpServers: [], customAgents: [] }, lastAt: '2026-11-10T11:40:00+01:00', skillNames: [], mcpServerNames: [] } }), false);
        search.value = 'SPEZIFIK';
        search.fire('input'); advance(150);
        eq(rowsOf(root, 'top').map(r => cellText(r)[1]), ['spezifikation.md'], 'Größte Posten: Teil des Pfads, Groß-/Kleinschreibung egal');
        eq(rowsOf(root, 'reads').map(r => cellText(r)[0]), ['C:\\p\\docs\\spezifikation.md'], 'gelesene Dateien');
        eq(rowsOf(root, 'instructions').length, 0, 'geladene Dateien: keine Treffer');
        eq(section(root, 'instructions').textContent.includes('Keine Treffer.'), true, 'Hinweis statt leerer Tabelle');
        eq(rowsOf(root, 'agents').length, 0, 'Agentenarten');
        eq(one(root, 'usage-search__count').textContent, '2 Treffer', 'Zahl der Treffer');
        search.value = 'code-rev';
        search.fire('input'); advance(150);
        eq([rowsOf(root, 'agents').length, rowsOf(root, 'reads').length, rowsOf(root, 'top').length], [1, 2, 0], 'nach Agentenart und „von“ in den Lesezeilen');
        search.value = 'claude.md';
        search.fire('input'); advance(150);
        eq([rowsOf(root, 'top').length, rowsOf(root, 'instructions').length, rowsOf(root, 'context').length], [1, 1, 1], 'auch die Memory-Dateien aus /context');
        search.value = '';
        search.fire('input'); advance(150);
        eq([rowsOf(root, 'top').length, rowsOf(root, 'agents').length, one(root, 'usage-search__count').textContent], [2, 3, ''], 'leere Suche zeigt alles');
        """);

    [Fact]
    public void Gross_und_ungefaehr_markiert() => Check("""
        const { root, view } = setup();
        view.update(mkReport(), false);
        const first = rowsOf(root, 'top')[0];
        const sizeCell = byTag(first, 'TD')[3];
        eq(sizeCell.textContent, '≈ 40k groß', 'ungefähr und groß');
        eq(byClass(sizeCell, 'file-tag').map(t => t.textContent), ['groß'], 'Marke „groß“ als .file-tag (Text, nicht nur Farbe)');
        eq(cellText(first)[4], '≈ 360k', 'insgesamt ungefähr');
        const exact = byTag(rowsOf(root, 'top')[1], 'TD')[3];
        eq([exact.textContent, byClass(exact, 'file-tag').length], ['10k', 0], 'genaue Größe ohne ≈ und ohne Marke');
        """);

    [Fact]
    public void Hook_Rueckfall_zeigt_Strich_nie_null() => Check("""
        const { root, view } = setup();
        view.update(mkReport({ hookFallback: true,
          instructions: [{ path: 'C:\\p\\CLAUDE.md', count: 2, by: [], reasons: ['Start'], tokensPerLoad: 0, approx: true, big: false }],
          top: [{ kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 0, tokensPerLoad: 0, count: 2, big: false, approx: true }] }), false);
        eq(cellText(rowsOf(root, 'instructions')[0]), ['C:\\p\\CLAUDE.md', '2×', '–', 'Start', '–', '–'], 'Liste: –');
        eq(cellText(rowsOf(root, 'top')[0]), ['Anweisung', 'CLAUDE.md', '2×', '–', '–'], 'Größte Posten: – für je Ladung und insgesamt');
        eq(section(root, 'instructions').textContent.includes('unbekannt'), true, 'Hinweis zur Quelle');
        """);

    [Fact]
    public void Ohne_context_Hinweis() => Check("""
        const { root, view } = setup();
        view.setBars(bars);
        view.update(mkReport(), false);
        const text = section(root, 'context').textContent;
        eq(text.includes('Genaue Zahlen nach /context (die Ausgabe geht ins Gespräch, ≈ 1 100 Token).'), true, 'der genaue Satz');
        eq(text.includes('Kontext belegt: 62k von 200k'), true, 'Gesamtbelegung');
        eq(text.includes('2 Anweisungsdateien von Claude geladen'), true, 'geladene Dateien');
        eq(text.includes('2 Skills: review, init'), true, 'Namen der Skills ohne Token');
        eq(text.includes('MCP-Server: github'), true, 'Namen der Server');
        eq(byTag(section(root, 'context'), 'TABLE').length, 0, 'keine Tabelle ohne /context');
        """);

    [Fact]
    public void Mit_context_Zahlen_und_MCP_nur_dort_wenn_alle_geladen() => Check("""
        const { root, view } = setup();
        view.update(mkReport({ context: { last: { model: 'claude-opus', usedTokens: 62000, windowTokens: 200000,
          categories: [{ name: 'System prompt', tokens: 8000, approx: false }, { name: 'Messages', tokens: 100, approx: true }],
          memoryFiles: [{ name: 'C:\\p\\CLAUDE.md', detail: 'Project', tokens: 9800, approx: false }],
          skills: [{ name: 'review', detail: 'Plugin', tokens: 300, approx: false }],
          mcpServers: [{ name: 'github', detail: '12', tokens: 5000, approx: true }],
          customAgents: [{ name: 'pruefer', detail: 'Project', tokens: 400, approx: false }] },
          lastAt: '2026-11-10T11:40:00+01:00', skillNames: ['review'], mcpServerNames: ['github'] } }), false);
        const ctx = section(root, 'context');
        eq(ctx.textContent.includes('Genaue Zahlen nach /context'), false, 'kein Hinweis mehr');
        eq(ctx.textContent.includes('claude-opus · 62k von 200k · Ausgabe von /context um 11:40'), true, 'Kopfzeile mit Uhrzeit: ' + ctx.textContent);
        eq(byTag(ctx, 'H4').map(h => h.textContent), ['Bereiche', 'Memory-Dateien', 'Skills', 'MCP-Server (wenn alle geladen)', 'Eigene Agenten'], 'Unterabschnitte');
        eq(rowsOf(root, 'context').map(cellText)[0], ['System prompt', '8k', '4 %'], 'Bereich mit Anteil an der Fenstergröße');
        eq(byTag(ctx, 'TH').slice(0, 3).map(th => th.className), ['', 'usage-num', 'usage-num'], 'Bereiche: Köpfe „Token“ und „Anteil“ stehen über ihren Zahlen (UX-Review Teil 4a, W2)');
        eq(rowsOf(root, 'context').map(cellText)[1], ['Messages', '≈ 100', '< 1 %'], 'ungefähr, unter 1 %');
        eq(rowsOf(root, 'context').map(cellText)[2], ['C:\\p\\CLAUDE.md', 'Project', '10k'], 'Memory-Datei');
        eq(rowsOf(root, 'context').map(cellText)[4], ['github', '12', '≈ 5k'], 'MCP-Server mit Werkzeugen, ungefähr');
        eq(byTag(ctx, 'TH').map(h => h.textContent).includes('Token (wenn alle geladen)'), true, 'Spalte „wenn alle geladen“');
        // Ohne Fenstergröße keine Prozent (NK11).
        view.update(mkReport({ context: { last: { model: 'm', usedTokens: 1000, windowTokens: null, categories: [{ name: 'X', tokens: 500, approx: false }],
          memoryFiles: [], skills: [], mcpServers: [], customAgents: [] }, lastAt: null, skillNames: [], mcpServerNames: [] } }), false);
        eq(rowsOf(root, 'context').map(cellText)[0], ['X', '500', '–'], 'ohne Fenstergröße kein Prozent');
        """);

    [Fact]
    public void Nachlesen_zeigt_Hinweis() => Check("""
        const { root, view } = setup();
        const note = one(root, 'usage-note');
        eq([note.hidden, note.textContent.includes('wird nachgelesen …')], [false, true], 'vor dem ersten Bericht');
        view.update(mkReport(), true);
        eq([note.hidden, note.textContent.includes('wird nachgelesen …')], [false, true], 'während des Nachlesens');
        view.update(mkReport(), false);
        eq([note.hidden, note.textContent], [true, ''], 'danach weg');
        """);

    [Fact]
    public void Zeile_oeffnet_das_Dateimenue() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        const button = byTag(rowsOf(root, 'reads')[1], 'BUTTON')[0];
        eq([button.getAttribute('type'), button.getAttribute('title')], ['button', 'C:\\p\\src\\AgentTracker.cs'], 'echter Knopf mit Pfad');
        const ev = scroll.fire('contextmenu', { target: button, clientX: 7, clientY: 9, button: 2 });
        eq(ev.prevented, true, 'kein Menü des Browsers');
        eq(menus.length, 1, 'ein Menü');
        eq(menus[0][0], { list: 'usage', path: 'C:\\p\\src\\AgentTracker.cs', line: 1 }, 'Zeile: Liste usage, Pfad der Zeile');
        eq([menus[0][1].via, menus[0][1].point, menus[0][1].anchor === rowsOf(root, 'reads')[1]], ['pointer', { x: 7, y: 9 }, true], 'Lage an der Zeile');
        button.fire('click');
        eq([menus.length, menus[1][1].via, menus[1][1].restore === button], [2, 'keyboard', true], 'Klick auf den Pfad öffnet das Menü ebenso');
        const top = byTag(rowsOf(root, 'top')[0], 'BUTTON')[0];
        top.fire('click');
        eq(menus[2][0].path, 'C:\\p\\docs\\spezifikation.md', 'auch in „Größte Posten“');
        """);

    [Fact]
    public void Kopieren_schickt_clipboard_write() => Check("""
        const { root, view } = setup();
        view.setBars(bars);
        const r = mkReport();
        view.update(r, false);
        const button = byTag(root, 'BUTTON').find(b => b.textContent === 'Zusammenfassung kopieren');
        button.fire('click');
        eq(sent, [['clipboard-write', { text: usageSummary(r, bars, now) }]], 'Text = usageSummary(…)');
        eq(notices, ['Zusammenfassung kopiert.'], 'Hinweis');
        eq(sent[0][1].text.startsWith('## Nutzung (Stand 11:43)'), true, 'Markdown');
        """);

    [Fact]
    public void showSection_context_rollt_zum_Kontext() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        scroll.rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll.clientHeight = 400;
        scroll.scrollHeight = 2000;
        section(root, 'context').rect = { top: 900, bottom: 1100, left: 0, right: 800 };
        view.showSection('context');
        eq(scroll.scrollTop, 900, 'nur der Rollbereich rollt (scrollWithin)');
        eq(scrolled.length, 0, 'nie scrollIntoView');
        view.showSection('top');
        eq(scroll.scrollTop, 0, '„top“ rollt an den Anfang');
        """);

    [Fact]
    public void Gleiche_Daten_bauen_nichts_neu_und_Aenderung_nur_den_Abschnitt() => Check("""
        const { root, view } = setup();
        view.update(mkReport(), false);
        const content = id => section(root, id).childNodes[1].childNodes[0];
        const tops = content('top');
        const reads = content('reads');
        view.update(mkReport(), false);
        eq([content('top') === tops, content('reads') === reads], [true, true], 'unverändert: dieselben Knoten');
        const changed = mkReport();
        changed.reads[0].count = 10;
        view.update(changed, false);
        eq([content('top') === tops, content('reads') === reads], [true, false], 'nur der geänderte Abschnitt neu');
        """);

    [Fact]
    public void Unter_der_Maus_wartet_der_Bericht() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        scroll.fire('pointerenter');
        const changed = mkReport();
        changed.reads[0].count = 10;
        view.update(changed, false);
        eq(cellText(rowsOf(root, 'reads')[0])[1], '9×', 'Anordnung bleibt, solange die Maus darüber steht');
        scroll.fire('pointerleave');
        eq(cellText(rowsOf(root, 'reads')[0])[1], '10×', 'danach kommt der Bericht');
        """);

    [Fact]
    public void Fokus_auf_einem_Pfad_bleibt_beim_Neuaufbau() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        const before = byTag(rowsOf(root, 'reads')[1], 'BUTTON')[0];
        before.focus();
        const changed = mkReport();
        changed.reads[1].count = 6;
        view.update(changed, false);
        const after = byTag(rowsOf(root, 'reads')[1], 'BUTTON')[0];
        eq([after === before, document.activeElement === after], [false, true], 'neuer Knopf derselben Datei hat den Fokus');
        const dropped = mkReport();
        dropped.reads = [dropped.reads[0]];
        view.update(dropped, false);
        eq(document.activeElement === scroll, true, 'verschwindet die Zeile, geht der Fokus auf den Rollbereich');
        """);

    [Fact]
    public void Update_holt_nie_den_Fokus() => Check("""
        const { view, search } = setup();
        search.focus();
        view.update(mkReport(), true);
        view.setBars(bars);
        eq(document.activeElement === search, true, 'Fokus bleibt im Suchfeld');
        """);

    [Fact]
    public void Esc_leert_zuerst_das_Suchfeld() => Check("""
        const { root, view, search } = setup();
        view.update(mkReport(), false);
        search.value = 'zzz';
        search.fire('input'); advance(150);
        eq(rowsOf(root, 'top').length, 0, 'gefiltert');
        const first = search.fire('keydown', { key: 'Escape' });
        eq([first.prevented, search.value, rowsOf(root, 'top').length], [true, '', 2], 'erstes Esc leert');
        const second = search.fire('keydown', { key: 'Escape' });
        eq(second.prevented, false, 'zweites Esc geht an die Seite');
        view.focusSearch();
        eq(document.activeElement === search, true, 'focusSearch');
        """);

    [Fact]
    public void Texte_aus_Claudes_Daten_bleiben_Text()
    {
        Check("""
            const { root, view } = setup();
            const evil = '<img src=x onerror=alert(1)>';
            view.update(mkReport({ top: [{ kind: evil, name: evil, path: null, totalTokens: 1, tokensPerLoad: 1, count: 1, big: false, approx: false }],
              agents: [{ group: evil, kind: 'subagent', runs: 1, models: [evil], new: 1, cached: 1, share: 0.5 }] }), false);
            eq(byTag(root, 'IMG').length, 0, 'kein Element aus Daten');
            eq(section(root, 'top').textContent.includes(evil), true, 'als Text sichtbar');
            eq(rowsOf(root, 'top').map(cellText)[0][0], evil, 'unbekannte Art roh');
            """);
    }

    [Fact]
    public void Quelltext_ohne_innerHTML_und_scrollIntoView()
    {
        var source = File.ReadAllText(Path.Combine(JsModule.Root, "usage-view.js"));
        var code = Regex.Replace(source, @"^\s*//.*$", "", RegexOptions.Multiline);
        Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|document\.write|scrollIntoView", code);
    }
    [Fact]
    public void Suche_wird_entprellt_Esc_wirkt_sofort() => Check("""
        const { root, view, search } = setup();
        view.update(mkReport(), false);
        search.value = 'spez';
        search.fire('input');
        search.value = 'spezi';
        search.fire('input');
        advance(100);
        eq(rowsOf(root, 'top').length, 2, 'nach 100 ms noch nichts');
        advance(60);
        eq(rowsOf(root, 'top').length, 1, 'ein Lauf 150 ms nach dem letzten Zeichen');
        search.value = 'x';
        search.fire('input');
        search.fire('keydown', { key: 'Escape' });
        eq([search.value, rowsOf(root, 'top').length], ['', 2], 'Esc sofort, der ausstehende Lauf ist verworfen');
        advance(500);
        eq([search.value, rowsOf(root, 'top').length], ['', 2], 'danach kein später Lauf');
        """);

    [Fact]
    public void Lange_Listen_zeigen_hoechstens_200_Zeilen_und_bleiben_schnell() => Check("""
        const many = (n, make) => Array.from({ length: n }, (_, i) => make(i));
        const mk = n => mkReport({
          reads: many(n, i => ({ path: 'C:\\p\\src\\datei' + i + '.cs', count: 1 + (i % 3), by: [{ group: 'Hauptsitzung', count: 1 }], reasons: [], tokensPerLoad: 100 + i, approx: true, big: false })),
          instructions: many(n, i => ({ path: 'C:\\p\\regeln\\regel' + i + '.md', count: 1, by: [], reasons: ['Regel'], tokensPerLoad: 50, approx: true, big: false })) });
        const big = mk(5000);
        const { root, view, search } = setup();
        view.update(big, false);
        for (const id of ['reads', 'instructions']) {
          eq(rowsOf(root, id).length, 201, id + ': 200 Zeilen und die Zeile „weitere“');
          eq(cellText(rowsOf(root, id)[200]), ['4.800 weitere – über die Suche eingrenzen'], id + ': Rest gezählt (de-DE)');
          eq(cellText(rowsOf(root, id)[0])[0].includes(id === 'reads' ? 'datei0.cs' : 'regel0.md'), true, id + ': Reihenfolge des Berichts');
        }
        eq(section(root, 'reads').textContent.includes('datei4999.cs'), false, 'die letzte Zeile ist nicht im DOM');
        search.value = 'DATEI4999';
        search.fire('input'); advance(150);
        eq(rowsOf(root, 'reads').map(r => cellText(r)[0]), ['C:\\p\\src\\datei4999.cs'], 'die Suche findet eine vorher nicht gezeigte Zeile');
        eq(section(root, 'reads').textContent.includes('weitere'), false, 'ein Treffer: keine „weitere“-Zeile');
        search.value = 'datei';
        search.fire('input'); advance(150);
        eq([rowsOf(root, 'reads').length, cellText(rowsOf(root, 'reads')[200])[0]], [201, '4.800 weitere – über die Suche eingrenzen'], 'viele Treffer: die Grenze gilt wieder');
        eq(one(root, 'usage-search__count').textContent.replace(/\D/g, '') >= 5000, true, 'Trefferzahl zählt alle');

        // Leistung ohne absolute Wanduhr (unter der Last des Gates, Jint und viele Testprojekte parallel, maß der Test 5,7 s
        // statt ≈ 0,1 s). Zwei Aussagen, beide unabhängig von der Geschwindigkeit des Rechners:
        // 1. Arbeit: Die Zahl der erzeugten Knoten hängt nicht von der Länge der Listen ab (nur 200 Zeilen je Liste).
        // 2. Wachstum: 5000 statt 500 Einträge dürfen höchstens das Sechsfache der Basis kosten. Der Aufbau ist praktisch
        //    konstant (gemessen 500: 90 ms, 5000: 110 ms, fast nur feste Kosten); eine quadratische Schleife über die Liste ergäbe
        //    über 1 s. Abwechselnd je dreimal gemessen, das Minimum je Größe; die Basis hat einen Boden von 50 ms, damit
        //    Zeitgeber-Körnung bei kleinen Werten nichts vortäuscht.
        let created = 0;
        const realCreate = document.createElement;
        document.createElement = tag => { created++; return realCreate(tag); };
        const run = n => {
          const s = setup(); const report = mk(n);
          const c0 = created; const t0 = Date.now();
          s.view.update(report, false);
          const updMs = Date.now() - t0; const updOps = created - c0;
          s.search.value = 'datei'; const c1 = created; const t1 = Date.now();
          s.search.fire('input'); advance(150);
          return { updMs, updOps, seaMs: Date.now() - t1, seaOps: created - c1 };
        };
        run(500);   // aufwärmen
        const best = { 500: { updMs: Infinity, seaMs: Infinity }, 5000: { updMs: Infinity, seaMs: Infinity } };
        const ops = {};
        for (let k = 0; k < 3; k++) {
          for (const n of [500, 5000]) {
            const r = run(n);
            best[n].updMs = Math.min(best[n].updMs, r.updMs); best[n].seaMs = Math.min(best[n].seaMs, r.seaMs);
            ops[n] = [r.updOps, r.seaOps];
          }
        }
        document.createElement = realCreate;
        eq(ops[500][0] > 100 && ops[500][1] > 100, true, 'die Zählung sieht die Knoten: ' + ops[500]);
        eq(ops[5000], ops[500], 'erzeugte Knoten bei update und Suche unabhängig von der Listenlänge');
        const limit = ms => 6 * Math.max(ms, 50);
        eq(best[5000].updMs <= limit(best[500].updMs) && best[5000].seaMs <= limit(best[500].seaMs), true,
           'Wachstum 500 → 5000: update ' + best[500].updMs + ' → ' + best[5000].updMs + ' ms, Suche ' + best[500].seaMs + ' → ' + best[5000].seaMs + ' ms');
        """);

    [Fact]
    public void setBars_laesst_die_Listen_unveraendert() => Check("""
        const { root, view } = setup();
        view.update(mkReport(), false);
        const content = id => section(root, id).childNodes[1].childNodes[0];
        const before = ['top', 'agents', 'instructions', 'reads', 'context'].map(content);
        view.setBars(bars);
        eq(['top', 'agents', 'instructions', 'reads', 'context'].map(content).map((n, i) => n === before[i]), [true, true, true, true, true], 'alle Listen-Knoten bleiben');
        eq(one(root, 'usage-head').textContent.includes('Woche 58 %'), true, 'der Kopf folgt');
        eq(section(root, 'context').textContent.includes('Kontext belegt: 62k von 200k'), true, 'die Zeile „Kontext belegt“ folgt ohne Neuaufbau');
        view.setBars({ ...bars, context: { tokens: 70000, windowSize: 200000, percent: 35, at: '2026-11-10T11:50:00+01:00' } });
        eq(section(root, 'context').textContent.includes('Kontext belegt: 70k von 200k'), true, 'und folgt weiter');
        eq(content('context') === before[4], true, 'derselbe Knoten');
        """);

    [Fact]
    public void Schliessen_leert_und_Oeffnen_zeigt_Nachlesen() => Check("""
        const { root, view, search } = setup();
        view.update(mkReport(), false);
        search.value = 'x';
        eq(rowsOf(root, 'top').length, 2, 'mit Bericht');
        view.reset();
        eq([rowsOf(root, 'top').length, rowsOf(root, 'reads').length, search.value], [0, 0, ''], 'Listen und Suche leer');
        const note = one(root, 'usage-note');
        eq([note.hidden, note.textContent.includes('wird nachgelesen …')], [false, true], 'beim nächsten Öffnen: „wird nachgelesen …“ statt Altem');
        view.update(mkReport(), false);
        eq([rowsOf(root, 'top').length, note.hidden], [2, true], 'der erste Bericht ersetzt es');
        """);

    // „Abdocken“ bzw. „Andocken“ in der Suchzeile (dock) und der
    // Abschnitt, den die Ansicht gerade zeigt (currentSection) – er geht mit usage-undock und usage-dock zum Host.
    [Fact]
    public void Dock_Knopf_steht_in_der_Suchzeile_und_ruft_onPress_einmal() => Check("""
        const presses = [];
        const root = new FakeElement('section');
        const view = createUsageView(root, { send: () => {}, fileMenu, now: () => now,
          dock: { text: 'Abdocken', title: 'In einem eigenen Fenster zeigen', label: 'Abdocken', icon: 'release', onPress: () => presses.push('x') } });
        const button = byTag(one(root, 'usage-search'), 'BUTTON')[0];
        eq([one(button, 'usage-dock__label').textContent, one(button, 'wb-icon').textContent, one(button, 'wb-icon').getAttribute('aria-hidden'),
            button.getAttribute('title'), button.getAttribute('aria-label'), button.getAttribute('type'), button.className],
           ['Abdocken', ICONS.release, 'true', 'In einem eigenen Fenster zeigen', 'Abdocken', 'button', 'button usage-dock'], 'Knopf mit Symbol (release), Wort, Titel und Namen');
        eq(one(root, 'usage-scroll').childNodes.map(n => n.className.split(' ')[0]).slice(0, 3), ['usage-search', 'usage-head', 'usage-note'], 'die Reihenfolge des Rollbereichs bleibt');
        button.fire('click');
        const enter = repeat => button.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        enter(false);
        enter(true);
        eq(presses.length, 2, 'Klick einmal, Eingabetaste einmal, gehaltene Taste nichts');
        """);

    // Option dockHost legt „Andocken“ in den Kopf des Fensters statt in die Suchzeile; ohne sie wie bisher.
    [Fact]
    public void dockHost_nimmt_den_Dock_Knopf_aus_der_Suchzeile() => Check("""
        const presses = [];
        const host = new FakeElement('div');
        const root = new FakeElement('section');
        createUsageView(root, { send: () => {}, fileMenu, now: () => now, dockHost: host,
          dock: { text: 'Andocken', title: 'Zurück', label: 'Andocken', icon: 'reframe', onPress: () => presses.push('x') } });
        const inHost = byClass(host, 'usage-dock');
        eq([inHost.length, byClass(one(root, 'usage-search'), 'usage-dock').length, byClass(root, 'usage-dock').length], [1, 0, 0], 'Knopf im Kopf, nicht in der Suchzeile');
        const button = inHost[0];
        eq([button.tagName, button.className, button.getAttribute('title'), button.getAttribute('aria-label'), one(button, 'usage-dock__label').textContent],
           ['BUTTON', 'button usage-dock', 'Zurück', 'Andocken', 'Andocken'], 'Klasse, Name und title bleiben');
        button.fire('click');
        button.fire('keydown', { key: 'Enter', repeat: true, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });
        eq(presses.length, 1, 'ein Druck, onPress einmal (gehaltene Taste nichts)');
        const plain = new FakeElement('section');
        createUsageView(plain, { send: () => {}, fileMenu, now: () => now, dock: { text: 'Abdocken', title: 't', label: 'Abdocken', onPress: () => {} } });
        eq(byClass(one(plain, 'usage-search'), 'usage-dock').length, 1, 'ohne dockHost wie bisher in der Suchzeile');
        const none = new FakeElement('section');
        createUsageView(none, { send: () => {}, fileMenu, now: () => now, dockHost: host });
        eq(byClass(host, 'usage-dock').length, 1, 'ohne dock kein zweiter Knopf');
        """);

    // Überschriften in Bahnschrift, Zahlen in Ziffern gleicher Breite, Balken wie die der Reiterleiste; Knopf mit Symbol.
    [Fact]
    public void Ueberschriften_und_Zahlen() => Check("""
        const root = new FakeElement('section');
        createUsageView(root, { send: () => {}, fileMenu, now: () => now, dock: { text: 'Andocken', title: 't', label: 'Andocken', icon: 'reframe', onPress: () => {} } });
        const button = byTag(one(root, 'usage-search'), 'BUTTON')[0];
        eq([one(button, 'wb-icon').textContent, one(button, 'usage-dock__label').textContent], [ICONS.reframe, 'Andocken'], 'Andocken mit Symbol reframe');
        const plain = new FakeElement('section');
        createUsageView(plain, { send: () => {}, fileMenu, now: () => now, dock: { text: 'Abdocken', title: 't', label: 'Abdocken', onPress: () => {} } });
        eq([byClass(byTag(one(plain, 'usage-search'), 'BUTTON')[0], 'wb-icon').length, byTag(one(plain, 'usage-search'), 'BUTTON')[0].textContent], [0, 'Abdocken'], 'ohne icon nur das Wort');
        """);

    [Fact]
    public void Ueberschriften_und_Zahlen_im_Stylesheet()
    {
        var css = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "cockpit.css")), @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        string Body(string selector)
        {
            var m = System.Text.RegularExpressions.Regex.Match(css, "(?m)^" + System.Text.RegularExpressions.Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.True(m.Success, selector + " fehlt");
            return m.Groups[1].Value;
        }
        Assert.Contains("font-family: var(--wb-font-head);", Body(".usage-section__title"), StringComparison.Ordinal);
        Assert.Contains("font-family: var(--wb-font-head);", Body(".usage-sub"), StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums;", Body(".usage-table"), StringComparison.Ordinal);
        Assert.Contains("font-variant-numeric: tabular-nums;", Body(".usage-fact__value"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-track);", Body(".usage-share"), StringComparison.Ordinal);
        Assert.Contains("background: var(--wb-accent);", Body(".usage-share__fill"), StringComparison.Ordinal);
    }

    [Fact]
    public void Ohne_dock_kein_Knopf_in_der_Suchzeile() => Check("""
        const { root } = setup();
        eq(byTag(one(root, 'usage-search'), 'BUTTON').length, 0, 'kein Knopf');
        """);

    [Fact]
    public void currentSection_nach_Lage_des_Kontext_Abschnitts() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        const context = section(root, 'context');
        scroll.rect = { top: 100, bottom: 500, left: 0, right: 800 };
        scroll.clientHeight = 400;
        context.rect = { top: 1200, bottom: 1500, left: 0, right: 800 };
        eq(view.currentSection(), 'top', 'Kontext weit unten: Anfang');
        scroll.scrollTop = 50;
        context.rect = { top: 150, bottom: 450, left: 0, right: 800 };
        eq(view.currentSection(), 'context', 'Kontext in der oberen Hälfte: Kontext');
        context.rect = { top: 400, bottom: 700, left: 0, right: 800 };
        eq(view.currentSection(), 'top', 'Kontext erst in der unteren Hälfte: Anfang');
        """);

    // Die Ansicht merkt sich den gewünschten Abschnitt bis zum ersten Füllen.
    [Fact]
    public void Abschnitt_vor_dem_ersten_Bericht_rollt_nach_dem_Fuellen() => Check("""
        const { root, view, scroll } = setup();
        scroll.rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll.clientHeight = 400;
        scroll.scrollHeight = 3000;
        section(root, 'context').rect = { top: 900, bottom: 1200, left: 0, right: 800 };
        view.showSection('context');
        eq(scroll.scrollTop, 0, 'ohne Bericht noch nicht');
        view.update(mkReport(), false);
        eq(scroll.scrollTop, 900, 'nach dem ersten Bericht zum Kontext');
        scroll.scrollTop = 300;
        view.update(mkReport({ top: [] }), false);
        eq(scroll.scrollTop, 300, 'spätere Berichte rollen nicht mehr');
        // Nach reset() (Reiter zu) und erneutem Öffnen gilt dieselbe Regel.
        view.reset();
        scroll.scrollTop = 0;
        view.showSection('context');
        eq(scroll.scrollTop, 0, 'nach reset: wieder abwarten');
        view.update(mkReport(), false);
        eq(scroll.scrollTop, 900, 'nach reset und erstem Bericht zum Kontext');
        // Mit Bericht rollt es gleich (das Schein-Rechteck bleibt fest, also von oben); „top“ nimmt einen wartenden Wunsch zurück.
        scroll.scrollTop = 0;
        view.showSection('context');
        eq(scroll.scrollTop, 900, 'mit Bericht sofort');
        view.reset();
        view.showSection('context');
        view.showSection('top');
        view.update(mkReport(), false);
        eq(scroll.scrollTop, 0, '„top“ ersetzt den wartenden Kontext-Wunsch');
        """);

    // Der erste Bericht beim Nachlesen ist kurz; der Wunsch gilt, bis der Bericht vollständig ist oder der Nutzer rollt.
    [Fact]
    public void Wunsch_gilt_bis_der_Bericht_vollstaendig_ist() => Check("""
        const { root, view, scroll } = setup();
        scroll.rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll.clientHeight = 400;
        scroll.scrollHeight = 5000;
        const context = section(root, 'context');
        context.rect = { top: 100, bottom: 300, left: 0, right: 800 };
        view.showSection('context');
        view.update(mkReport(), true);
        eq(scroll.scrollTop, 100, 'kurzer erster Bericht (noch beim Nachlesen): so weit wie möglich');
        context.rect = { top: 1500, bottom: 1800, left: 0, right: 800 };
        view.update(mkReport({ top: [] }), true);
        eq(scroll.scrollTop, 1600, 'der Bericht wuchs: der Kontext-Abschnitt liegt weiter unten, weiter dorthin');
        view.update(mkReport(), false);
        eq(scroll.scrollTop, 3100, 'vollständig: letztes Rollen, dann ist der Wunsch erfüllt');
        view.update(mkReport({ top: [] }), false);
        eq(scroll.scrollTop, 3100, 'danach rollt nichts mehr');
        // Rollt der Nutzer dazwischen, endet der Wunsch.
        view.reset();
        scroll.scrollTop = 0;
        context.rect = { top: 100, bottom: 300, left: 0, right: 800 };
        view.showSection('context');
        view.update(mkReport(), true);
        scroll.scrollTop = 20;
        view.update(mkReport({ top: [] }), false);
        eq(scroll.scrollTop, 20, 'der Nutzer hat gerollt: der Wunsch ist weg');
        """);

    // Die erste Füllung zeichnet unter der Maus sofort; die Ruhe gilt nur für Abschnitte, die schon Zeilen zeigen.
    [Fact]
    public void Erste_Fuellung_unter_der_Maus_zeichnet_sofort() => Check("""
        const { root, view, scroll } = setup();
        scroll.fire('pointerenter');
        view.update(mkReport(), false);
        eq([rowsOf(root, 'top').length, rowsOf(root, 'reads').length], [2, 2], 'erster Bericht unter der Maus: gezeichnet');
        view.update(mkReport({ top: [], reads: [] }), false);
        eq([rowsOf(root, 'top').length, rowsOf(root, 'reads').length], [2, 2], 'Ruhe: bestehende Zeilen springen nicht unter der Maus');
        scroll.fire('pointerleave');
        eq([rowsOf(root, 'top').length, rowsOf(root, 'reads').length], [0, 0], 'Zeiger weg: der wartende Bericht kommt');
        // Nach reset() ist die nächste Füllung wieder eine erste.
        view.update(mkReport(), false);
        view.reset();
        scroll.fire('pointerenter');
        view.update(mkReport(), false);
        eq(rowsOf(root, 'top').length, 2, 'erster Bericht nach reset unter der Maus: gezeichnet');
        """);

    [Fact]
    public void Verborgene_Ebene_haelt_die_Anordnung_nicht_fest() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        scroll.fire('pointerenter');
        root.hidden = true; // Strg+Tab: die Ebene verschwindet unter dem Zeiger, pointerleave kommt nie
        view.update(mkReport({ top: [] }), false);
        eq(rowsOf(root, 'top').length, 0, 'verborgen: der Bericht wird gezeichnet');
        root.hidden = false;
        view.update(mkReport(), false);
        eq(rowsOf(root, 'top').length, 2, 'wieder sichtbar ohne neues pointerenter: kein hängengebliebenes hovering');
        """);

    // Suchen beendet den Wunsch „zum Kontext-Teil“ (sonst rollte jedes Neuzeichnen der Treffer zurück).
    [Fact]
    public void Suchen_beendet_den_Kontext_Wunsch() => Check("""
        const { root, view, scroll, search } = setup();
        scroll.rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll.clientHeight = 400;
        scroll.scrollHeight = 5000;
        section(root, 'context').rect = { top: 100, bottom: 300, left: 0, right: 800 };
        view.showSection('context');
        view.update(mkReport(), true);
        eq(scroll.scrollTop, 100, 'gerollt, Nachlesen läuft noch');
        search.value = 'gross';
        search.fire('input');
        advance(150);
        scroll.scrollTop = 0; // die Treffer oben stehen im Blick
        view.update(mkReport(), true);
        eq(scroll.scrollTop, 0, 'nach dem Suchen rollt kein Bericht mehr zum Kontext');
        // Auch Strg+F (focusSearch) beendet den Wunsch.
        view.reset();
        view.showSection('context');
        view.focusSearch();
        view.update(mkReport(), true);
        eq(scroll.scrollTop, 0, 'focusSearch: kein Wunsch mehr');
        // Derselbe Text noch einmal (Entprellen ohne Änderung) beendet ihn nicht.
        view.reset();
        view.update(mkReport(), true);
        view.showSection('context');
        search.value = '';
        search.fire('input');
        advance(150);
        eq(scroll.scrollTop >= 100, true, 'ungeänderter Suchtext: der Wunsch bleibt (das feste Schein-Rechteck rollt bei jedem Neuzeichnen weiter)');
        """);

    // Der Bericht, mit dem das Nachlesen endet, zeichnet unter der Maus sofort (der Hinweis verschwindet).
    [Fact]
    public void Ende_des_Nachlesens_zeichnet_unter_der_Maus_sofort() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport({ reads: [] }), true);
        scroll.fire('pointerenter');
        view.update(mkReport({ reads: [] , top: [] }), true);
        eq(rowsOf(root, 'top').length, 2, 'Teilbericht unter der Maus: Ruhe');
        view.update(mkReport({ top: [] }), false);
        eq([rowsOf(root, 'top').length, rowsOf(root, 'reads').length, one(root, 'usage-note').hidden], [0, 2, true], 'Nachlesen fertig: sofort gezeichnet, Hinweis weg');
        view.update(mkReport(), false);
        eq(rowsOf(root, 'top').length, 0, 'danach gilt die Ruhe wieder');
        """);

    // Art und Auslöser der geladenen Dateien.
    [Fact]
    public void Auslöser_ist_ein_Knopf_mit_Dateimenue_gekuerzt_mit_vollem_Pfad_im_title() => Check("""
        const { root, view } = setup();
        view.update(mkReport(), false);
        const tr = rowsOf(root, 'instructions')[0];
        const triggers = byClass(tr, 'usage-trigger');
        eq(triggers.map(b => [b.tagName, b.textContent, b.getAttribute('title'), b.getAttribute('type')]),
           [['BUTTON', 'C:\\p\\src\\a.cs', 'C:\\p\\src\\a.cs', 'button'],
            ['BUTTON', 'C:\\p\\src\\sehr\\langer\\ordner\\b.cs', 'C:\\p\\src\\sehr\\langer\\ordner\\b.cs', 'button']], 'je Auslöser ein Knopf, voller Pfad im title');
        triggers[1].fire('click');
        eq(menus.map(m => [m[0].list, m[0].path]), [['usage', 'C:\\p\\src\\sehr\\langer\\ordner\\b.cs']], 'Dateimenü (Liste usage) mit dem Auslöser, keine neue Nachricht');
        eq(sent.length, 0, 'nichts gesendet');
        const pathButton = byClass(tr, 'usage-file').find(b => !b.className.includes('usage-trigger'));
        eq(pathButton.textContent, 'C:\\p\\CLAUDE.md', 'der Pfad der Zeile bleibt ein eigener Knopf ohne Kürzung');
        eq(byTag(section(root, 'instructions'), 'TH').map(th => th.textContent), ['Datei', 'Ladungen', 'Art', 'wodurch', 'Auslöser', 'je Ladung'], 'Spalten');
        eq(byTag(section(root, 'instructions'), 'TH').map(th => th.className), ['', 'usage-num', '', '', '', 'usage-num'], 'nur Ladungen und Größe als Zahlen');
        """);

    [Fact]
    public void Suche_filtert_auch_ueber_Art_und_Ausloeser() => Check("""
        const { root, view, search } = setup();
        view.update(mkReport(), false);
        search.value = 'project';
        search.fire('input');
        advance(150);
        eq(rowsOf(root, 'instructions').length, 1, 'Art „Project“ trifft die erste Zeile');
        search.value = 'ordner\\b.cs';
        search.fire('input');
        advance(150);
        eq(rowsOf(root, 'instructions').map(cellText).map(c => c[0]), ['C:\\p\\CLAUDE.md'], 'Auslöser trifft');
        search.value = 'gibtesnicht';
        search.fire('input');
        advance(150);
        eq(rowsOf(root, 'instructions').length, 0, 'sonst keine');
        """);

    [Fact]
    public void Zusammenfassung_nennt_Art_und_Ausloeser_nur_als_Dateinamen() => Check("""
        const { root, view } = setup();
        view.setBars(bars);
        view.update(mkReport(), false);
        byTag(root, 'BUTTON').find(b => b.className === 'button usage-copy').fire('click');
        const text = sent.find(s => s[0] === 'clipboard-write')[1].text;
        const header = text.split('\n').find(l => l.startsWith('| Datei | Ladungen | Art'));
        eq(header, '| Datei | Ladungen | Art | wodurch | Auslöser | je Ladung |', 'Spalten in der Zusammenfassung');
        const row = text.split('\n').find(l => l.startsWith('| C:\\p\\CLAUDE.md | 12×'));
        eq(row, '| C:\\p\\CLAUDE.md | 12× | Project, User | Start, /compact | a.cs, b.cs | 10k |', 'Art, Auslöser nur als Dateinamen');
        eq(text.includes('sehr'), false, 'keine langen Pfade der Auslöser');
        """);

    // Ganz oben ist es der Anfang, auch bei kurzem Inhalt.
    [Fact]
    public void currentSection_bei_scrollTop_0_ist_top() => Check("""
        const { root, view, scroll } = setup();
        view.update(mkReport(), false);
        scroll.rect = { top: 0, bottom: 400, left: 0, right: 800 };
        scroll.clientHeight = 400;
        section(root, 'context').rect = { top: 100, bottom: 300, left: 0, right: 800 }; // kurzer Inhalt: Kontext schon in der oberen Hälfte
        scroll.scrollTop = 0;
        eq(view.currentSection(), 'top', 'scrollTop 0: Anfang');
        scroll.scrollTop = 1;
        eq(view.currentSection(), 'context', 'ein Stück gerollt: Kontext');
        """);

    // Ohne Dienst kommt ein leerer Bericht, nicht fertig nachgelesen zu sein sieht anders aus.
    [Fact]
    public void Leerer_Bericht_ohne_Dienst_zeigt_Keine_Eintraege_ohne_Nachlesen_Hinweis() => Check("""
        const { root, view } = setup();
        view.update({ top: [], agents: [], instructions: [], reads: [], context: { last: null, lastAt: null, skillNames: [], mcpServerNames: [] },
                      charsPerToken: 2, calibrated: false, hookFallback: false }, false);
        const note = one(root, 'usage-note');
        eq([note.hidden, note.textContent], [true, ''], 'kein „wird nachgelesen …“');
        eq(['top', 'agents', 'instructions', 'reads'].map(id => section(root, id).textContent.includes('Keine Einträge.')), [true, true, true, true], '„Keine Einträge.“ in jeder Liste');
        """);

    /// <summary>Hauptsitzung und Agent-Gründe der Dateilisten aus Art und Gruppe, Text aus dem Textmodul.</summary>
    [Fact]
    public void Dateilisten_Hauptsitzung_und_Agent_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-view.js", "usage-summary.js", "usage-format.js", "icons.js").Check(FakeDom + """
        const { root, view } = setup();
        view.update(mkReport({
          instructions: [{ path: 'C:\p\CLAUDE.md', count: 3, by: [{ group: 'Hauptsitzung', kind: 'main', count: 2 }, { group: 'Explore', kind: 'subagent', count: 1 }],
            reasons: ['Start', 'Agent Explore'], reasonItems: [{ text: 'Start' }, { agent: 'Explore', kind: 'subagent' }, { agent: 'Hauptsitzung', kind: 'main' }],
            tokensPerLoad: 9800, approx: false, big: false, kinds: [], triggers: [] }],
          reads: [{ path: 'C:\p\a.md', count: 3, by: [{ group: 'Hauptsitzung', kind: 'main', count: 2 }, { group: 'Explore', kind: 'subagent', count: 1 }],
            reasons: [], tokensPerLoad: 100, approx: true, big: false }] }), false);
        eq(cellText(rowsOf(root, 'instructions')[0])[3], 'Start, Agent Explore, Agent Main session', 'Gründe');
        eq(cellText(rowsOf(root, 'reads')[0])[2], 'Main session 2, Explore 1', 'Spalte von');
        """);
    /// <summary>Gründe mit code (start, compact, rule, subfolder) kommen aus dem Textmodul; ohne code oder mit unbekanntem code gilt der Text des Hosts.</summary>
    [Fact]
    public void Dateilisten_Gruende_als_Code_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-view.js", "usage-summary.js", "usage-format.js", "icons.js").Check(FakeDom + """
        const { root, view } = setup();
        view.update(mkReport({
          instructions: [
            { path: 'C:\p\a.md', count: 4, by: [], reasons: ['Start', '/compact', 'Regel', 'Unterordner'],
              reasonItems: [{ text: 'Start', code: 'start' }, { text: '/compact', code: 'compact' }, { text: 'Regel', code: 'rule' }, { text: 'Unterordner', code: 'subfolder' }],
              tokensPerLoad: 1, approx: false, big: false, kinds: [], triggers: [] },
            { path: 'C:\p\b.md', count: 2, by: [], reasons: ['Regel', 'include'], reasonItems: [{ text: 'Regel', code: 'neu' }, { text: 'include' }],
              tokensPerLoad: 1, approx: false, big: false, kinds: [], triggers: [] }] }), false);
        const rows = rowsOf(root, 'instructions');
        const texts = rows.map(r => cellText(r)[3]);
        eq(texts.includes('Start, /compact, Rule, Subfolder'), true, 'englische Gründe: ' + texts.join(' | '));
        eq(texts.includes('Regel, include'), true, 'unbekannter code und Text bleiben Hosttext: ' + texts.join(' | '));
        """);


    /// <summary>Deutsch bleibt wortgleich, auch ohne die neuen Felder (alte Form).</summary>
    [Fact]
    public void Dateilisten_deutsch_mit_und_ohne_neue_Felder() => Check("""
        const { root, view } = setup();
        view.update(mkReport({
          instructions: [{ path: 'C:\p\CLAUDE.md', count: 3, by: [], reasons: ['Start', 'Agent Explore'], reasonItems: [{ text: 'Start' }, { agent: 'Explore', kind: 'subagent' }],
            tokensPerLoad: 9800, approx: false, big: false, kinds: [], triggers: [] }],
          reads: [{ path: 'C:\p\a.md', count: 3, by: [{ group: 'Hauptsitzung', kind: 'main', count: 2 }, { group: 'Explore', count: 1 }], reasons: [], tokensPerLoad: 100, approx: true, big: false }] }), false);
        eq(cellText(rowsOf(root, 'instructions')[0])[3], 'Start, Agent Explore', 'Gründe');
        eq(cellText(rowsOf(root, 'reads')[0])[2], 'Hauptsitzung 2, Explore 1', 'Spalte von');
        view.update(mkReport({ instructions: [{ path: 'C:\p\CLAUDE.md', count: 1, by: [], reasons: ['Start', 'Agent kai'], tokensPerLoad: 1, approx: false, big: false, kinds: [], triggers: [] }] }), false);
        eq(cellText(rowsOf(root, 'instructions')[0])[3], 'Start, Agent kai', 'alte Form ohne reasonItems');
        """);

    /// <summary>Gerüst, Tabellen, Kontext mit Sammelzeile, Suche und Kopieren in Englisch.</summary>
    [Fact]
    public void Nutzung_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-view.js", "usage-summary.js", "usage-format.js", "icons.js").Check(FakeDom + """
        const { root, view, search, scroll } = setup();
        view.setBars(bars);
        view.update(mkReport({ context: { last: {
          model: 'opus', usedTokens: 62000, windowTokens: 200000,
          categories: [{ name: 'System prompt', tokens: 3000, approx: false }],
          memoryFiles: [], mcpServers: [], customAgents: [],
          skills: [{ name: 'dataviz', detail: 'Built-in', tokens: 480, approx: true }, { name: '', detail: null, more: 88, tokens: 6800, approx: true }] },
          lastAt: '2026-11-10T11:40:00+01:00', skillNames: [], mcpServerNames: [] } }), false);
        eq(byClass(root, 'usage-section__title').map(n => n.textContent),
           ['Largest items', 'By agent type', 'Files – loaded by Claude itself', 'Files – read with Read', 'Context (like /context)'], 'Überschriften');
        eq([search.getAttribute('placeholder'), search.getAttribute('aria-label'), scroll.getAttribute('aria-label')],
           ['Search', 'Search all usage lists', 'Usage of this session'], 'Suchfeld');
        eq(one(root, 'usage-head').textContent, 'Week 58% (+4% since 10:12 AM · resets Fri 4:00 PM · as of 11:43 AM)Context 31% (62k of 200k · as of 11:43 AM)', 'Kopf');
        const heads = sec => byTag(section(root, sec), 'TH').map(th => th.textContent);
        eq(heads('top'), ['Kind', 'Name', 'Loads', 'Per load', 'Total'], 'Kopf der größten Posten');
        eq(heads('agents'), ['Who', 'Runs', 'Model', 'new', 'from cache', 'Share (new)'], 'Kopf der Agenten');
        eq(heads('instructions'), ['File', 'Loads', 'Kind', 'Why', 'Trigger', 'Per load'], 'Kopf der Anweisungen');
        eq(heads('reads'), ['File', 'Reads', 'By', 'Per read'], 'Kopf der Reads');
        eq(cellText(rowsOf(root, 'top')[0]).slice(0, 3), ['read', 'spezifikation.md', '9×'], 'Art englisch');
        eq(cellText(rowsOf(root, 'agents')[0]), ['Main session', '–', 'opus', '210k', '3.1M', '41%'], 'Hauptsitzung nach Art, Anteil mit Prozent');
        eq(byTag(section(root, 'agents'), 'P').map(p => p.textContent),
           ['"new" = input + cache writes + output; "from cache" is much cheaper and therefore listed separately. There is no weekly percentage per agent.'], 'Hinweis');
        const context = section(root, 'context');
        eq(byClass(context, 'usage-sub').map(n => n.textContent), ['Areas', 'Skills'], 'Unterüberschriften');
        eq(byClass(context, 'usage-line').map(n => n.textContent), ['opus · 62k of 200k · Output of /context at 11:40 AM'], 'Zeile der Ausgabe');
        const skills = byTag(context, 'TR').filter(tr => tr.parentNode.tagName === 'TBODY').map(cellText);
        eq(skills.map(c => c[0]), ['System prompt', 'dataviz', '88 more'], 'Sammelzeile aus dem Feld more');
        eq(skills[0][2], '2%', 'Anteil');
        search.value = 'CLAUDE';
        search.fire('input');
        advance(150);
        eq(/^\d+ matches?$/.test(one(root, 'usage-search__count').textContent), true, 'Trefferzahl englisch');
        search.value = 'zzz';
        search.fire('input');
        advance(150);
        eq(one(section(root, 'top'), 'usage-empty').textContent, 'No matches.', 'keine Treffer');
        search.value = '';
        search.fire('input');
        advance(150);
        eq(one(root, 'usage-search__count').textContent, '', 'Zähler leer');
        eq(one(root, 'usage-foot__note').textContent, '≈ = estimated (2 characters per token), "–" = unknown.', 'Fuß');
        const copy = one(root, 'usage-copy');
        eq([copy.textContent, copy.getAttribute('title')], ['Copy summary', 'Puts the report on the clipboard as Markdown, without file contents'], 'Knopf');
        copy.fire('click');
        eq([sent.map(m => m[0]), notices], [['clipboard-write'], ['Summary copied.']], 'Kopieren und Hinweis');
        view.reset();
        eq(one(root, 'usage-note').textContent, 'No report yet – reading the session…', 'ohne Bericht');
        """);

    /// <summary>Die Sammelzeile aus „and ‹n› more“ trägt die Zahl im Feld more; Deutsch zeigt „‹n› weitere“ wie bisher.</summary>
    [Fact]
    public void Sammelzeile_deutsch_aus_dem_Feld_more() => Check("""
        const { root, view } = setup();
        view.update(mkReport({ context: { last: { model: 'opus', usedTokens: 1, windowTokens: 2, categories: [], memoryFiles: [], mcpServers: [], customAgents: [],
          skills: [{ name: '', detail: null, more: 88, tokens: 6800, approx: true }] }, lastAt: null, skillNames: [], mcpServerNames: [] } }), false);
        const cells = byTag(section(root, 'context'), 'TR').filter(tr => tr.parentNode.tagName === 'TBODY').map(cellText);
        eq(cells, [['88 weitere', '–', '≈ 7k']], 'Sammelzeile deutsch');
        """);
}
