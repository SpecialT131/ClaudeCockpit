// FileMenuTests.cs – Tests für file-menu.js
// Zweck: prüft die reine Regel, welche Einträge eine Zeile je Liste bekommt (Reihenfolge „Diff gegen HEAD“, „Im Editor
//        öffnen“, „Im Explorer zeigen“, „Pfad kopieren“, „Relativen Pfad kopieren“; was nicht passt, fehlt), die Nachricht
//        an den Host je Eintrag (open-file mit ganzer Zeile ≥ 1, sonst 1; reveal-file; clipboard-write) und dass
//        createFileMenu die Zeile beim Öffnen festhält: Ändert der Aufrufer sie danach (neue Daten des Hosts),
//        wirkt die Wahl auf die alte. Das Menü selbst ist hier ein Schein-Objekt; context-menu.js prüft ContextMenuTests.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class FileMenuTests
{
    private static void Check(string body) => JsModule.Load("file-menu.js").Check(body);

    [Fact]
    public void Einträge_je_Liste() => Check("""
        const ids = row => fileMenuItems(row).map(i => i.id);
        eq(ids({ list: 'workfiles', path: 'C:\\p\\a.cs', relPath: 'a.cs', line: 3 }), ['editor', 'reveal', 'copy-path', 'copy-rel'], 'Workfile');
        eq(ids({ list: 'workfiles', path: 'C:\\p\\a.cs', relPath: null }), ['editor', 'reveal', 'copy-path'], 'Workfile ohne relPath');
        eq(ids({ list: 'workfiles', path: 'C:\\p\\a.cs', relPath: '' }), ['editor', 'reveal', 'copy-path'], 'Workfile mit leerem relPath');
        eq(ids({ list: 'folder', path: 'C:\\p\\a.cs', relPath: 'a.cs', line: 12 }), ['editor', 'reveal', 'copy-path', 'copy-rel'], 'Ordnersuche wie Workfile');
        eq(ids({ list: 'git', path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', canDiff: true, canOpen: true }),
           ['diff', 'editor', 'reveal', 'copy-path', 'copy-rel'], 'git geändert');
        eq(ids({ list: 'git', path: 'C:\\p\\a.txt', relPath: 'a.txt', canDiff: false, canOpen: true }),
           ['editor', 'reveal', 'copy-path', 'copy-rel'], 'git nicht verfolgt: ohne Diff');
        eq(ids({ list: 'git', path: 'C:\\p\\weg.cs', relPath: 'weg.cs', canDiff: true, canOpen: false }),
           ['diff', 'copy-path', 'copy-rel'], 'git gelöscht: weder Editor noch Explorer');
        eq(ids({ list: 'git', path: 'C:\\p\\neu\\', relPath: 'neu\\', canDiff: false, canOpen: false, folder: true }),
           ['reveal', 'copy-path', 'copy-rel'], 'git Ordner: nur Explorer und Kopieren');
        eq(ids({ list: 'git', path: 'D:\\anders\\x.cs', relPath: 'D:\\anders\\x.cs', canDiff: true, canOpen: true }),
           ['diff', 'editor', 'reveal', 'copy-path'], 'außerhalb des Arbeitsordners (relPath = path): ohne Relativen Pfad (P6)');
        eq(ids({ list: 'workfiles', path: '', relPath: 'a.cs' }), [], 'ohne Pfad: keine Einträge');
        eq(ids(null), [], 'ohne Zeile: keine Einträge');
        eq(fileMenuItems({ list: 'git', path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', canDiff: true, canOpen: true }),
           [{ id: 'diff', label: 'Diff gegen HEAD' }, { id: 'editor', label: 'Im Editor öffnen' },
            { id: 'reveal', label: 'Im Explorer zeigen' }, { id: 'copy-path', label: 'Pfad kopieren' },
            { id: 'copy-rel', label: 'Relativen Pfad kopieren' }], 'Texte der vollen git-Zeile');
        """);

    [Fact]
    public void Nachricht_je_Eintrag() => Check("""
        const row = { list: 'folder', path: 'C:\\p\\a.cs', relPath: 'a.cs', line: 12 };
        eq(fileMenuMessage('editor', row), ['open-file', { path: 'C:\\p\\a.cs', line: 12 }], 'editor mit Zeile 12');
        eq(fileMenuMessage('editor', { ...row, line: 0 }), ['open-file', { path: 'C:\\p\\a.cs', line: 1 }], 'Zeile 0 → 1');
        eq(fileMenuMessage('editor', { ...row, line: 2.5 }), ['open-file', { path: 'C:\\p\\a.cs', line: 1 }], 'Zeile 2.5 → 1');
        eq(fileMenuMessage('editor', { list: 'workfiles', path: 'C:\\p\\a.cs' }), ['open-file', { path: 'C:\\p\\a.cs', line: 1 }], 'ohne Zeile → 1');
        eq(fileMenuMessage('editor', { ...row, line: '7' }), ['open-file', { path: 'C:\\p\\a.cs', line: 1 }], 'Zeile als Text → 1');
        eq(fileMenuMessage('reveal', row), ['reveal-file', { path: 'C:\\p\\a.cs' }], 'reveal');
        eq(fileMenuMessage('copy-path', row), ['clipboard-write', { text: 'C:\\p\\a.cs' }], 'copy-path');
        eq(fileMenuMessage('copy-rel', row), ['clipboard-write', { text: 'a.cs' }], 'copy-rel');
        eq(fileMenuMessage('diff', row), null, 'diff geht nicht an den Host');
        eq(fileMenuMessage('x', row), null, 'unbekannt');
        """);

    [Fact]
    public void Menü_hält_die_Zeile_beim_Öffnen_fest() => Check("""
        // Schein-Menü mit dem Vertrag aus context-menu.js: open(spec) → boolean, closeIfDetached, contains.
        const specs = [];
        const detached = [];
        const menu = {
          open: spec => { specs.push(spec); return true; },
          closeIfDetached: options => detached.push(options),
          contains: node => node === 'im-menü',
        };
        const sent = [];
        const diffs = [];
        const copied = [];
        const fm = createFileMenu({ menu, send: (type, fields) => sent.push([type, fields]),
          onDiff: (path, trigger) => diffs.push([path, trigger ? trigger.type : 'ohne']), onCopied: text => copied.push(text) });
        const row = { list: 'git', path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', line: 5, canDiff: true, canOpen: true };
        const anchor = { id: 'zeile' };
        const fallback = () => {};
        const ev = { type: 'keydown' };
        eq(fm.show(row, { via: 'keyboard', point: null, restore: anchor, key: ev, anchor, fallback }), true, 'show gibt open zurück');
        const spec = specs[0];
        eq([spec.items.map(i => i.id), spec.via, spec.point, spec.restore === anchor, spec.key === ev, spec.anchor === anchor,
            spec.fallback === fallback, typeof spec.onChoose],
           [['diff', 'editor', 'reveal', 'copy-path', 'copy-rel'], 'keyboard', null, true, true, true, true, 'function'],
           'Einträge der Zeile und place unverändert weiter');
        // Neue Daten des Hosts: der Aufrufer ändert seine Zeile (oder legt eine neue an).
        row.path = 'C:\\p\\andere.cs';
        row.relPath = 'andere.cs';
        row.line = 99;
        spec.onChoose('editor', ev);
        spec.onChoose('copy-rel', ev);
        spec.onChoose('copy-path', { type: 'click' });
        spec.onChoose('reveal', ev);
        eq(sent, [['open-file', { path: 'C:\\p\\src\\b.cs', line: 5 }], ['clipboard-write', { text: 'src\\b.cs' }],
                  ['clipboard-write', { text: 'C:\\p\\src\\b.cs' }], ['reveal-file', { path: 'C:\\p\\src\\b.cs' }]],
           'die Wahl wirkt auf die Zeile beim Öffnen (R5)');
        eq(copied, ['Relativer Pfad kopiert.', 'Pfad kopiert.'], 'Rückmeldung der Kopien (P10)');
        sent.length = 0;
        spec.onChoose('diff', ev);
        eq([diffs, sent], [[['C:\\p\\src\\b.cs', 'keydown']], []], 'diff → onDiff mit dem Auslöser, nichts gesendet');
        spec.onChoose('x', ev);
        eq([sent, diffs.length, copied.length], [[], 1, 2], 'unbekannter Eintrag: nichts');
        fm.closeIfDetached({ refocus: false });
        eq([detached, fm.contains('im-menü'), fm.contains('anderes')], [[{ refocus: false }], true, false], 'closeIfDetached und contains reichen durch');
        """);
    [Fact]
    public void Liste_usage_wie_workfiles_ohne_Diff() => Check("""
        const ids = row => fileMenuItems(row).map(i => i.id);
        eq(ids({ list: 'usage', path: 'C:\\p\\CLAUDE.md', line: 1 }), ['editor', 'reveal', 'copy-path'], 'Reiter „Nutzung“: Editor, Explorer, Pfad kopieren');
        eq(fileMenuItems({ list: 'usage', path: 'C:\\p\\CLAUDE.md' }).map(i => i.label), ['Im Editor öffnen', 'Im Explorer zeigen', 'Pfad kopieren'], 'Texte');
        eq([fileMenuMessage('editor', { list: 'usage', path: 'C:\\p\\CLAUDE.md', line: 1 }), fileMenuMessage('reveal', { path: 'C:\\p\\CLAUDE.md' }),
            fileMenuMessage('copy-path', { path: 'C:\\p\\CLAUDE.md' })],
           [['open-file', { path: 'C:\\p\\CLAUDE.md', line: 1 }], ['reveal-file', { path: 'C:\\p\\CLAUDE.md' }], ['clipboard-write', { text: 'C:\\p\\CLAUDE.md' }]],
           'nur vorhandene Nachrichten (open-file, reveal-file, clipboard-write; der Host prüft mit UrlPolicy)');
        """);

    [Fact]
    public void Eintraege_englisch() => JsModule.LoadWithQuery("?lang=en", "file-menu.js").Check("""
        eq(fileMenuItems({ list: 'git', path: 'C:\\p\\src\\b.cs', relPath: 'src\\b.cs', canDiff: true, canOpen: true }),
           [{ id: 'diff', label: 'Diff against HEAD' }, { id: 'editor', label: 'Open in editor' },
            { id: 'reveal', label: 'Show in Explorer' }, { id: 'copy-path', label: 'Copy path' },
            { id: 'copy-rel', label: 'Copy relative path' }], 'Texte der vollen git-Zeile');
        const shown = []; const copied = [];
        const menu = { open: spec => { shown.push(spec); return true; }, closeIfDetached() {}, contains: () => false, pressedKey: () => null };
        const fm = createFileMenu({ menu, send: () => {}, onCopied: text => copied.push(text) });
        fm.show({ list: 'workfiles', path: 'C:\\p\\a.cs', relPath: 'a.cs' }, {});
        shown[0].onChoose('copy-path', null);
        shown[0].onChoose('copy-rel', null);
        eq(copied, ['Path copied.', 'Relative path copied.'], 'Rückmeldung nach dem Kopieren');
        eq(fileMenuMessage('editor', { path: 'C:\\p\\a.cs', line: 4 }), ['open-file', { path: 'C:\\p\\a.cs', line: 4 }], 'Nachricht unverändert');
        """);
}
