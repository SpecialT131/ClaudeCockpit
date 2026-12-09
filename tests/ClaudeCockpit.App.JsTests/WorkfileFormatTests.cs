// WorkfileFormatTests.cs – Tests für workfile-format.js
// Zweck: hält die Regeln des Reiters „Dateien“ fest: Gruppen „Zuletzt
//        geändert“ (höchstens drei, nur laufende Sitzung), „Geändert“ und „Gelesen“, Filter nach dem Pfad, Leersätze,
//        der Hinweis zur Shell, Zeile einer Datei (Symbol, Art, Pfad, +n −m, Zeit, wer, Zahl, Abzeichen „frühere
//        Sitzung“, Zeile zum Öffnen), die Nachricht des Agentenfensters und das Festhalten der
//        Reihenfolge, solange die Maus über der Liste ist. Zeiten lokal über new Date(2026, 9, 24, h, m), damit „14:02“
//        unabhängig von der Zeitzone gilt.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class WorkfileFormatTests
{
    private static void Check(string body) => JsModule.Load("workfile-format.js", "icons.js").Check(Helpers + body);

    private const string Helpers = """
        const t = (h, m) => new Date(2026, 9, 24, h, m).toISOString();
        const touch = (agentId, name, kind, last, x = {}) => ({ agentId, name, kind, first: last, last, count: 1, added: 0,
          removed: 0, line: 1, sessionId: 's1', currentSession: true, ...x });
        const e = (relPath, kind, last, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, first: last, last,
          lastChanged: kind === 'read' ? null : last, count: 1, added: 0, removed: 0, line: 1, hasChanges: kind !== 'read',
          currentSession: true, touches: [touch('main', 'Hauptsitzung', kind, last)], ...x });

        """;

    [Fact]
    public void Zuletzt_geändert_Geändert_Gelesen_und_frühere_Sitzung() => Check("""
        const files = [e('a.md', 'created', t(14, 5)), e('b.cs', 'modified', t(14, 4)), e('c.cs', 'staged', t(14, 3)),
          e('d.cs', 'modified', t(14, 2)), e('e.md', 'read', t(14, 6)),
          e('f.cs', 'modified', t(14, 9), { currentSession: false })];
        const g = groupFiles(files, {});
        eq(g.recent.map(x => x.relPath), ['a.md', 'b.cs', 'c.cs'], 'drei neueste Änderungen der laufenden Sitzung');
        eq(g.changed.map(x => x.relPath), ['f.cs', 'd.cs'], 'übrige Änderungen, neueste zuerst, frühere Sitzung dabei');
        eq(g.read.map(x => x.relPath), ['e.md'], 'gelesen');
        eq(g.hint, 'Per Shell (Bash, PowerShell) angelegte oder geänderte Dateien fehlen hier – „Im Ordner“ findet sie.', 'Hinweis');
        eq([g.hint === SHELL_HINT, RECENT_MAX, g.empty], [true, 3, ''], 'Hinweis als Konstante, höchstens drei, kein Leersatz');
        eq(fileRow(files[5], null).badgeSession, 'frühere Sitzung', 'Abzeichen');
        const a = groupFiles(files, { agentId: 'main' });
        eq([a.recent.length, a.changed.length], [0, 5], 'Detailansicht ohne „Zuletzt geändert“');
        eq(a.changed.map(x => x.relPath), ['f.cs', 'a.md', 'b.cs', 'c.cs', 'd.cs'], 'Detailansicht: alle Änderungen, neueste zuerst');
        eq(groupFiles(files, { includeReads: false }).read, [], 'ohne Gelesene');
        eq(groupFiles(null, {}).empty, 'Noch keine Dateien in dieser Sitzung.', 'keine Liste');
        """);

    [Fact]
    public void Zeile_einer_Datei() => Check("""
        const f = e('src\\Tracker.cs', 'modified', t(14, 2), { added: 12, removed: 3, count: 3, line: 12,
          touches: [touch('main', 'Hauptsitzung', 'modified', t(14, 2), { count: 1, added: 7, removed: 2, line: 12 }),
                    touch('a1', 'Explore', 'modified', t(14, 0), { count: 2, added: 5, removed: 1, line: 7 })] });
        eq(fileRow(f, null), {
          icon: KINDS.modified.icon, kindLabel: 'geändert', path: 'src\\Tracker.cs',
          title: 'C:\\p\\src\\Tracker.cs\ngeändert · Hauptsitzung, Explore · 3 Zugriffe',
          delta: '+12 \u22123', time: '14:02', who: 'Haupt, Explore', count: '3×', badgeSession: '', line: 12,
        }, 'geänderte Datei, zwei Agenten');
        eq(fileRow(f, null).delta.charCodeAt(4), 0x2212, 'Minuszeichen U+2212');
        eq([fileRow(e('n.md', 'created', t(9, 7)), null).icon, fileRow(e('n.md', 'created', t(9, 7)), null).kindLabel,
            fileRow(e('n.md', 'created', t(9, 7)), null).time], [KINDS.created.icon, 'neu angelegt', '09:07'], 'neu angelegt');
        const s = fileRow(e('s.cs', 'staged', t(14, 3)), null);
        eq([s.icon, s.kindLabel], [KINDS.staged.icon, 'vorgemerkt'], 'vorgemerkt');
        eq(new Set(Object.values(KINDS).map(k => k.icon)).size, 4, 'vier verschiedene Symbole');
        eq(Object.entries(KINDS).map(([k, v]) => [k, v.icon, Object.hasOwn(ICONS, v.icon), v.label, Object.hasOwn(v, 'symbol')]),
          [['created', 'added', true, 'neu angelegt', false], ['modified', 'changed', true, 'geändert', false],
           ['staged', 'pending', true, 'vorgemerkt', false], ['read', 'text', true, 'gelesen', false]], 'KINDS: Symbol-Namen aus ICONS, kein Zeichen (P-14)');
        const r = fileRow(e('CLAUDE.md', 'read', t(14, 6), { line: 40 }), null);
        eq([r.icon, r.kindLabel, r.delta, r.time, r.line], [KINDS.read.icon, 'gelesen', '', '14:06', 40], 'gelesen: ohne +n −m, Zeit des Lesens');
        const one = fileRow(e('x.md', 'modified', t(14, 2)), null);
        eq([one.count, one.title], ['', 'C:\\p\\x.md\ngeändert · Hauptsitzung · 1 Zugriff'], 'ein Zugriff: ohne Zahl, Einzahl im Titel');
        const three = fileRow(e('y.cs', 'modified', t(14, 2), { touches: [touch('main', 'Hauptsitzung', 'modified', t(14, 2)),
          touch('a1', 'Explore', 'read', t(14, 1)), touch('a2', 'Plan', 'read', t(13, 0))] }), null);
        eq([three.who, three.title.split('\n')[1]], ['Haupt, Explore +1', 'geändert · Hauptsitzung, Explore, Plan · 1 Zugriff'],
           'höchstens zwei Namen, Rest „+n“; im Titel alle');
        const outside = fileRow(e('z.md', 'modified', t(14, 2), { relPath: null, path: 'D:\\anders\\z.md' }), null);
        eq(outside.path, 'D:\\anders\\z.md', 'außerhalb des Arbeitsordners: voller Pfad');
        eq(fileRow(f, 'a1'), {
          icon: KINDS.modified.icon, kindLabel: 'geändert', path: 'src\\Tracker.cs',
          title: 'C:\\p\\src\\Tracker.cs\ngeändert · 2 Zugriffe',
          delta: '+5 −1', time: '14:00', who: '', count: '2×', badgeSession: '', line: 7,
        }, 'Detailansicht: Art, +n −m, Zeit, Zahl und Zeile aus dem Touch des Agenten');
        const old = fileRow(e('o.cs', 'modified', t(8, 0), { currentSession: false,
          touches: [touch('main', 'Hauptsitzung', 'modified', t(8, 0), { currentSession: false })] }), 'main');
        eq(old.badgeSession, 'frühere Sitzung', 'Abzeichen auch in der Detailansicht');
        eq([fileRow(e('b.md', 'modified', 'kaputt'), null).time, fileRow(e('b.md', 'modified', t(1, 1), { line: 0 }), null).line],
           ['', 1], 'ungültige Zeit → leer, ungültige Zeile → 1');
        """);

    [Fact]
    public void Filter_nach_Pfad() => Check("""
        const f = e('src\\Tracker.cs', 'modified', t(14, 2));
        eq(matchesFilter(f, ''), true, 'leer trifft alles');
        eq(matchesFilter(f, 'TRACKER'), true, 'Groß- und Kleinschreibung egal');
        eq(matchesFilter(f, 'src/tr'), true, '/ und \\ gleich');
        eq(matchesFilter(f, '  tracker '), true, 'Leerraum am Rand zählt nicht');
        eq(matchesFilter(f, 'xyz'), false, 'kein Treffer');
        eq(matchesFilter(f, 'C:\\p'), false, 'nur der relative Pfad');
        eq(matchesFilter(e('q.md', 'read', t(1, 1), { relPath: null, path: 'D:\\docs\\q.md' }), 'docs'), true, 'ohne relPath: voller Pfad');
        const files = [e('src\\a.cs', 'modified', t(14, 5)), e('b.md', 'modified', t(14, 4)), e('src\\c.cs', 'read', t(14, 3)),
          e('d.cs', 'modified', t(14, 2), { currentSession: false })];
        const g = groupFiles(files, { filter: 'cs' });
        eq([g.recent.map(x => x.relPath), g.changed.map(x => x.relPath), g.read.map(x => x.relPath)],
           [['src\\a.cs'], ['d.cs'], ['src\\c.cs']], 'Filter wirkt in allen drei Gruppen');
        """);

    [Fact]
    public void Leersätze() => Check("""
        eq(groupFiles([], {}).empty, 'Noch keine Dateien in dieser Sitzung.', 'Sitzung leer');
        eq(groupFiles([], { agentId: 'a1' }).empty, 'Dieser Agent hat noch keine Dateien angefasst.', 'Agent leer');
        eq(groupFiles([e('a.md', 'created', t(1, 1))], { filter: 'zzz' }).empty, 'Keine Datei passt zum Filter.', 'Filter ohne Treffer');
        eq(groupFiles([e('a.md', 'created', t(1, 1))], { filter: 'a' }).empty, '', 'sonst leer');
        eq(groupFiles([], {}).hint, SHELL_HINT, 'Hinweis auch bei leerer Liste');
        """);

    // Das Agentenfenster hat keine Vorschau. Programmdateien öffnen dort direkt im Editor, alles andere
    // zeigt das Hauptfenster, das mit seinem Stand der Workfiles neu entscheidet (auch „Änderungen“).
    [Fact]
    public void Agentenfenster_öffnet_Programmdateien_direkt_und_sonst_im_Hauptfenster() => Check("""
        eq(openMessage({ open: 'editor', line: 7 }, { path: 'C:\\p\\a.cs' }), ['open-file', { path: 'C:\\p\\a.cs', line: 7 }], 'Editor');
        eq(openMessage({ open: 'preview', line: 1, query: 'runbook' }, { path: 'C:\\p\\a.md' }),
           ['show-in-main', { path: 'C:\\p\\a.md', line: 1, query: 'runbook' }], 'Vorschau im Hauptfenster');
        eq(openMessage({ open: 'changes', view: 'changes', line: 12, query: null }, { path: 'C:\\p\\b.cs' }),
           ['show-in-main', { path: 'C:\\p\\b.cs', line: 12 }], 'Änderungen: das Hauptfenster entscheidet neu; query null fehlt');
        eq(openMessage({ open: 'preview', view: 'preview', line: null, query: null }, { path: 'C:\\p\\c.md' }),
           ['show-in-main', { path: 'C:\\p\\c.md' }], 'ohne Zeile und Suchtext nur der Pfad');
        eq(openMessage({ open: 'editor', line: null }, { path: 'C:\\p\\d.cs' }), ['open-file', { path: 'C:\\p\\d.cs', line: 1 }], 'Editor ohne Zeile → 1');
        """);

    // Regel des Bereichs (Listen sortieren nicht um, solange die Maus darüber ist): Was schon zu sehen war, bleibt in
    // seiner Gruppe an seiner Stelle; Neues kommt ans Ende seiner Gruppe; Verschwundenes fällt weg.
    [Fact]
    public void Reihenfolge_bleibt_unter_der_Maus() => Check("""
        const keyOf = x => x.k;
        const prev = { recent: ['a', 'b'], changed: ['c', 'd'], read: ['r'] };
        const next = { recent: [{ k: 'd' }, { k: 'a' }, { k: 'n' }], changed: [{ k: 'b' }, { k: 'c' }], read: [{ k: 's' }] };
        const held = holdOrder(prev, next, keyOf);
        eq([held.recent.map(keyOf), held.changed.map(keyOf), held.read.map(keyOf)],
           [['a', 'b', 'n'], ['c', 'd'], ['s']], 'alte Stellen bleiben, Neues am Ende seiner Gruppe, r ist weg');
        eq(held.recent[1] === next.changed[0], true, 'die Einträge selbst sind die neuen (Inhalt aktuell)');
        eq(holdOrder(null, next, keyOf).recent.map(keyOf), ['d', 'a', 'n'], 'ohne vorige Anordnung unverändert');
        """);

    // Beschriftungen über den Schlüssel (key) der Art; die Auswahl (Gruppen, Symbole) bleibt unverändert.
    [Fact]
    public void Fakten_englisch() => JsModule.LoadWithQuery("?lang=en", "workfile-format.js", "icons.js").Check(Helpers + """
        eq(Object.entries(KINDS).map(([k, v]) => [k, v.label]),
          [['created', 'created'], ['modified', 'changed'], ['staged', 'staged'], ['read', 'read']], 'Beschriftung je key');
        const f = e('src\\Tracker.cs', 'modified', t(14, 2), { added: 12, removed: 3, count: 3, line: 12,
          touches: [touch('main', 'Hauptsitzung', 'modified', t(14, 2), { count: 1, added: 7, removed: 2, line: 12 }),
                    touch('a1', 'Explore', 'modified', t(14, 0), { count: 2, added: 5, removed: 1, line: 7 })] });
        const row = fileRow(f, null);
        eq([row.kindLabel, row.title, row.who, row.count, row.icon], ['changed', 'C:\\p\\src\\Tracker.cs\nchanged · Hauptsitzung, Explore · 3 accesses', 'Main, Explore', '3×', KINDS.modified.icon],
          'Zeile');
        eq(fileRow(e('a.md', 'read', t(9, 7)), null).title.endsWith('1 access'), true, 'ein Zugriff');
        eq(fileRow(e('f.cs', 'modified', t(14, 9), { currentSession: false }), null).badgeSession, 'earlier session', 'Abzeichen');
        """);

    [Fact]
    public void Workfiles_englisch() => JsModule.LoadWithQuery("?lang=en", "workfile-format.js", "icons.js").Check(Helpers + """
        const files = [e('a.md', 'created', t(14, 5))];
        eq(groupFiles(files, {}).hint, 'Files created or changed via shell (Bash, PowerShell) are missing here – "In folder" finds them.', 'Hinweis');
        eq(groupFiles(null, {}).empty, 'No files in this session yet.', 'Sitzung leer');
        eq(groupFiles(null, { agentId: 'main' }).empty, 'This agent has not touched any files yet.', 'Agent leer');
        eq(groupFiles(files, { filter: 'zzz' }).empty, 'No file matches the filter.', 'Filter');
        eq(/[äöüÄÖÜß„“]/.test(groupFiles(null, {}).hint + groupFiles(null, {}).empty), false, 'kein deutsches Zeichen');
        """);
}
