// FileKindsTests.cs – Tests für file-kinds.js (Arten der Dateien, Klick nach Tabelle 13.5, Ansicht, Pfadschlüssel)
// Zweck: Was ein Klick auf eine Datei öffnet: Doku als Vorschau (ein
//        Inhaltstreffer belegt die Suche im Reiter vor), Text und Dateien ohne Endung als Vorschau an der Zeile,
//        Programmdateien in der Sitzung geändert als „Änderungen“, sonst im Editor (Inhaltstreffer → Editor vor
//        „Änderungen“). Ordnerpfade (\ am Ende) öffnen nie einen Reiter. Ein ausdrückliches
//        view „changes“ öffnet immer den Reiter, die Editor-Entscheidung gilt nur ohne view.
//        Ansicht nach Größe und Art, pathKey als einziger Schlüssel für
//        Pfadvergleiche. Teil B: Linkziele zerlegen,
//        relative Pfade gegen die Datei und Wurzel-Links gegen den Arbeitsordner auflösen (resolveFromRoot), beides
//        für Links und Bilder in resolveFileTarget.
// Stand: 2026-10-25
namespace ClaudeCockpit.App.JsTests;

public sealed class FileKindsTests
{
    private static void Check(string body) => JsModule.Load("file-kinds.js").Check(body);

    [Fact]
    public void Klick_nach_Tabelle_13_5() => Check("""
        const a = r => { const x = clickAction(r); return [x.open, x.view, x.line, x.query]; };
        eq(a({ path: 'C:\\p\\docs\\plan.md' }), ['preview', 'preview', null, null], 'Doku');
        eq(a({ path: 'C:\\p\\docs\\plan.md', line: 12, query: 'Runbook' }), ['preview', 'preview', null, 'Runbook'], 'Doku-Inhaltstreffer: Suche vorbelegt');
        eq(a({ path: 'C:\\p\\app.LOG', line: 40, query: 'error' }), ['preview', 'preview', 40, null], 'Text-Inhaltstreffer: Zeile');
        eq(a({ path: 'C:\\p\\src\\a.cs', changedInSession: true, line: 17 }), ['changes', 'changes', 17, null], 'geändertes Programm');
        eq(a({ path: 'C:\\p\\src\\a.cs', changedInSession: true, line: 88, query: 'Foo' }), ['editor', null, 88, null], 'Inhaltstreffer → Editor');
        eq(a({ path: 'C:\\p\\src\\a.cs', line: 120 }), ['editor', null, 120, null], 'gelesen: offset');
        eq(a({ path: 'C:\\p\\src\\a.cs', line: 0 }), ['editor', null, 1, null], 'ungültige Zeile → 1');
        eq(a({ path: 'C:\\p\\Makefile' }), ['preview', 'preview', null, null], 'ohne Endung: Host entscheidet');
        eq(a({ path: 'C:\\p\\.gitignore' }), ['preview', 'preview', null, null], 'Punktdatei = ohne Endung');
        eq(a({ path: 'C:\\p\\bild.png' }), ['editor', null, 1, null], 'alles andere → Editor');
        """);

    [Fact]
    public void Zeilen_und_Suchtext_werden_geprüft() => Check("""
        const a = r => { const x = clickAction(r); return [x.open, x.line, x.query]; };
        eq(a({ path: 'C:\\p\\a.txt', line: 10000000 }), ['preview', 10000000, null], 'Obergrenze');
        eq(a({ path: 'C:\\p\\a.txt', line: 10000001 }), ['preview', null, null], 'über der Grenze: keine Zeile');
        eq(a({ path: 'C:\\p\\a.txt', line: 2.5 }), ['preview', null, null], 'keine ganze Zahl');
        eq(a({ path: 'C:\\p\\a.txt', line: '7' }), ['preview', null, null], 'Text statt Zahl');
        eq(a({ path: 'C:\\p\\a.cs', changedInSession: true }), ['changes', 1, null], 'Änderungen ohne Zeile → 1');
        eq(a({ path: 'C:\\p\\a.cs', line: -3 }), ['editor', 1, null], 'Editor: negative Zeile → 1');
        eq(a({ path: 'C:\\p\\a.md', query: '' }), ['preview', null, null], 'leerer Suchtext');
        eq(a({ path: 'C:\\p\\a.md', query: 7 }), ['preview', null, null], 'Suchtext keine Zeichenkette');
        eq(a({ path: 'C:\\p\\a.cs', changedInSession: true, query: '' }), ['changes', 1, null], 'leerer Suchtext ist kein Inhaltstreffer');
        """);

    [Fact]
    public void Ordner_öffnen_nie_einen_Reiter() => Check("""
        const a = r => { const x = clickAction(r); return [x.open, x.view, x.line, x.query]; };
        eq(a({ path: 'C:\\p\\neuer ordner\\' }), ['editor', null, 1, null], 'nicht verfolgter Ordner (git)');
        eq(a({ path: 'C:/p/neu/', changedInSession: true, line: 5, query: 'x' }), ['editor', null, 1, null], 'auch mit /');
        eq(baseName('C:\\p\\neu\\'), '', 'kein Name');
        """);

    [Fact]
    public void Ausdrückliche_Ansicht_vor_der_Editor_Entscheidung() => Check("""
        const d = (r, e) => { const x = openDecision(r, e); return [x.open, x.kind, x.view, x.line, x.query]; };
        eq(d({ path: 'C:\\p\\src\\a.cs', view: 'changes' }), ['changes', 'program', 'changes', 1, null], 'Programm ohne Änderung in der Sitzung, Diff gegen HEAD → Reiter, nicht Editor');
        eq(d({ path: 'C:\\p\\src\\a.cs', view: 'changes', line: 30 }), ['changes', 'program', 'changes', 30, null], 'mit Zeile');
        eq(d({ path: 'C:\\p\\src\\a.cs' }), ['editor', 'program', null, 1, null], 'ohne Ansicht: Editor');
        eq(d({ path: 'C:\\p\\src\\a.cs', line: 9 }, { hasChanges: true }), ['changes', 'program', 'changes', 9, null], 'hasChanges aus den Workfiles');
        eq(d({ path: 'C:\\p\\src\\a.cs', changedInSession: false }, { hasChanges: true }), ['editor', 'program', null, 1, null], 'ausdrücklich nicht geändert');
        eq(d({ path: 'C:\\p\\src\\a.cs', view: 'preview' }), ['editor', 'program', null, 1, null], 'Programmdateien nie als Vorschau');
        eq(d({ path: 'C:\\p\\src\\a.cs', view: 'preview', changedInSession: true }), ['changes', 'program', 'changes', 1, null], 'geändert: nur Änderungen');
        eq(d({ path: 'C:\\p\\docs\\plan.md', view: 'changes', line: 4 }), ['changes', 'doc', 'changes', 4, null], 'Doku: Änderungen');
        eq(d({ path: 'C:\\p\\docs\\plan.md', query: 'Runbook' }), ['preview', 'doc', 'preview', null, 'Runbook'], 'Doku: Vorschau mit Suche');
        eq(d({ path: 'C:\\p\\a.log', view: 'preview', line: 7 }), ['preview', 'text', 'preview', 7, null], 'Text an der Zeile');
        eq(d({ path: 'C:\\p\\a.log', view: 'quatsch' }), ['preview', 'text', 'preview', null, null], 'unbekannte Ansicht zählt nicht');
        eq(d({ path: 'C:\\p\\neu\\', view: 'changes' }), ['editor', 'unknown', null, 1, null], 'Ordner: nie ein Reiter');
        """);

    [Fact]
    public void Arten_und_Modus() => Check("""
        for (const p of ['a.md', 'b.markdown', 'C:\\p\\X.MD']) eq(fileKind(p), 'doc', p);
        for (const p of ['a.txt', 'a.log', 'a.json', 'a.xml', 'a.jsonl', 'a.yaml', 'a.yml', 'a.csv', 'A.LOG', 'B.Json', 'C.YML'])
          eq(fileKind(p), 'text', p);
        eq(fileKind('C:\\p\\src\\x.cs'), 'program', '.cs');
        eq(fileKind('C:\\p\\Makefile'), 'unknown', 'ohne Endung');
        eq(fileKind('C:\\p\\.env'), 'unknown', 'Punktdatei');
        eq([textFlavor('a.json'), textFlavor('a.JSONL'), textFlavor('a.xml'), textFlavor('a.log'), textFlavor('a.txt'), textFlavor('Makefile')],
           ['json', 'json', 'xml', 'log', 'plain', 'plain'], 'Färbung');
        eq(viewMode({ path: 'a.md', binary: false, truncated: false, totalBytes: 524288 }), 'markdown', 'genau an der Grenze');
        eq(viewMode({ path: 'a.md', binary: false, truncated: false, totalBytes: 524289 }), 'text', 'über der Grenze');
        eq(viewMode({ path: 'a.md', binary: false, truncated: true, totalBytes: 100 }), 'text', 'gekürzt');
        eq(viewMode({ path: 'a.md', binary: true, truncated: false, totalBytes: 10 }), 'binary', 'binär vor allem anderen');
        eq(viewMode({ path: 'a.txt', binary: false, truncated: false, totalBytes: 10 }), 'text', 'Text');
        eq(MARKDOWN_MAX_BYTES, 524288, 'E17');
        eq(pathKey('c:/P/A.md') === pathKey('C:\\p\\a.md'), true, 'Schlüssel');
        eq(pathKey('C:\\p\\a.md') === pathKey('C:\\p\\b.md'), false, 'andere Datei');
        eq([baseName('C:\\p\\docs\\plan.md'), baseName('docs/plan.md'), baseName('plan.md')], ['plan.md', 'plan.md', 'plan.md'], 'Name');
        """);

    [Fact]
    public void Links_zerlegen() => Check("""
        const s = h => splitHref(h);
        eq(s('https://e.com/x#y'), { kind: 'web', target: 'https://e.com/x#y', fragment: '' }, 'Web unverändert');
        eq(s('MAILTO:a@b.de'), { kind: 'web', target: 'MAILTO:a@b.de', fragment: '' }, 'mailto, Schema groß');
        eq(s('#Abschnitt%20Zwei'), { kind: 'anchor', target: '', fragment: 'Abschnitt Zwei' }, 'Sprungmarke entschlüsselt');
        eq(s('#'), { kind: 'anchor', target: '', fragment: '' }, 'leere Sprungmarke');
        eq(s('docs/Pl%C3%A4ne.md#a'), { kind: 'file', target: 'docs/Pläne.md', fragment: 'a' }, 'Datei mit Sprungmarke');
        eq(s('..%5Cx.md'), { kind: 'file', target: '..\\x.md', fragment: '' }, 'kodierter Rückstrich');
        eq(s('C:/x/y.md'), { kind: 'file', target: 'C:/x/y.md', fragment: '' }, 'Laufwerk ist kein Schema');
        eq(s('docs/x.md?raw=1'), { kind: 'file', target: 'docs/x.md', fragment: '' }, 'Abfrage fällt weg');
        eq(s('docs/x.md?raw=1#b%20c'), { kind: 'file', target: 'docs/x.md', fragment: 'b c' }, 'Abfrage und Sprungmarke');
        eq(s('x.md#a?b#c'), { kind: 'file', target: 'x.md', fragment: 'a?b#c' }, 'Sprungmarke ab dem ersten #');
        eq(s('/docs/x.md'), { kind: 'file', target: '/docs/x.md', fragment: '' }, 'Wurzel-Link (Ruling C2, L-C2)');
        eq(s('\\docs\\x.md'), { kind: 'file', target: '\\docs\\x.md', fragment: '' }, 'Wurzel-Link mit Rückstrich');
        for (const h of ['javascript:alert(1)', 'java%09script:alert(1)', 'java\tscript:alert(1)', 'data:image/png;base64,x', 'file:///C:/x',
                         'vbscript:x', '//server/x', '%5C%5Cserver%5Cx', '/\\x', '\\/x', '%2F%2Fserver/x', 'x.md:strom', 'x%3Astrom',
                         'C:x.md', 'C%3Ax.md', '%E0%A4%A', 'a%00b', 'docs/a.md#%E0%A4%A', '?x', '', ' javascript:alert(1)'])
          eq(s(h).kind, 'none', h);
        eq(s('javascript:alert(1)'), { kind: 'none', target: '', fragment: '' }, 'none ohne Ziel');
        eq([s(undefined).kind, s(7).kind], ['none', 'none'], 'kein Text');
        """);

    [Fact]
    public void Relative_Pfade_auflösen() => Check("""
        const r = resolveRelative;
        eq(r('C:\\p\\docs\\plan.md', 'runbooks/release.md'), 'C:\\p\\docs\\runbooks\\release.md', 'neben der Datei');
        eq(r('C:\\p\\docs\\plan.md', '../README.md'), 'C:\\p\\README.md', 'eine Ebene hoch');
        eq(r('C:\\p\\docs\\plan.md', './a/./b/../c.md'), 'C:\\p\\docs\\a\\c.md', 'Punkte aufgelöst');
        eq(r('C:\\p\\docs\\plan.md', '../../../x.md'), null, 'über die Laufwerkswurzel');
        eq(r('C:\\p\\docs\\plan.md', 'D:/x/y.md'), 'D:\\x\\y.md', 'absolutes Ziel');
        eq([r('plan.md', 'a.md'), r('\\\\srv\\s\\a.md', 'a.md')], [null, null], 'Basis nicht absolut oder UNC');
        eq([r('C:\\p\\a.md', ''), r('C:\\p\\a.md', 'b.md:strom')], [null, null], 'leeres Ziel, Datenstrom');
        eq(r('C:\\p\\a.md:x', 'b.md'), null, 'Basis mit Datenstrom');
        eq(r('C:\\p\\a.md', '/docs/x.md'), null, 'Wurzel-Link gehört resolveFromRoot');
        eq(r('C:\\p\\a.md', '\\\\srv\\x'), null, 'UNC-Ziel');
        eq(r('C:\\p\\a.md', 'sub//x.md'), 'C:\\p\\sub\\x.md', 'doppelter Trenner');
        eq(r('C:\\p\\a.md', 'neu/'), 'C:\\p\\neu\\', 'Ordner behält den Trenner');
        eq(r('C:/p/a.md', 'b.md'), 'C:\\p\\b.md', 'Basis mit /');
        eq(r('C:\\a.md', '..\\x.md'), null, 'Basis an der Laufwerkswurzel');
        eq(r('C:\\p\\a.md', 'x\u0000.md'), null, 'Steuerzeichen');
        eq(r('C:\\p\\a.md', '../p2/x.md'), 'C:\\p2\\x.md', 'Geschwisterordner (die Grenze prüft der Host, 13.6)');
        eq(r(undefined, 'a.md'), null, 'ohne Basis');
        """);

    [Fact]
    public void Wurzel_Links_aus_dem_Arbeitsordner() => Check("""
        const w = resolveFromRoot;
        eq(w('C:\\p', '/docs/x.md'), 'C:\\p\\docs\\x.md', 'Wurzel-Link');
        eq(w('C:\\p\\', '\\docs\\x.md'), 'C:\\p\\docs\\x.md', 'Wurzel mit Trenner am Ende');
        eq(w('C:\\p', '/a/../b.md'), 'C:\\p\\b.md', '.. innerhalb');
        eq([w('C:\\p', '/../x.md'), w('C:\\p', '/a/../../x.md')], [null, null], '.. über die Wurzel');
        eq(w('C:\\', '/x.md'), 'C:\\x.md', 'Laufwerk als Arbeitsordner');
        eq(w('C:/p', 'docs/x.md'), 'C:\\p\\docs\\x.md', 'ohne führenden Trenner: relativ zur Wurzel');
        eq(w('C:\\p', '/'), 'C:\\p\\', 'die Wurzel selbst (Ordner)');
        eq([w(null, '/x.md'), w('\\\\srv\\s', '/x.md'), w('p', '/x.md')], [null, null, null], 'Wurzel unbekannt, UNC, nicht absolut');
        eq([w('C:\\p', '//srv/x'), w('C:\\p', '/x.md:strom'), w('C:\\p', 'D:/x.md'), w('C:\\p', '')], [null, null, null, null], 'zwei Trenner, Datenstrom, Laufwerk, leer');
        eq(w('C:\\p', splitHref('/docs/Pl%C3%A4ne.md').target), 'C:\\p\\docs\\Pläne.md', 'mit splitHref');
        """);

    // Ziel eines Links oder Bildes aus einer Markdown-Datei – Wurzel-Link (ein Trenner am Anfang)
    // gegen den Arbeitsordner, sonst relativ zur Datei; scope sagt, welche Grenze ein null-Ergebnis meint.
    [Fact]
    public void Ziel_eines_Links_oder_Bildes() => Check("""
        const t = (target, root = 'C:\\p') => resolveFileTarget('C:\\p\\docs\\plan.md', root, target);
        eq(t('img/a.png'), { path: 'C:\\p\\docs\\img\\a.png', scope: 'drive' }, 'relativ zur Datei');
        eq(t('../../../x.png'), { path: null, scope: 'drive' }, 'über die Laufwerkswurzel');
        eq(t('/bild.png'), { path: 'C:\\p\\bild.png', scope: 'root' }, 'Wurzel-Link gegen den Arbeitsordner');
        eq(t('\\docs\\x.md'), { path: 'C:\\p\\docs\\x.md', scope: 'root' }, 'Wurzel-Link mit Rückstrich');
        eq(t('/../y.png'), { path: null, scope: 'root' }, 'über den Arbeitsordner hinaus');
        eq(t('/x.md', null), { path: null, scope: 'root' }, 'Arbeitsordner unbekannt');
        eq(t('//srv/x'), { path: null, scope: 'root' }, 'zwei Trenner');
        eq(t('D:/x/y.md'), { path: 'D:\\x\\y.md', scope: 'drive' }, 'Laufwerk im Ziel');
        eq([t(''), t(undefined)], [{ path: null, scope: 'drive' }, { path: null, scope: 'drive' }], 'kein Ziel');
        """);

    [Fact]
    public void Endung_ab_dem_letzten_Punkt_des_Namens() => Check("""
        eq(extensionOf('C:\\p\\a.tar.GZ'), '.gz', 'letzter Punkt, klein');
        eq(extensionOf('C:\\p.d\\Makefile'), '', 'Punkt im Ordner zählt nicht');
        eq(extensionOf('C:\\p\\.gitignore'), '', 'führender Punkt zählt nicht');
        eq(extensionOf('C:\\p\\.config.json'), '.json', 'Punktdatei mit Endung');
        eq(extensionOf('C:\\p\\x.'), '', 'Punkt am Ende');
        eq(extensionOf(''), '', 'leer');
        eq(fileKind(undefined), 'unknown', 'kein Pfad');
        """);
}
