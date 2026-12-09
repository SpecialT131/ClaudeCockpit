// FileDropTests.cs – Tests für file-drop.js (dropContent, installFileDrop)
// Zweck: prüft das Ablegen aus dem Explorer bzw. aus anderen Programmen: Dateien gehen als additionalObjects an den
//        Host, reiner Text wird eingefügt; dragover/drop über dem Terminal mit preventDefault (sonst navigierte
//        Chromium zur Datei); außerhalb des Terminals werden Dateien abgewiesen, Text behält sein Standardverhalten
//        (z. B. im Suchfeld). Ziel und Ereignisse sind Fälschungen in JS (kein DOM in Jint).
//        terminalDropHandlers (Rückrufe des Hauptfensters, nur das Terminal; vorher in start-page.js).
// Stand: 2026-11-20
namespace ClaudeCockpit.App.JsTests;

public sealed class FileDropTests
{
    private const string Rig = """
        function rig(inside = true) {
          const listeners = {};
          const target = { addEventListener: (type, fn) => { (listeners[type] = listeners[type] || []).push(fn); } };
          const posted = [];
          const pasted = [];
          installFileDrop(target, {
            accepts: node => inside && node === 'terminal',
            postFiles: files => posted.push(files),
            pasteText: text => pasted.push(text),
          });
          function fire(type, dataTransfer, node = 'terminal') {
            const ev = { type, target: node, dataTransfer, prevented: 0 };
            ev.preventDefault = () => { ev.prevented++; };
            for (const fn of listeners[type] || []) fn(ev);
            return ev;
          }
          return { posted, pasted, fire, listeners };
        }
        const FILE_A = { name: 'a b.txt' };
        const FILE_B = { name: 'c.png' };
        function files(...list) { return { files: list, types: ['Files'], getData: () => '', dropEffect: 'none' }; }
        function text(value) { return { files: [], types: ['text/plain'], getData: t => t === 'text/plain' ? value : '', dropEffect: 'none' }; }
        // Beim dragover gibt Chromium die Dateien noch nicht heraus, nur die Art („Files“).
        function dragFiles() { return { files: [], types: ['Files'], getData: () => '', dropEffect: 'none' }; }
        """;

    private static void Check(string body) => JsModule.Load("file-drop.js").Check(Rig + "\n" + body);

    [Fact]
    public void Dateien_gehen_an_den_Host() => Check("""
        const r = rig();
        const dt = files(FILE_A, FILE_B);
        const ev = r.fire('drop', dt);
        eq(ev.prevented, 1, 'preventDefault (sonst navigiert Chromium zur Datei)');
        eq(r.posted.length, 1, 'einmal an den Host');
        eq(r.posted[0] === dt.files, true, 'die Dateiliste selbst (additionalObjects)');
        eq(r.pasted, [], 'kein Text');
        """);

    [Fact]
    public void Reiner_Text_wird_eingefügt() => Check("""
        const r = rig();
        const ev = r.fire('drop', text('hallo\nwelt'));
        eq(ev.prevented, 1, 'preventDefault');
        eq(r.pasted, ['hallo\nwelt'], 'Text eingefügt');
        eq(r.posted, [], 'nichts an den Host');
        eq(r.fire('drop', text('')).prevented, 1, 'leerer Text: trotzdem behandelt');
        eq(r.pasted.length, 1, 'leerer Text wird nicht eingefügt');
        """);

    [Fact]
    public void Dragover_über_dem_Terminal_erlaubt_Kopieren() => Check("""
        const r = rig();
        for (const type of ['dragenter', 'dragover']) {
          const dt = dragFiles();
          const ev = r.fire(type, dt);
          eq(ev.prevented, 1, `${type}: preventDefault`);
          eq(dt.dropEffect, 'copy', `${type}: dropEffect copy`);
        }
        """);

    [Fact]
    public void Ablegen_außerhalb_des_Terminals() => Check("""
        const r = rig();
        const over = dragFiles();
        eq(r.fire('dragover', over, 'status-bar').prevented, 1, 'Dateien über der Statusleiste: preventDefault');
        eq(over.dropEffect, 'none', 'Dateien: dropEffect none');
        eq(r.fire('drop', files(FILE_A), 'status-bar').prevented, 1, 'Datei-Drop dort: preventDefault, keine Navigation');
        eq(r.posted, [], 'nichts an den Host');
        const overText = text('x');
        eq(r.fire('dragover', overText, 'search-input').prevented, 0, 'Text über dem Suchfeld: Standardverhalten');
        eq(overText.dropEffect, 'none', 'dropEffect unverändert');
        eq(r.fire('drop', text('x'), 'search-input').prevented, 0, 'Text-Drop ins Suchfeld: Standardverhalten');
        eq(r.pasted, [], 'nichts ins Terminal');
        """);

    [Fact]
    public void Terminal_noch_nicht_da() => Check("""
        const r = rig(false);
        eq(r.fire('drop', files(FILE_A)).prevented, 1, 'Datei-Drop vor dem Bau: preventDefault');
        eq(r.posted, [], 'nichts an den Host');
        """);

    // die Rückrufe für das Hauptfenster: nur über dem Terminal und erst, wenn es steht; Dateien als drop-files mit term, Text ins Terminal.
    [Fact]
    public void Rueckrufe_fuer_das_Terminal() => Check("""
        const inside = { inside: true };
        const terminalHost = { contains: n => n === inside };
        const posted = [];
        const pasted = [];
        let terminal = null;
        const webview = { postMessageWithAdditionalObjects: (json, list) => posted.push([JSON.parse(json), list]) };
        const h = terminalDropHandlers({ terminalHost, getTerminal: () => terminal, webview, term: 'main' });
        eq([h.accepts(inside), h.accepts({})], [false, false], 'vor dem Bau des Terminals: nichts');
        terminal = { pasteText: t => pasted.push(t) };
        eq([h.accepts(inside), h.accepts({})], [true, false], 'Terminal steht: nur über dem Terminal');
        const list = [FILE_A];
        h.postFiles(list);
        h.pasteText('hallo');
        eq(posted.length, 1, 'einmal an den Host');
        eq([posted[0][0], posted[0][1] === list, pasted], [{ type: 'drop-files', term: 'main' }, true, ['hallo']],
           'drop-files mit term und den Dateien selbst; Text ins Terminal');
        const none = terminalDropHandlers({ terminalHost, getTerminal: () => terminal, webview: null });
        none.postFiles(list);
        eq(posted.length, 1, 'ohne chrome.webview kein Fehler, nichts gesendet');
        const gone = terminalDropHandlers({ terminalHost, getTerminal: () => null, webview });
        gone.pasteText('weg');
        eq(pasted, ['hallo'], 'ohne Terminal wird Text verworfen');
        eq(JSON.stringify(Object.keys(h).sort()), JSON.stringify(['accepts', 'pasteText', 'postFiles']), 'Rückrufe für installFileDrop');
        """);

    [Fact]
    public void Inhalt_des_Ablegens() => Check("""
        eq(dropContent(files(FILE_A)).files.length, 1, 'Dateien');
        eq(dropContent(text('t')), { text: 't' }, 'Text');
        eq(dropContent({ files: [FILE_A], types: ['Files', 'text/plain'], getData: () => 'name' }).files.length, 1,
           'Dateien vor Text (Explorer liefert nur Dateien; Skizze der Vorklärungen)');
        eq(dropContent(text('')), null, 'leer');
        eq(dropContent(null), null, 'kein dataTransfer');
        eq(dropContent({}), null, 'ohne Felder');
        """);
}
