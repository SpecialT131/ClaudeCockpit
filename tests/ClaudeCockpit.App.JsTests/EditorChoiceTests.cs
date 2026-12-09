// EditorChoiceTests.cs – Tests für editor-choice.js mit
//                        Schein-DOM
// Zweck: prüft die DOM-Schicht des Dialogs ohne Fenster: Aufbau aus fester Vorlage (Titel, Satz, je erkanntem Editor ein
//        Knopf mit dem Namen als Text, „Anderes Programm …“, „Abbrechen“), Fokus auf dem ersten Knopf, genau eine
//        Antwort editor-chosen je Anfrage (Wahl, Esc und „Abbrechen“ → "", „Anderes Programm …“ → other; eine zweite
//        Anfrage beantwortet die offene mit ""), Tastatur nur im Dialog (Tab und Umschalt+Tab rundum, ↑/↓/Pos1/Ende über
//        die Programme, kein keydown erreicht das Dokument außer Alt+F4, gehaltene Tasten wiederholen nichts), Fokus
//        danach zurück auf das vorher fokussierte Element, wenn es noch da, sichtbar und erlaubt ist (canRestore) – sonst
//        onClosed mit dem Auslöser (main.js: focusActiveView, Workflow-Seite: Zeile der Liste); Fokus, der aus dem offenen
//        Dialog wandert, kommt zurück; ein Druck auf Text oder Kasten nimmt ihn nicht aus dem Dialog. Jint hat kein DOM; das Schein-Dokument (Kopie aus FilesTabTests, ergänzt um
//        Ereignisse am Dokument, isConnected und Sichtbarkeit über hidden) bildet nur nach, was editor-choice.js und
//        dom.js benutzen. Das echte Verhalten im Fenster (Maus, deckende Ebene, Antwort des Hosts) prüft der Rauchtest.
//        Meldung an das Register der Überdeckung (CheckRegister mit
//        OverlayWatchTests.FakeRegister: einmal angemeldet, changed() bei Öffnen und Schließen, danach nichts „offen“).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class EditorChoiceTests
{
    internal const string FakeDomBase = """
        const sibling = node => {
          const parent = node.parentNode;
          return parent ? parent.childNodes[parent.childNodes.indexOf(node) + 1] ?? null : null;
        };
        const docListeners = {};
        const fireDoc = (type, target) => {
          const e = { type, target };
          for (const fn of docListeners[type] ?? []) fn(e);
        };
        class FakeText {
          constructor(text) { this.data = String(text); this.parentNode = null; this.nodeType = 3; }
          get textContent() { return this.data; }
          set textContent(v) { this.data = String(v); }
          get nextSibling() { return sibling(this); }
          contains(other) { return other === this; }
        }
        class FakeElement {
          constructor(tag) {
            this.tagName = tag.toUpperCase(); this.nodeType = 1; this.childNodes = []; this.parentNode = null;
            this.attrs = {}; this.dataset = {}; this.listeners = {}; this.hidden = false; this.className = '';
          }
          get firstChild() { return this.childNodes[0] ?? null; }
          get nextSibling() { return sibling(this); }
          get isConnected() { for (let n = this; n; n = n.parentNode) if (n === document.body) return true; return false; }
          insertBefore(node, ref) {
            if (node.parentNode) {
              if (node.contains(document.activeElement)) document.activeElement = document.body;
              node.parentNode.childNodes.splice(node.parentNode.childNodes.indexOf(node), 1);
            }
            const at = ref ? this.childNodes.indexOf(ref) : this.childNodes.length;
            this.childNodes.splice(at < 0 ? this.childNodes.length : at, 0, node);
            node.parentNode = this;
            return node;
          }
          appendChild(node) { return this.insertBefore(node, null); }
          append(...nodes) { for (const n of nodes) this.insertBefore(typeof n === 'object' ? n : new FakeText(n), null); }
          remove() {
            const parent = this.parentNode;
            if (parent && this.contains(document.activeElement)) document.activeElement = document.body;
            if (parent) { parent.childNodes.splice(parent.childNodes.indexOf(this), 1); this.parentNode = null; }
          }
          replaceChildren(...nodes) {
            for (const c of this.childNodes) {
              if (c.contains(document.activeElement)) document.activeElement = document.body;
              c.parentNode = null;
            }
            this.childNodes = [];
            this.append(...nodes);
          }
          get textContent() { return this.childNodes.map(c => c.textContent).join(''); }
          set textContent(v) { this.replaceChildren(); if (String(v) !== '') this.append(String(v)); }
          setAttribute(k, v) { this.attrs[k] = String(v); }
          getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
          removeAttribute(k) { delete this.attrs[k]; }
          addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
          fire(type, ev = {}) {
            const e = Object.assign({ type, target: this, prevented: false, stopped: false, ctrlKey: false, altKey: false,
              shiftKey: false, metaKey: false, isComposing: false, repeat: false,
              preventDefault() { this.prevented = true; }, stopPropagation() { this.stopped = true; } }, ev);
            for (const fn of this.listeners[type] ?? []) fn(e);
            return e;
          }
          contains(other) { for (let n = other; n; n = n.parentNode) if (n === this) return true; return false; }
          // Sichtbar = eingehängt und weder es selbst noch ein Vorfahr hidden (wie getClientRects im Browser).
          getClientRects() {
            if (!this.isConnected) return [];
            for (let n = this; n; n = n.parentNode) if (n.hidden) return [];
            return [{}];
          }
          // Wie im Browser: ein unsichtbares Element nimmt den Fokus nicht; sonst focusin am Dokument.
          focus() {
            if (this.getClientRects().length === 0) return;
            document.activeElement = this;
            fireDoc('focusin', this);
          }
        }
        globalThis.document = {
          body: new FakeElement('body'),
          activeElement: null,
          createElement: tag => new FakeElement(tag),
          createTextNode: text => new FakeText(text),
          addEventListener: (type, fn) => { (docListeners[type] ??= []).push(fn); },
          removeEventListener: (type, fn) => { docListeners[type] = (docListeners[type] ?? []).filter(f => f !== fn); },
        };
        document.activeElement = document.body;
        const walk = (root, pred, out = []) => {
          for (const c of root.childNodes) if (c.nodeType === 1) { if (pred(c)) out.push(c); walk(c, pred, out); }
          return out;
        };
        const byClass = (root, cls) => walk(root, n => n.className.split(' ').includes(cls));
        const one = (root, cls) => byClass(root, cls)[0];
        const buttons = root => walk(root, n => n.tagName === 'BUTTON');
        const button = (root, text) => buttons(root).find(b => b.textContent === text);
        """;

    private const string FakeDom = FakeDomBase + """


        // Seite: ein Knopf außerhalb (vorher fokussiert), dahinter der Dialog (#editor-choice, startet hidden)
        const outside = document.createElement('button');
        document.body.append(outside);
        const dialog = document.createElement('div');
        dialog.id = 'editor-choice';
        dialog.hidden = true;
        document.body.append(dialog);
        const sent = [];
        const closed = [];
        let restorable = true;
        const choice = createEditorChoice(dialog, {
          send: (type, fields) => sent.push([type, fields]),
          onClosed: trigger => closed.push(trigger ? trigger.type : 'ohne'),
          canRestore: () => restorable,
          overlays: globalThis.testOverlays ?? null, // Stufe B (nur CheckRegister)
        });
        const two = (request = 7) => ({ type: 'editor-choice', request,
          editors: [{ id: 'vscode', name: 'Visual Studio Code' }, { id: 'notepadpp', name: 'Notepad++ <b>' }] });
        const answers = () => sent.filter(m => m[0] === 'editor-chosen').map(m => m[1]);
        const key = (k, x = {}) => dialog.fire('keydown', { key: k, target: document.activeElement, ...x });

        """;

    private static void Check(string body) => JsModule.Load("editor-choice.js").Check(FakeDom + body);

    private static void CheckRegister(string body) =>
        JsModule.Load("editor-choice.js").Check(OverlayWatchTests.FakeRegister + FakeDom + body);

    // Der Dialog deckt die ganze Seite und meldet Zeigen und Schließen an das
    // Register der Überdeckung; nach Esc und „Abbrechen“ bleibt nichts „offen“.
    [Fact]
    public void Dialog_meldet_Zeigen_und_Schliessen_an_das_Register() => CheckRegister("""
        eq([ovl.parts.length, ovl.changes, ovl.parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        outside.focus();
        choice.show(two());
        eq([ovl.changes, ovl.parts[0].isOpen()], [1, true], 'gezeigt: gemeldet, offen');
        key('Escape');
        eq([dialog.hidden, ovl.changes, ovl.parts[0].isOpen()], [true, 2, false], 'Esc: gemeldet, zu');
        choice.show(two(8));
        button(dialog, 'Abbrechen').fire('click', { detail: 1 });
        eq([dialog.hidden, ovl.changes, ovl.parts[0].isOpen()], [true, 4, false], '„Abbrechen“: gemeldet, zu');
        """);

    [Fact]
    public void Dialog_zeigt_die_Editoren_als_Text_und_antwortet_mit_der_Wahl() => Check("""
        eq([dialog.hidden, choice.isOpen(), sent.length], [true, false, 0], 'startet geschlossen');
        outside.focus();
        choice.show(two());
        eq([dialog.hidden, choice.isOpen()], [false, true], 'offen');
        const title = walk(dialog, n => n.tagName === 'H2')[0];
        eq([title.textContent, title.attrs.id, dialog.attrs['aria-labelledby']], ['Öffnen mit …', 'editor-choice-title', 'editor-choice-title'],
          'Titel und Beschriftung des Dialogs');
        const text = one(dialog, 'editor-choice__text');
        eq([text.textContent, text.attrs.id, dialog.attrs['aria-describedby']],
          ['Mit welchem Programm sollen Dateien geöffnet werden? Die Wahl wird gespeichert.', 'editor-choice-text', 'editor-choice-text'], 'Satz');
        eq(buttons(dialog).map(b => [b.textContent, b.attrs.type]), [['Visual Studio Code', 'button'], ['Notepad++ <b>', 'button'],
          ['Anderes Programm …', 'button'], ['Abbrechen', 'button']], 'Knöpfe in dieser Reihenfolge, Namen als Text');
        eq(walk(dialog, n => n.tagName === 'B').length, 0, 'kein Markup aus dem Namen');
        eq(document.activeElement === button(dialog, 'Visual Studio Code'), true, 'Fokus auf dem ersten Programm');
        button(dialog, 'Notepad++ <b>').fire('click', { detail: 1 });
        eq(answers(), [{ request: 7, choice: 'notepadpp' }], 'Wahl als Kennung, nie als Pfad');
        eq([dialog.hidden, choice.isOpen(), document.activeElement === outside, closed], [true, false, true, []],
          'zu, Fokus zurück auf das vorher fokussierte Element');
        button(dialog, 'Visual Studio Code').fire('click', { detail: 1 });
        eq(answers().length, 1, 'ein Klick auf den geschlossenen Dialog antwortet nicht noch einmal');
        """);

    [Fact]
    public void Esc_Abbrechen_und_Anderes_Programm_je_genau_eine_Antwort() => Check("""
        outside.focus();
        choice.show(two(1));
        const esc = key('Escape');
        eq([answers(), esc.prevented, esc.stopped, dialog.hidden], [[{ request: 1, choice: '' }], true, true, true], 'Esc bricht ab');
        choice.show(two(2));
        button(dialog, 'Anderes Programm …').fire('click', { detail: 1 });
        eq(answers().at(-1), { request: 2, choice: 'other' }, '„Anderes Programm …“');
        choice.show(two(3));
        button(dialog, 'Abbrechen').fire('click', { detail: 1 });
        eq(answers().at(-1), { request: 3, choice: '' }, '„Abbrechen“');
        choice.show(two(4));
        key('Escape', { repeat: true });
        eq([answers().length, choice.isOpen()], [3, true], 'gehaltenes Esc (Wiederholung) bricht nicht ab');
        key('Escape', { shiftKey: true });
        key('Escape', { isComposing: true });
        eq(choice.isOpen(), true, 'Umschalt+Esc und Esc in einer IME-Komposition nicht');
        choice.show({ type: 'editor-choice', request: 5, editors: [] });
        eq([answers().at(-1), buttons(dialog).map(b => b.textContent), document.activeElement === button(dialog, 'Anderes Programm …')],
          [{ request: 4, choice: '' }, ['Anderes Programm …', 'Abbrechen'], true], 'ohne Editoren: „Anderes Programm …“ zuerst');
        """);

    [Fact]
    public void Zweite_Anfrage_beantwortet_die_offene_und_ungültige_werden_verworfen() => Check("""
        outside.focus();
        choice.show(two(7));
        choice.show({ type: 'editor-choice', request: 8, editors: [{ id: 'zed', name: 'Zed' }] });
        eq(answers(), [{ request: 7, choice: '' }], 'erst die offene Anfrage mit "" beantwortet');
        eq([buttons(dialog).map(b => b.textContent), document.activeElement === button(dialog, 'Zed')],
          [['Zed', 'Anderes Programm …', 'Abbrechen'], true], 'dann die neue gezeigt');
        choice.show({ type: 'editor-choice', request: 8, editors: [{ id: 'zed', name: 'Zed' }] });
        eq(answers().length, 1, 'dieselbe Anfrage noch einmal: nichts');
        for (const bad of [null, {}, { request: 0, editors: [] }, { request: 1.5, editors: [] }, { request: '9', editors: [] }])
          choice.show(bad);
        eq([answers().length, choice.isOpen(), buttons(dialog).map(b => b.textContent)], [1, true, ['Zed', 'Anderes Programm …', 'Abbrechen']],
          'ohne gültige Kennung verworfen (es gäbe nichts zu beantworten)');
        choice.show({ type: 'editor-choice', request: 9, editors: [{ id: 'vscode', name: '' }, null, { id: '', name: 'x' }, { name: 'ohne' }] });
        eq(buttons(dialog).map(b => [b.textContent, b.dataset.choice]), [['vscode', 'vscode'], ['Anderes Programm …', undefined],
          ['Abbrechen', undefined]], 'nur Einträge mit Kennung; ohne Namen steht die Kennung');
        button(dialog, 'vscode').fire('click', { detail: 1 });
        eq([answers().at(-1), document.activeElement === outside], [{ request: 9, choice: 'vscode' }, true],
          'Fokus zurück auf das Element vor der ersten Anfrage');
        """);

    [Fact]
    public void Tastatur_bleibt_im_Dialog() => Check("""
        outside.focus();
        choice.show(two());
        const [vscode, npp, other, cancel] = buttons(dialog);
        const down = key('ArrowDown');
        eq([document.activeElement === npp, down.prevented, down.stopped], [true, true, true], 'Pfeil ab: nächstes Programm');
        key('ArrowDown');
        eq(document.activeElement === other, true, 'Pfeil ab: „Anderes Programm …“');
        key('ArrowDown');
        eq(document.activeElement === other, true, 'Pfeil ab am Ende: bleibt (kein Umlauf)');
        key('ArrowUp');
        key('ArrowUp');
        eq(document.activeElement === vscode, true, 'Pfeil auf');
        key('End');
        eq(document.activeElement === other, true, 'Ende');
        key('Home');
        eq(document.activeElement === vscode, true, 'Pos1');
        cancel.focus();
        const tab = key('Tab');
        eq([document.activeElement === vscode, tab.prevented, tab.stopped], [true, true, true], 'Tab am letzten Knopf: zum ersten');
        const back = key('Tab', { shiftKey: true });
        eq([document.activeElement === cancel, back.prevented], [true, true], 'Umschalt+Tab am ersten: zum letzten');
        key('Tab');
        key('Tab');
        eq(document.activeElement === npp, true, 'Tab: der Reihe nach');
        key('ArrowUp');
        cancel.focus();
        key('ArrowUp');
        eq(document.activeElement === cancel, true, 'Pfeile nur zwischen den Programmen');
        const letter = key('x');
        eq([letter.stopped, letter.prevented], [true, false], 'jede andere Taste erreicht das Dokument nicht');
        const strgF = key('F', { code: 'KeyF', keyCode: 70, ctrlKey: true, shiftKey: true });
        eq(strgF.stopped, true, 'Strg+Umschalt+F auch nicht (Ordnersuche bleibt zu)');
        const altF4 = key('F4', { code: 'F4', keyCode: 0x73, altKey: true });
        eq([altF4.stopped, altF4.prevented, choice.isOpen()], [false, false, true], 'Alt+F4 geht weiter ans Dokument (Fenster schließen)');
        const held = vscode.fire('keydown', { key: 'Enter', repeat: true });
        eq([held.prevented, choice.isOpen(), answers()], [true, true, []], 'gehaltene Eingabetaste wählt nicht');
        vscode.fire('keydown', { key: 'Enter' });
        eq([answers(), choice.isOpen(), document.activeElement === outside], [[{ request: 7, choice: 'vscode' }], false, true],
          'Eingabe wählt (ohne Klick des Browsers)');
        """);

    [Fact]
    public void Fokus_danach_zurück_nur_wohin_es_geht_sonst_onClosed() => Check("""
        outside.focus();
        choice.show(two(1));
        outside.remove();
        key('Escape');
        eq([closed, document.activeElement === outside], [['keydown'], false], 'vorheriges Element entfernt: onClosed mit dem keydown');
        document.body.append(outside);
        outside.focus();
        choice.show(two(2));
        outside.hidden = true;
        button(dialog, 'Abbrechen').fire('click', { detail: 1 });
        eq(closed.at(-1), 'click', 'vorheriges Element ausgeblendet: onClosed mit dem Klick');
        outside.hidden = false;
        outside.focus();
        restorable = false;                                    // main.js: das Terminal (focusActiveView wartet aufs Loslassen)
        choice.show(two(3));
        button(dialog, 'Visual Studio Code').fire('keydown', { key: 'Enter' });
        eq([closed.at(-1), document.activeElement === outside], ['keydown', false], 'canRestore nein: onClosed mit dem keydown');
        restorable = true;
        document.activeElement = document.body;
        choice.show(two(4));
        key('Escape');
        eq(closed.at(-1), 'keydown', 'vorher kein Fokus: onClosed');

        outside.focus();
        choice.show(two(5));
        outside.focus();                                       // etwas anderes setzt den Fokus, während der Dialog offen ist
        eq(document.activeElement === button(dialog, 'Visual Studio Code'), true, 'Fokus kommt in den Dialog zurück');
        button(dialog, 'Notepad++ <b>').focus();
        outside.focus();
        eq(document.activeElement === button(dialog, 'Notepad++ <b>'), true, 'auf den zuletzt fokussierten Knopf des Dialogs');
        const press = dialog.fire('mousedown', { target: dialog });
        const inside = button(dialog, 'Abbrechen').fire('mousedown');
        eq([press.prevented, inside.prevented], [true, false], 'Druck auf die deckende Ebene: Fokus bleibt im Dialog; Knöpfe wie üblich');
        button(dialog, 'Abbrechen').fire('click', { detail: 1 });
        outside.focus();
        eq(document.activeElement === outside, true, 'geschlossen: der Fokus ist wieder frei');
        """);

    [Fact]
    public void Druck_auf_Text_oder_Kasten_lässt_den_Fokus_im_Dialog() => Check("""
        // Stufen-Review C, K3: Titel, Satz und Kasten sind nicht fokussierbar – ein Druck dort setzte im Browser den Fokus
        // auf body (die Fokusfalle sieht das nicht, Esc erreichte den Dialog nicht mehr). Jetzt verliert jeder Druck im
        // Dialog außerhalb eines Knopfs seine Standardaktion (beide Fenster); auf Knöpfe wirkt er wie üblich.
        outside.focus();
        choice.show(two(1));
        // mousedown steigt auf: der Empfänger am Wurzelelement sieht das Ziel darin
        const down = target => dialog.fire('mousedown', { target });
        const pressed = [one(dialog, 'editor-choice__title'), one(dialog, 'editor-choice__text'), one(dialog, 'editor-choice__panel'),
          one(dialog, 'editor-choice__options'), one(dialog, 'editor-choice__actions')].map(n => down(n).prevented);
        eq(pressed, [true, true, true, true, true], 'Titel, Satz, Kasten, Gruppen: kein Fokuswechsel');
        eq([down(button(dialog, 'Notepad++ <b>')).prevented, down(button(dialog, 'Abbrechen')).prevented,
            down(button(dialog, 'Anderes Programm …')).prevented], [false, false, false], 'Knöpfe wie üblich');
        const label = button(dialog, 'Visual Studio Code').childNodes[0];
        eq(down(label).prevented, false, 'Text im Knopf zählt als Knopf');
        eq(document.activeElement === button(dialog, 'Visual Studio Code'), true, 'Fokus bleibt im Dialog');
        key('Escape');
        eq([dialog.hidden, answers()], [true, [{ request: 1, choice: '' }]], 'Esc wirkt danach: genau eine Antwort ""');
        """);

    [Fact]
    public void Oeffnen_mit_englisch() => JsModule.LoadWithQuery("?lang=en", "editor-choice.js").Check(FakeDom + """
        outside.focus();
        choice.show(two());
        const title = walk(dialog, n => n.tagName === 'H2')[0];
        eq(title.textContent, 'Open with…', 'Titel');
        eq(one(dialog, 'editor-choice__text').textContent, 'Which program should open files? Your choice is saved.', 'Satz');
        eq(buttons(dialog).map(b => b.textContent), ['Visual Studio Code', 'Notepad++ <b>', 'Other program…', 'Cancel'], 'Knöpfe');
        button(dialog, 'Other program…').fire('click', { detail: 1 });
        eq(answers().at(-1), { request: 7, choice: 'other' }, 'Antwort unverändert');
        choice.show(two(8));
        button(dialog, 'Cancel').fire('click', { detail: 1 });
        eq(answers().at(-1), { request: 8, choice: '' }, 'Abbrechen unverändert');
        """);
}
