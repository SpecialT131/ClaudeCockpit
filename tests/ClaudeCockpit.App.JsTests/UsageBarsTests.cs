// UsageBarsTests.cs – Tests für usage-bars.js (Balken „Woche“ und „Kontext“ in der Reiterleiste) mit Schein-DOM
// Zweck: Reihenfolge der Knöpfe, Vorlesetext, Klick → onOpen, dritter
//        Balken nur mit drittem Fenster, Aktualisieren ohne neue Knoten und ohne Fokus, Quelltext ohne innerHTML.
// Stand: 2026-12-06
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class UsageBarsTests
{
    private const string FakeDom = """
        class FakeText {
          constructor(t) { this.data = String(t); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
        }
        let focusCalls = 0;
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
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
          remove() { if (this.parentNode) { this.parentNode.childNodes.splice(this.parentNode.childNodes.indexOf(this), 1); this.parentNode = null; } }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { for (const c of this.childNodes) c.parentNode = null; this.childNodes = []; if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(t, fn) { (this.listeners[t] ??= []).push(fn); }
          get previousElementSibling() { const p = this.parentNode; return p ? p.childNodes[p.childNodes.indexOf(this) - 1] ?? null : null; }
          get classList() {
            const self = this;
            return {
              contains: c => self.className.split(' ').includes(c),
              toggle(c, force) {
                const set = new Set(self.className.split(' ').filter(Boolean));
                const on = force ?? !set.has(c);
                if (on) set.add(c); else set.delete(c);
                self.className = [...set].join(' ');
                return on;
              },
            };
          }
          focus() { focusCalls++; }
          click() { for (const fn of this.listeners.click ?? []) fn({ type: 'click', preventDefault() {}, stopPropagation() {} }); }
        }
        globalThis.document = {
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
        };
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const buttons = root => walk(root, n => n.tagName === 'BUTTON');
        const now = Date.parse('2026-11-10T12:00:00+01:00');
        const week = (percent, name = 'seven_day') => ({ name, percent, resetsAt: '2026-11-13T16:00:00+01:00',
          at: '2026-11-10T11:43:00+01:00', firstPercent: 1, firstAt: null });
        const bars = (windows, context = { tokens: 62000, windowSize: 200000, percent: 31, at: '2026-11-10T11:43:00+01:00' }) =>
          ({ windows, context, forwarding: true, forwardingNote: null });
        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js", "usage-bars.js")
            .Check(FakeDom + body);

    [Fact]
    public void Zwei_Knöpfe_Woche_dann_Kontext_mit_Vorlesetext() => Check("""
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.update(bars([week(58)]), now);
        const b = buttons(root);
        eq(b.length, 2, 'zwei Knöpfe');
        eq(b.map(x => x.getAttribute('type')), ['button', 'button'], 'echte Knöpfe');
        eq(b.map(x => x.getAttribute('aria-label')), ['Woche 58 %, neu Fr 16:00', 'Kontext 31 %, 62k von 200k Token'], 'aria-label');
        eq(b[0].getAttribute('title'), 'Stand 11:43 · neu Fr 13.11. 16:00', 'Titel');
        eq(root.textContent.includes('Woche') && root.textContent.includes('58 %') && root.textContent.includes('31 %'), true, 'Text sichtbar');
        eq(walk(root, n => n.className.includes('usage-bar__fill')).map(n => n.styles['--usage-percent']), ['58%', '31%'], 'Füllung');
        eq(b.map(x => x.dataset.level), ['ok', 'ok'], 'Stufe');
        """);

    [Fact]
    public void Klick_ruft_onOpen_mit_top_und_context() => Check("""
        const root = new FakeElement('div');
        const opened = [];
        const ui = createUsageBars(root, { onOpen: v => opened.push(v) });
        ui.update(bars([week(58)]), now);
        const b = buttons(root);
        b[0].click(); b[1].click();
        eq(opened, ['top', 'context'], 'Ziele');
        """);

    [Fact]
    public void Dritter_Balken_nur_mit_drittem_Fenster_und_Kontext_bleibt_letzter() => Check("""
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.update(bars([week(58)]), now);
        eq(buttons(root).length, 2, 'zunächst zwei');
        ui.update(bars([week(58), week(12, 'five_hour')]), now);
        eq(buttons(root).map(x => x.dataset.bar), ['seven_day', 'five_hour', 'context'], 'drei, Kontext zuletzt');
        eq(buttons(root)[1].getAttribute('aria-label').startsWith('Sitzung 12 %'), true, 'Sitzung');
        ui.update(bars([week(58)]), now);
        eq(buttons(root).map(x => x.dataset.bar), ['seven_day', 'context'], 'wieder zwei');
        """);

    [Fact]
    public void Aktualisieren_behält_die_Knöpfe_und_zieht_keinen_Fokus() => Check("""
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.update(bars([week(58)]), now);
        const before = buttons(root);
        ui.update(bars([week(96)]), now);
        const after = buttons(root);
        eq(before[0] === after[0] && before[1] === after[1], true, 'dieselben Knoten');
        eq(after[0].dataset.level, 'high', 'Stufe nachgeführt');
        eq(after[0].getAttribute('aria-label').startsWith('Woche 96 %'), true, 'Vorlesetext nachgeführt');
        eq(focusCalls, 0, 'nie focus()');
        """);

    [Fact]
    public void Warnstufen_tragen_ein_Symbol_neben_Text_und_Farbe() => Check("""
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.update(bars([week(85)], { tokens: null, windowSize: null, percent: null, at: null }), now);
        const marks = walk(root, n => n.className.includes('usage-bar__mark')).map(n => [n.textContent, n.getAttribute('aria-hidden')]);
        eq(marks, [['!', 'true'], ['', 'true']], 'Marke nur bei warn');
        ui.update(bars([week(97)], { tokens: null, windowSize: null, percent: null, at: null }), now);
        eq(walk(root, n => n.className.includes('usage-bar__mark'))[0].textContent, '!!', 'high');
        """);

    [Fact]
    public void Ohne_Daten_keine_Angabe() => Check("""
        const root = new FakeElement('div');
        const opened = [];
        const ui = createUsageBars(root, { onOpen: v => opened.push(v) });
        ui.update(null, now);
        const b = buttons(root);
        eq(b.map(x => x.getAttribute('aria-label')), ['Woche keine Angabe', 'Kontext keine Angabe'], 'Vorlesetext');
        eq(b.map(x => x.getAttribute('title')), [NO_DATA_TITLE, NO_DATA_TITLE], 'Tooltip');
        eq(walk(root, n => n.className.includes('usage-bar__value')).map(n => n.textContent), [NO_DATA_TEXT, NO_DATA_TEXT], 'Wert');
        eq(walk(root, n => n.className.includes('usage-bar__track')).map(n => n.hidden), [true, true], 'keine Spur');
        eq(b.map(x => x.dataset.nodata), ['true', 'true'], 'Merkmal');
        b[0].click(); b[1].click();
        eq(opened, ['top', 'context'], 'Klick wie heute');
        ui.update(bars([week(58)]), now);
        eq(walk(root, n => n.className.includes('usage-bar__track')).map(n => n.hidden), [false, false], 'mit Daten wieder die Spur');
        eq(buttons(root).map(x => x.dataset.nodata), [undefined, undefined], 'Merkmal weg');
        """);

    // Die Reiter gehen vor – reicht der Platz in der Leiste nicht, bleiben nur die Zahlen.
    [Fact]
    public void Compact_nur_wenn_Reiter_und_volle_Balken_nicht_in_die_Leiste_passen() => Check("""
        eq([compactNeeded(500, 300, 800), compactNeeded(500, 300, 799), compactNeeded(0, 0, 0), compactNeeded(900, 200, 800)],
           [false, true, false, true], 'Regel');
        eq([compactNeeded(Number.NaN, 300, 800), compactNeeded(500, Number.NaN, 800), compactNeeded(500, 300, Number.NaN)],
           [false, false, false], 'ohne Maße keine Änderung');
        """);

    [Fact]
    public void Fit_setzt_und_entfernt_die_Klasse_und_nutzt_die_gemerkte_volle_Breite() => Check("""
        const bar = new FakeElement('div');
        const tab = new FakeElement('button');
        const root = new FakeElement('div');
        bar.append(tab, root);
        const ui = createUsageBars(root, { onOpen: () => {}, bar });
        ui.update(bars([week(58)]), now);
        tab.offsetLeft = 0; tab.offsetWidth = 500; root.offsetWidth = 300; bar.clientWidth = 900;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'Platz reicht');
        bar.clientWidth = 700;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'Platz reicht nicht: nur Zahlen');
        root.offsetWidth = 120; // jetzt schmal – die volle Breite ist gemerkt (300)
        bar.clientWidth = 750;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'bleibt kompakt, solange die volle Form nicht passte');
        tab.offsetWidth = 800; bar.clientWidth = 1200;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'mehr Platz: wieder voll');
        root.offsetWidth = 300; // wieder die volle Form
        tab.offsetWidth = 900;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'ein weiterer Reiter: wieder kompakt');
        eq(focusCalls, 0, 'nie Fokus');
        """);

    [Fact]
    public void Fit_im_Kompaktmodus_rechnet_die_breitere_Form_mit_keine_Angabe_ein() => Check("""
        const bar = new FakeElement('div');
        const tab = new FakeElement('button');
        const root = new FakeElement('div');
        bar.append(tab, root);
        const ui = createUsageBars(root, { onOpen: () => {}, bar });
        ui.update(bars([week(58)]), now);
        tab.offsetLeft = 0; tab.offsetWidth = 500; root.offsetWidth = 100; bar.clientWidth = 700;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'volle Form (100) passt');
        bar.clientWidth = 580;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'zu eng: kompakt');
        // „keine Angabe“ bleibt sichtbar und macht die kompakte Form breiter (200) als die gemerkte volle (100).
        root.offsetWidth = 200; bar.clientWidth = 700;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, '500 + 10 + 200 > 700: bleibt kompakt, die Balken ragen nicht in die Reiter');
        bar.clientWidth = 720;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'passt wieder');
        """);

    [Fact]
    public void Fit_ueberspringt_die_Pfeile_der_Leiste() => Check("""
        const bar = new FakeElement('div');
        const tab = new FakeElement('button');
        const arrow = new FakeElement('button'); // rechter Pfeil: sichtbar, liegt vor den Balken, belegt keinen Platz der Reiter
        arrow.className = 'view-tabs__arrow view-tabs__arrow--right'; arrow.offsetLeft = 880; arrow.offsetWidth = 24;
        const root = new FakeElement('div');
        bar.append(tab, arrow, root);
        const ui = createUsageBars(root, { onOpen: () => {}, bar });
        ui.update(bars([week(58)]), now);
        tab.offsetLeft = 0; tab.offsetWidth = 500; root.offsetWidth = 300; bar.clientWidth = 820;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'der Pfeil zählt nicht: 500 + 10 + 300 passt in 820');
        """);

    [Fact]
    public void Fit_ueberspringt_den_verborgenen_Reiter_Nutzung() => Check("""
        const bar = new FakeElement('div');
        const tab = new FakeElement('button');
        const usageTab = new FakeElement('div'); // Reiter „Nutzung“, geschlossen: hidden, offsetLeft/offsetWidth 0
        usageTab.hidden = true; usageTab.offsetLeft = 0; usageTab.offsetWidth = 0;
        const root = new FakeElement('div');
        bar.append(tab, usageTab, root);
        const ui = createUsageBars(root, { onOpen: () => {}, bar });
        ui.update(bars([week(58)]), now);
        tab.offsetLeft = 0; tab.offsetWidth = 500; root.offsetWidth = 300; bar.clientWidth = 700;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'der letzte sichtbare Reiter zählt (500 + 10 + 300 > 700), nicht der verborgene');
        bar.clientWidth = 900;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), false, 'Platz reicht');
        usageTab.hidden = false; usageTab.offsetLeft = 502; usageTab.offsetWidth = 100; // Nutzung offen: seine Breite zählt mit
        bar.clientWidth = 900;
        ui.fit();
        eq(root.classList.contains('usage-bars--compact'), true, 'geöffneter Reiter „Nutzung“ wird mitgerechnet (602 + 10 + 300 > 900)');
        """);

    [Fact]
    public void Fit_ohne_Leiste_oder_ohne_Maße_ändert_nichts() => Check("""
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.fit();
        eq(root.className, '', 'ohne Leiste');
        const bar = new FakeElement('div');
        bar.append(root);
        const ui2 = createUsageBars(root, { onOpen: () => {}, bar });
        ui2.fit();
        eq(root.className, '', 'Schein-DOM ohne Maße');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_und_ohne_Farbwerte()
    {
        var source = File.ReadAllText(Path.Combine(JsModule.Root, "usage-bars.js"));
        Assert.DoesNotContain("innerHTML", source, StringComparison.Ordinal);
        Assert.DoesNotContain("scrollIntoView", source, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(source, "#[0-9a-fA-F]{6}"), "Farbwerte gehören in tokens.css");
        Assert.DoesNotContain("innerHTML", File.ReadAllText(Path.Combine(JsModule.Root, "usage-format.js")), StringComparison.Ordinal);
    }

    // Ein Fenster, das Claude „context“ nennt, kollidiert nicht mit dem Schlüssel des Kontextbalkens.
    [Fact]
    public void Fenster_namens_context_bleibt_neben_dem_Kontextbalken() => Check("""
        const root = new FakeElement('div');
        const opened = [];
        const ui = createUsageBars(root, { onOpen: t => opened.push(t) });
        ui.update(bars([week(58), week(12, 'context')]), now);
        eq(buttons(root).length, 3, 'zwei Fenster und der Kontextbalken, keins übersprungen');
        eq(buttons(root).map(x => x.dataset.bar), ['seven_day', 'window:context', 'context'], 'getrennte Namensräume, Kontext zuletzt');
        buttons(root)[1].click(); buttons(root)[2].click();
        eq(opened, ['top', 'context'], 'das Fenster öffnet „top“, der Kontextbalken „context“');
        const before = buttons(root);
        ui.update(bars([week(60), week(14, 'context')]), now);
        eq(buttons(root).every((b, i) => b === before[i]), true, 'dieselben Knoten beim Aktualisieren');
        ui.update(bars([week(60)]), now);
        eq(buttons(root).map(x => x.dataset.bar), ['seven_day', 'context'], 'das Fenster verschwindet, der Kontextbalken bleibt');
        """);

    /// <summary>Beschriftung, Wert und Vorlesetext der Balken in Englisch.</summary>
    [Fact]
    public void Balken_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js", "usage-bars.js").Check(FakeDom + """
        const root = new FakeElement('div');
        const ui = createUsageBars(root, { onOpen: () => {} });
        ui.update(bars([week(58)]), now);
        const b = buttons(root);
        eq(b.map(x => x.getAttribute('aria-label')), ['Week 58%, resets Fri 4:00 PM', 'Context 31%, 62k of 200k tokens'], 'aria-label');
        eq(b[0].getAttribute('title'), 'as of 11:43 AM · resets Fri 11/13 4:00 PM', 'Titel');
        eq(walk(root, n => n.className.includes('usage-bar__label')).map(n => n.textContent), ['Week', 'Context'], 'Beschriftungen');
        eq(walk(root, n => n.className.includes('usage-bar__value')).map(n => n.textContent), ['58%', '31%'], 'Werte');
        ui.update({ windows: [], context: null, forwarding: true, forwardingNote: null }, now);
        eq(walk(root, n => n.className.includes('usage-bar__value')).map(n => n.textContent), ['no data', 'no data'], 'ohne Angabe');
        """);
}
