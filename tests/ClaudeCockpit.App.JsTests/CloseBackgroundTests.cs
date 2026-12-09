// CloseBackgroundTests.cs – Tests für close-background.js
// Zweck: prüft die DOM-Schicht ohne Fenster: Titel, Satz (Einzahl/Mehrzahl), Zeilen „‹Kurzkennung› · ‹Zustand›“, Knöpfe
//        in der Folge Weiterlaufen lassen, Stoppen, Abbrechen (ohne canStop der Satz zum Stoppen im Terminal), Fokus auf
//        „Weiterlaufen lassen“, genau eine Antwort close-background-chosen je Frage (Enter ohne Wiederholung, Esc = cancel,
//        neue Frage beantwortet die offene mit cancel), Tasten erreichen das Dokument nicht außer Alt+F4 (keine Antwort),
//        Kennungen nur als Text. Das Schein-DOM kommt aus EditorChoiceTests.FakeDomBase; das Verhalten im Fenster prüft der
//        Rauchtest.
//        Meldung an das Register der Überdeckung (CheckRegister mit
//        OverlayWatchTests.FakeRegister: einmal angemeldet, changed() bei Öffnen und Schließen, danach nichts „offen“).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class CloseBackgroundTests
{
    private const string Setup = """

        const outside = document.createElement('button');
        document.body.append(outside);
        const dialog = document.createElement('div');
        dialog.id = 'close-background';
        dialog.hidden = true;
        document.body.append(dialog);
        const sent = [];
        const closed = [];
        let restorable = true;
        const dlg = createCloseBackground(dialog, {
          send: (type, fields) => sent.push([type, fields]),
          onClosed: trigger => closed.push(trigger ? trigger.type : 'ohne'),
          canRestore: () => restorable,
          overlays: globalThis.testOverlays ?? null, // Stufe B (nur CheckRegister)
        });
        const two = (request = 4, canStop = true) => ({ type: 'close-background', request, canStop,
          sessions: [{ jobId: 'e111df78', state: 'working' }, { jobId: null, state: 'blocked' }] });
        const answers = () => sent.filter(m => m[0] === 'close-background-chosen').map(m => m[1]);
        const key = (k, x = {}) => dialog.fire('keydown', { key: k, target: document.activeElement, ...x });

        """;

    private static void Check(string body) =>
        JsModule.Load("close-background.js").Check(EditorChoiceTests.FakeDomBase + Setup + body);

    private static void CheckRegister(string body) =>
        JsModule.Load("close-background.js").Check(OverlayWatchTests.FakeRegister + EditorChoiceTests.FakeDomBase + Setup + body);

    // Der Dialog deckt die ganze Seite und meldet Zeigen und Schließen an das
    // Register der Überdeckung; nach Esc bleibt nichts „offen“.
    [Fact]
    public void Dialog_meldet_Zeigen_und_Schliessen_an_das_Register() => CheckRegister("""
        eq([ovl.parts.length, ovl.changes, ovl.parts[0].isOpen()], [1, 0, false], 'beim Anlegen einmal angemeldet, zu');
        outside.focus();
        dlg.show(two());
        eq([ovl.changes, ovl.parts[0].isOpen()], [1, true], 'gezeigt: gemeldet, offen');
        key('Escape');
        eq([dialog.hidden, ovl.changes, ovl.parts[0].isOpen()], [true, 2, false], 'Esc: gemeldet, zu');
        """);

    // Die Hauptaktion „Weiterlaufen lassen“ steht zuerst, gefüllt (button--primary) und hat den Fokus.
    [Fact]
    public void Weiterlaufen_lassen_ist_die_gefuellte_Hauptaktion() => Check("""
        outside.focus();
        dlg.show(two());
        const keep = button(dialog, 'Weiterlaufen lassen');
        eq([keep.className.split(' ').includes('button--primary'), buttons(dialog)[0] === keep, document.activeElement === keep], [true, true, true], 'gefüllt, zuerst, Fokus');
        eq(buttons(dialog).slice(1).map(b => b.className.split(' ').includes('button--primary')), [false, false], 'die übrigen nicht gefüllt');
        """);

    [Fact]
    public void Zeigt_Satz_Zeilen_und_Knoepfe() => Check("""
        outside.focus();
        dlg.show(two());
        eq([dialog.hidden, dlg.isOpen()], [false, true], 'offen');
        const title = walk(dialog, n => n.tagName === 'H2')[0];
        eq([title.textContent, dialog.attrs['aria-labelledby'], title.attrs.id], ['Cockpit schließen', 'close-background-title', 'close-background-title'], 'Titel');
        eq(one(dialog, 'close-background__text').textContent, '2 Hintergrund-Sitzungen aus diesem Cockpit laufen nach dem Schließen weiter.', 'Mehrzahl');
        eq(byClass(dialog, 'close-background__row').map(n => n.textContent), ['e111df78 · arbeitet', 'ohne Kurzkennung · wartet auf dich'], 'Zeilen');
        eq(buttons(dialog).map(b => b.textContent), ['Weiterlaufen lassen', 'Stoppen', 'Abbrechen'], 'Knöpfe in der Folge');
        const hint2 = one(dialog, 'close-background__hint');
        eq([hint2.hidden, hint2.textContent], [false, 'Sitzungen ohne Kurzkennung laufen weiter.'], 'mit Stoppen und einer Zeile ohne Kennung: Hinweis darauf');
        dlg.show({ request: 2, canStop: true, sessions: [{ jobId: 'abcd1234', state: 'running' }] });
        eq(one(dialog, 'close-background__hint').hidden, true, 'mit Stoppen und nur Kennungen: kein Hinweis');
        """);

    [Fact]
    public void Einzahl() => Check("""
        dlg.show({ request: 1, canStop: true, sessions: [{ jobId: 'abcd1234', state: 'bogus' }] });
        eq(one(dialog, 'close-background__text').textContent, '1 Hintergrund-Sitzung aus diesem Cockpit läuft nach dem Schließen weiter.', 'Einzahl');
        eq(byClass(dialog, 'close-background__row').map(n => n.textContent), ['abcd1234 · läuft'], 'unbekannter Zustand: läuft');
        """);

    [Fact]
    public void Standard_ist_Weiterlaufen_lassen() => Check("""
        outside.focus();
        dlg.show(two(6));
        eq(document.activeElement === button(dialog, 'Weiterlaufen lassen'), true, 'Fokus');
        const first = button(dialog, 'Weiterlaufen lassen').fire('keydown', { key: 'Enter' });
        eq([answers(), first.prevented, dlg.isOpen(), document.activeElement === outside], [[{ request: 6, choice: 'keep' }], true, false, true], 'Enter: genau ein keep');
        button(dialog, 'Weiterlaufen lassen').fire('keydown', { key: 'Enter', repeat: true });
        button(dialog, 'Weiterlaufen lassen').fire('keydown', { key: 'Enter' });
        eq(answers().length, 1, 'Wiederholung und geschlossen: nichts');
        dlg.show(two(7));
        button(dialog, 'Weiterlaufen lassen').fire('keydown', { key: 'Enter', repeat: true });
        eq(dlg.isOpen(), true, 'gehaltene Eingabetaste wählt nicht');
        """);

    [Fact]
    public void Esc_bricht_ab() => Check("""
        outside.focus();
        dlg.show(two(2));
        const esc = key('Escape');
        eq([answers(), esc.prevented, esc.stopped, dialog.hidden], [[{ request: 2, choice: 'cancel' }], true, true, true], 'Esc = cancel');
        eq(document.activeElement === outside, true, 'Fokus zurück');
        outside.remove();
        dlg.show(two(3));
        key('Escape');
        eq(closed, ['keydown'], 'Element weg: onClosed mit dem keydown');
        dlg.show(two(5));
        key('Escape', { repeat: true });
        key('Escape', { shiftKey: true });
        eq([dlg.isOpen(), answers().length], [true, 2], 'Wiederholung und Umschalt+Esc nicht');
        restorable = false;
        document.body.append(outside);
        outside.focus();
        button(dialog, 'Abbrechen').fire('click', { detail: 1 });
        eq([answers().at(-1), closed.at(-1)], [{ request: 5, choice: 'cancel' }, 'click'], 'Abbrechen; canRestore nein: onClosed');
        """);

    [Fact]
    public void Stoppen_schickt_stop() => Check("""
        dlg.show(two(9));
        button(dialog, 'Stoppen').fire('click', { detail: 1 });
        eq(answers(), [{ request: 9, choice: 'stop' }], 'stop');
        dlg.show(two(10));
        key('Tab');
        eq(document.activeElement === button(dialog, 'Stoppen'), true, 'Tab: zweiter Knopf');
        key('Tab'); key('Tab');
        eq(document.activeElement === button(dialog, 'Weiterlaufen lassen'), true, 'Tab läuft rundum');
        key('Tab', { shiftKey: true });
        eq(document.activeElement === button(dialog, 'Abbrechen'), true, 'Umschalt+Tab rückwärts rundum');
        """);

    [Fact]
    public void Ohne_Stoppen() => Check("""
        dlg.show({ request: 3, canStop: false, sessions: [{ jobId: 'e111df78', state: 'running' }, { jobId: null, state: 'waiting' }] });
        eq(buttons(dialog).map(b => b.textContent), ['Weiterlaufen lassen', 'Abbrechen'], 'kein Stoppen');
        const hint = one(dialog, 'close-background__hint');
        const general = 'Stoppen im Terminal: claude agents --json nennt die Kurzkennungen, claude stop mit der Kurzkennung beendet eine Sitzung.';
        eq([hint.hidden, hint.textContent], [false, 'Stoppen im Terminal mit claude stop e111df78. ' + general], 'Satz mit Kennung, dazu der allgemeine');
        key('Tab'); key('Tab');
        eq(document.activeElement === button(dialog, 'Weiterlaufen lassen'), true, 'Tab nur über zwei Knöpfe');
        dlg.show({ request: 4, canStop: false, sessions: [{ jobId: null, state: 'running' }] });
        eq(one(dialog, 'close-background__hint').textContent, general, 'nur ohne Kennung: nur der allgemeine Satz, nie der Platzhalter');
        dlg.show({ request: 5, canStop: false, sessions: [{ jobId: 'aaaa1111', state: 'running' }, { jobId: 'bbbb2222', state: 'waiting' }] });
        eq(one(dialog, 'close-background__hint').textContent, 'Stoppen im Terminal mit claude stop aaaa1111. Stoppen im Terminal mit claude stop bbbb2222.', 'nur Kennungen: je ein Satz');
        """);

    [Fact]
    public void Gestapelte_Dialoge_teilen_den_Fokus_ohne_Rekursion() =>
        JsModule.Load("editor-choice.js", "close-background.js").Check(EditorChoiceTests.FakeDomBase + """

        const outside = document.createElement('button');
        document.body.append(outside);
        const editorRoot = document.createElement('div');
        editorRoot.setAttribute('aria-modal', 'true'); editorRoot.hidden = true;
        const closeRoot = document.createElement('div');
        closeRoot.setAttribute('aria-modal', 'true'); closeRoot.hidden = true;
        document.body.append(editorRoot, closeRoot);
        const sent = [];
        let focusCalls = 0;
        const origFocus = FakeElement.prototype.focus;
        FakeElement.prototype.focus = function (...a) { if (++focusCalls > 40) throw new Error('Rekursion'); return origFocus.apply(this, a); };
        const editor = createEditorChoice(editorRoot, { send: (t, f) => sent.push([t, f]), canRestore: () => true });
        const closer = createCloseBackground(closeRoot, { send: (t, f) => sent.push([t, f]), canRestore: () => true });
        outside.focus();
        editor.show({ request: 1, editors: [{ id: 'vscode', name: 'Code' }] });
        const editorFirst = button(editorRoot, 'Code');
        eq(document.activeElement === editorFirst, true, 'Editor-Dialog hat den Fokus');
        focusCalls = 0;
        closer.show({ request: 2, canStop: true, sessions: [{ jobId: 'abcd1234', state: 'running' }] });
        eq(focusCalls < 10, true, 'keine Rekursion');
        const keep = button(closeRoot, 'Weiterlaufen lassen');
        eq(document.activeElement === keep, true, 'Weiterlaufen lassen hat den Fokus und behält ihn');
        keep.fire('keydown', { key: 'Enter' });
        eq(sent, [['close-background-chosen', { request: 2, choice: 'keep' }]], 'Enter beantwortet nur den Schließ-Dialog');
        eq([editor.isOpen(), document.activeElement === editorFirst], [true, true], 'nach der Antwort Fokus zurück im Editor-Dialog');
        closer.show({ request: 3, canStop: true, sessions: [{ jobId: 'abcd1234', state: 'running' }] });
        closeRoot.fire('keydown', { key: 'Escape', target: document.activeElement });
        eq([sent.at(-1), document.activeElement === editorFirst, editor.isOpen()], [['close-background-chosen', { request: 3, choice: 'cancel' }], true, true], 'nach Esc wieder in Öffnen mit …');
        """);

    [Fact]
    public void Nur_die_Liste_rollt()
    {
        var css = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "cockpit.css"));
        string Rule(string selector)
        {
            var at = css.IndexOf(selector + " {", StringComparison.Ordinal);
            Assert.True(at >= 0, selector);
            return css[at..css.IndexOf('}', at)];
        }
        Assert.DoesNotContain("overflow", Rule(".close-background__panel"));
        // Ebene mit fester Zeile, sonst begrenzt max-height: 100% den Kasten nicht.
        Assert.Contains("grid-template-rows: minmax(0, 100%)", Rule(".close-background"));
        var files = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "css", "files.css"));
        var at = files.IndexOf(".editor-choice {", StringComparison.Ordinal);
        Assert.True(at >= 0, ".editor-choice");
        Assert.Contains("grid-template-rows: minmax(0, 100%)", files[at..files.IndexOf('}', at)]);
        var list = Rule(".close-background__list");
        Assert.Contains("overflow: auto", list);
        Assert.Contains("min-height: 0", list);
        var hint = Rule(".close-background__panel > .close-background__hint");
        Assert.Contains("overflow: auto", hint);
        Assert.Contains("min-height: 0", hint);
    }

    [Fact]
    public void Neue_Frage_beantwortet_die_alte_mit_cancel() => Check("""
        outside.focus();
        dlg.show(two(1));
        dlg.show(two(2));
        eq(answers(), [{ request: 1, choice: 'cancel' }], 'die offene mit cancel');
        dlg.show(two(2));
        for (const bad of [null, {}, { request: 0 }, { request: 1.5 }, { request: '3' }]) dlg.show(bad);
        eq([answers().length, dlg.isOpen()], [1, true], 'dieselbe und ungültige Fragen verworfen');
        button(dialog, 'Stoppen').fire('click', { detail: 1 });
        eq([answers().at(-1), document.activeElement === outside], [{ request: 2, choice: 'stop' }, true], 'Fokus auf das Element vor der ersten Frage');
        eq(answers().length, 2, 'jede Frage genau einmal');
        """);

    [Fact]
    public void Tasten_erreichen_das_Dokument_nicht() => Check("""
        dlg.show(two());
        const letter = key('x');
        eq([letter.stopped, letter.prevented], [true, false], 'andere Taste erreicht das Dokument nicht');
        eq(key('F', { code: 'KeyF', keyCode: 70, ctrlKey: true, shiftKey: true }).stopped, true, 'Strg+Umschalt+F auch nicht');
        const altF4 = key('F4', { code: 'F4', keyCode: 0x73, altKey: true });
        eq([altF4.stopped, altF4.prevented, dlg.isOpen(), answers()], [false, false, true, []], 'Alt+F4 geht durch und ist keine Antwort');
        outside.focus();
        eq(document.activeElement === button(dialog, 'Weiterlaufen lassen'), true, 'Fokus kommt in den Dialog zurück');
        const press = dialog.fire('mousedown', { target: one(dialog, 'close-background__panel') });
        eq(press.prevented, true, 'Druck auf den Kasten nimmt den Fokus nicht');
        """);

    [Fact]
    public void Kennungen_nur_als_Text() => Check("""
        dlg.show({ request: 1, canStop: true, sessions: [{ jobId: '<b>x</b>', state: '<i>bad</i>' }, 5, null] });
        eq(walk(dialog, n => n.tagName === 'B' || n.tagName === 'I').length, 0, 'kein Markup');
        eq(byClass(dialog, 'close-background__row').map(n => n.textContent), ['<b>x</b> · läuft'], 'Kennung als Text, Zustand unbekannt');
        """);

    // Dialog „Cockpit schließen“ englisch (Titel, Zeilen, Knöpfe, Sätze zum Stoppen im Terminal).
    [Fact]
    public void Schliessen_englisch() => JsModule.LoadWithQuery("?lang=en", "close-background.js").Check(EditorChoiceTests.FakeDomBase + Setup + """
        outside.focus();
        dlg.show(two());
        const title = walk(dialog, n => n.tagName === 'H2')[0];
        eq(title.textContent, 'Close the Cockpit', 'Titel');
        eq(one(dialog, 'close-background__text').textContent, '2 background sessions from this Cockpit keep running after closing.', 'Mehrzahl');
        eq(byClass(dialog, 'close-background__row').map(n => n.textContent), ['e111df78 · working', 'no short ID · waiting for you'], 'Zeilen');
        eq(buttons(dialog).map(b => b.textContent), ['Keep running', 'Stop', 'Cancel'], 'Knöpfe');
        eq(one(dialog, 'close-background__hint').textContent, 'Sessions without a short ID keep running.', 'Hinweis');
        dlg.show({ request: 5, canStop: false, sessions: [{ jobId: 'abcd1234', state: 'running' }, { jobId: null, state: 'blocked' }] });
        eq(one(dialog, 'close-background__hint').textContent,
          'Stop in the terminal with claude stop abcd1234. Stop in the terminal: claude agents --json lists the short IDs, claude stop with the short ID ends a session.',
          'ohne Stoppen: Sätze für das Terminal');
        """);
}
