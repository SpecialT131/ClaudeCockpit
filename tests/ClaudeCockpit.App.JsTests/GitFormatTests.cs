// GitFormatTests.cs – Tests für git-format.js
// Zweck: hält die reinen Regeln fest: Text „main · 3 ↑1 ↓2“ mit nur den Teilen > 0, kurzer Hash bei abgetrenntem
//        HEAD, Zähler und „… und n weitere“ immer aus changedTotal, ausgeblendet bei off/no-repo/no-git, sichtbar
//        mit Hinweis bei too-old und error; Zeilen nach Pfad mit Symbol und Text der Art, Zuordnung („ohne Zuordnung“),
//        Vormerkung, Aktionen nach Art, letzte Commits und Hinweis.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class GitFormatTests
{
    private static void Check(string body) => JsModule.Load("git-format.js", "icons.js").Check(body);

    [Fact]
    public void Beschriftung_in_der_Statusleiste() => Check("""
        const s = x => ({ state: 'ok', hint: null, branch: 'main', head: 'a1b2c3d', upstream: 'origin/main', ahead: 1,
          behind: 2, changed: [{}, {}, {}], changedTotal: 3, commits: [], version: 1, at: '2026-10-24T10:00:00Z', ...x });
        eq(gitLabel(s()).text, 'main · 3 ↑1 ↓2', 'alles');
        eq(gitLabel(s({ changed: [], changedTotal: 0, ahead: 0, behind: 0 })).text, 'main', 'sauber und gleichauf');
        eq(gitLabel(s({ upstream: null, ahead: 0, behind: 0 })).text, 'main · 3', 'ohne Upstream');
        eq(gitLabel(s({ upstream: null, ahead: 5, behind: 5 })).text, 'main · 3', 'ohne Upstream keine Pfeile');
        eq(gitLabel(s({ ahead: 0, behind: 4 })).text, 'main · 3 ↓4', 'nur zurück');
        eq(gitLabel(s({ changed: [], changedTotal: 0, behind: 0 })).text, 'main ↑1', 'sauber, voraus');
        eq(gitLabel(s({ branch: null })).text, 'a1b2c3d · 3 ↑1 ↓2', 'abgetrennter HEAD: kurzer Hash');
        eq(gitLabel(s({ branch: null, head: null })).text, '(kein Branch) · 3 ↑1 ↓2', 'weder Branch noch Hash');
        eq(gitLabel(s()).title, 'Branch main\n3 nicht committete Dateien\nUpstream origin/main: 1 voraus, 2 zurück '
          + '(lokal bekannter Stand)\nKlicken zeigt die Liste.', 'Tooltip');
        eq(gitLabel(s({ changed: [{}], changedTotal: 1 })).title.split('\n')[1], '1 nicht committete Datei', 'Einzahl');
        eq(gitLabel(s({ changed: [], changedTotal: 0, ahead: 0, behind: 0, upstream: null, branch: null })).title,
          'Abgetrennter HEAD a1b2c3d\nKeine nicht committeten Dateien\nOhne Upstream\nKlicken zeigt die Liste.', 'Tooltip ohne alles');
        eq(gitLabel(s({ ahead: 0, behind: 0 })).title.split('\n')[2], 'Upstream origin/main: gleichauf (lokal bekannter Stand)', 'gleichauf');
        const ok = gitLabel(s());
        eq([ok.icon, ok.mark, ok.value, ok.state, ok.clickable, ok.hidden], ['branch', null, 'main · 3 ↑1 ↓2', 'ok', true, false],
          'Teile: Branch als Symbol (SVG in git-status.js), Text ohne Zeichen, kein Fehlersymbol');
        for (const state of ['off', 'no-repo', 'no-git']) eq(gitLabel(s({ state })).hidden, true, state + ' ausgeblendet');
        eq(gitLabel(null).hidden, true, 'vor der ersten Nachricht');
        eq(gitLabel(s({ state: 'seltsam' })).hidden, true, 'unbekannter Zustand ausgeblendet');
        const old = gitLabel(s({ state: 'too-old', hint: 'git ≥ 2.45 nötig' }));
        eq([old.hidden, old.text, old.state, old.clickable, old.title], [false, 'git ≥ 2.45 nötig', 'warn', false,
          'git ≥ 2.45 nötig'], 'zu alt: sichtbar mit Hinweis');
        eq([old.icon, old.mark, old.value], [null, 'warn', 'git ≥ 2.45 nötig'], 'zu alt: Warnsymbol aus ICONS, kein Branch-Symbol');
        eq([gitLabel(null).icon, gitLabel(s({ state: 'off' })).icon], [null, null], 'ausgeblendet: kein Symbol');
        const err = gitLabel(s({ state: 'error', hint: 'git antwortet nicht.' }));
        eq([err.hidden, err.icon, err.mark, err.value, err.text, err.state, err.clickable, err.title],
           [false, 'branch', 'error', GIT_ERROR_TEXT, GIT_ERROR_TEXT, 'error', false, 'git antwortet nicht.'], 'Fehler: Branch-Symbol, Symbol „error“ und das Wort');
        eq(gitLabel(s({ state: 'error', hint: null })).title, 'git meldet einen Fehler.', 'Fehler ohne Hinweis');
        """);

    // Name, Zahl und Pfeile getrennt, damit nur der Name der Kappung unterliegt.
    [Fact]
    public void Name_Zahl_und_Pfeile_getrennt() => Check("""
        const s = x => ({ state: 'ok', hint: null, branch: 'main', head: 'a1b2c3d', upstream: 'origin/main', ahead: 1,
          behind: 2, changed: [{}, {}, {}], changedTotal: 3, commits: [], version: 1, at: '2026-10-24T10:00:00Z', ...x });
        const parts = l => [l.name, l.count, l.arrows];
        eq(parts(gitLabel(s())), ['main', 3, '↑1 ↓2'], 'alles');
        eq(parts(gitLabel(s({ changed: [], changedTotal: 0, ahead: 0, behind: 0 }))), ['main', 0, ''], 'sauber und gleichauf');
        eq(parts(gitLabel(s({ upstream: null }))), ['main', 3, ''], 'ohne Upstream keine Pfeile');
        eq(parts(gitLabel(s({ ahead: 0, behind: 4 }))), ['main', 3, '↓4'], 'nur zurück');
        eq(parts(gitLabel(s({ changed: [], changedTotal: 0, behind: 0 }))), ['main', 0, '↑1'], 'sauber, voraus');
        eq(parts(gitLabel(s({ branch: null }))), ['a1b2c3d', 3, '↑1 ↓2'], 'abgetrennter HEAD: kurzer Hash');
        eq(parts(gitLabel(s({ branch: null, head: null }))), ['(kein Branch)', 3, '↑1 ↓2'], 'weder Branch noch Hash');
        const old = gitLabel(s({ state: 'too-old', hint: 'git ≥ 2.45 nötig' }));
        eq([old.name, old.count, old.arrows, old.value], ['git ≥ 2.45 nötig', 0, '', 'git ≥ 2.45 nötig'], 'zu alt: Name = Wert');
        const err = gitLabel(s({ state: 'error', hint: 'x' }));
        eq([err.name, err.count, err.arrows, err.value], [GIT_ERROR_TEXT, 0, '', GIT_ERROR_TEXT], 'Fehler: Name = Wert');
        eq(parts(gitLabel(null)), ['', 0, ''], 'verborgen');
        eq(parts(gitLabel(s({ state: 'off' }))), ['', 0, ''], 'aus: verborgen');
        eq(gitLabel(s()).value, 'main · 3 ↑1 ↓2', 'value unverändert');
        """);

    [Fact]
    public void Zähler_und_weitere_kommen_aus_changedTotal() => Check("""
        const pad = i => String(i).padStart(4, '0');
        const changed = Array.from({ length: 2000 }, (_, i) => ({ path: 'C:\\p\\f' + pad(i) + '.txt', relPath: 'f' + pad(i) + '.txt',
          kind: 'untracked', origPath: null, staged: false, unstaged: true, agents: [] }));
        const snap = { state: 'ok', hint: null, branch: 'main', head: 'a1b2c3d', upstream: null, ahead: 0, behind: 0, changed,
          changedTotal: 2500, commits: [] };
        eq(gitLabel(snap).text, 'main · 2500', 'Statusleiste zählt alle');
        eq(gitLabel(snap).title.split('\n')[1], '2500 nicht committete Dateien', 'Tooltip zählt alle');
        const r = gitRows(snap);
        eq([r.heading, r.rows.length, r.more, r.empty], ['2500 nicht committete Dateien', 2000, '… und 500 weitere', ''], 'Liste mit Rest');
        eq(gitRows({ ...snap, changed: changed.slice(0, 2), changedTotal: 2 }).more, '', 'alles gezeigt');
        eq(gitRows({ ...snap, changed: changed.slice(0, 2), changedTotal: undefined }).heading, '2 nicht committete Dateien',
          'ohne changedTotal: Länge der Liste');
        eq(gitLabel({ ...snap, changed: changed.slice(0, 2), changedTotal: 1 }).text, 'main · 2', 'nie weniger als gezeigt');
        """);

    [Fact]
    public void Liste_mit_Zuordnung_und_ohne_Zuordnung() => Check("""
        const c = (relPath, kind, agents, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, origPath: null,
          staged: false, unstaged: true, agents, ...x });
        const r = gitRows({ state: 'ok', branch: 'main', head: 'a1b2c3d', upstream: 'origin/main', ahead: 1, behind: 2,
          changed: [c('src\\b.cs', 'modified', ['Explore']),
          c('a.txt', 'untracked', []), c('docs\\neu.md', 'renamed', ['Hauptsitzung'], { origPath: 'docs\\alt.md',
          staged: true, unstaged: false }), c('x.cs', 'conflict', []), c('weg.cs', 'deleted', [], { staged: true })],
          changedTotal: 5, commits: [{ hash: 'a1b2c3d', subject: 'feat: x' }] });
        eq(r.rows.map(x => [x.relPath, x.icon, x.kindLabel, x.who, x.unassigned, x.staged, x.canDiff, x.canOpen]), [
          ['a.txt', GIT_KINDS.untracked.icon, 'nicht verfolgt', 'ohne Zuordnung', true, '', false, true],
          ['docs\\neu.md', GIT_KINDS.renamed.icon, 'umbenannt von docs\\alt.md', 'Hauptsitzung', false, 'vorgemerkt', true, true],
          ['src\\b.cs', GIT_KINDS.modified.icon, 'geändert', 'Explore', false, '', true, true],
          ['weg.cs', GIT_KINDS.deleted.icon, 'gelöscht', 'ohne Zuordnung', true, 'teilweise vorgemerkt', true, false],
          ['x.cs', GIT_KINDS.conflict.icon, 'Konflikt', 'ohne Zuordnung', true, '', true, true]], 'nach Pfad, mit Zuordnung');
        eq(r.rows.map(x => [x.path, x.kind, x.folder]).slice(0, 2), [['C:\\p\\a.txt', 'untracked', false], ['C:\\p\\docs\\neu.md', 'renamed', false]], 'Schlüssel und Art');
        eq(r.rows[2].title, 'C:\\p\\src\\b.cs\ngeändert · Explore', 'Tooltip mit vollem Pfad');
        eq(r.rows[3].title, 'C:\\p\\weg.cs\ngelöscht · teilweise vorgemerkt · ohne Zuordnung', 'Tooltip mit Vormerkung');
        eq([r.heading, r.empty, r.more], ['5 nicht committete Dateien', '', ''], 'Überschrift');
        eq(r.title, 'main · origin/main ↑1 ↓2', 'Kopf der Liste');
        eq(r.commits, [{ hash: 'a1b2c3d', subject: 'feat: x' }], 'Commits');
        eq(r.hint, '„ohne Zuordnung“: nicht über Claudes Datei-Werkzeuge geändert, z. B. per Shell.', 'Hinweis');
        const empty = gitRows({ state: 'ok', branch: 'main', changed: [], commits: [] });
        eq([empty.empty, empty.hint, empty.rows], ['Keine nicht committeten Dateien.', '', []], 'leer, ohne Hinweis');
        eq(gitRows({ state: 'ok', branch: 'main', changed: [c('a.cs', 'modified', ['Explore'])], changedTotal: 1, commits: [] }).hint,
          '', 'alle zugeordnet: kein Hinweis');
        eq(gitRows({ state: 'ok', branch: null, head: 'a1b2c3d', upstream: null, changed: [], commits: [] }).title, 'a1b2c3d',
          'Kopf bei abgetrenntem HEAD ohne Upstream');
        eq(gitRows({ state: 'ok', branch: 'main', upstream: 'origin/main', ahead: 0, behind: 0, changed: [], commits: [] }).title,
          'main · origin/main', 'gleichauf: nur der Upstream');
        eq(gitRows({ state: 'ok', changed: [], commits: [{ hash: 'abc1234', subject: 7 }, null, { hash: 'def5678', subject: 'fix: y' }] }).commits,
          [{ hash: 'def5678', subject: 'fix: y' }], 'nur gültige Commits');
        eq(gitRows(null).rows, [], 'ohne Schnappschuss');
        """);

    [Fact]
    public void Symbole_der_git_Arten() => Check("""
        const kinds = ['modified', 'added', 'deleted', 'renamed', 'copied', 'typechange', 'untracked', 'conflict', 'seltsam', undefined];
        eq(kinds.map(kind => { const v = kindSymbol(kind); return [v.icon, v.label, Object.hasOwn(v, 'symbol')]; }), [
          ['changed', 'geändert', false], ['added', 'neu im Index', false], ['deleted', 'gelöscht', false], ['renamed', 'umbenannt', false],
          ['copy', 'kopiert', false], ['typechange', 'Art geändert', false], ['unknown', 'nicht verfolgt', false], ['warn', 'Konflikt', false],
          ['changed', 'geändert', false], ['changed', 'geändert', false]], 'Symbol-Name und Text je Art (unbekannt: changed)');
        eq(new Set(Object.values(GIT_KINDS).map(k => k.icon)).size, 8, 'jede Art trägt ein eigenes Symbol');
        eq([Object.values(GIT_KINDS).every(k => Object.hasOwn(ICONS, k.icon) && !Object.hasOwn(k, 'symbol')), Object.hasOwn(ICONS, GIT_UNKNOWN_KIND.icon),
          Object.hasOwn(GIT_UNKNOWN_KIND, 'symbol')], [true, true, false], 'jeder Name ist ein Schlüssel von ICONS, kein Feld symbol');
        const c = (relPath, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind: 'modified', origPath: null, staged: false,
          unstaged: true, agents: [], ...x });
        const rows = gitRows({ state: 'ok', changed: [c('B.cs'), c('a.cs', { staged: true, agents: ['Explore', 'Hauptsitzung'] }),
          c('c.cs', { staged: true, unstaged: false }), c('d.cs', { kind: 'copied', origPath: 'a.cs' })], changedTotal: 4, commits: [] }).rows;
        eq(rows.map(r => [r.relPath, r.staged, r.who, r.kindLabel]), [
          ['a.cs', 'teilweise vorgemerkt', 'Explore, Hauptsitzung', 'geändert'],
          ['B.cs', '', 'ohne Zuordnung', 'geändert'],
          ['c.cs', 'vorgemerkt', 'ohne Zuordnung', 'geändert'],
          ['d.cs', '', 'ohne Zuordnung', 'kopiert von a.cs']], 'Sortierung ohne Groß-/Kleinschreibung, Vormerkung, zwei Agenten in der Reihenfolge des Hosts');
        const outside = gitRows({ state: 'ok', changed: [c('x', { path: 'D:\\anders\\x.cs', relPath: 'D:\\anders\\x.cs' })], changedTotal: 1, commits: [] }).rows[0];
        eq([outside.path, outside.relPath], ['D:\\anders\\x.cs', 'D:\\anders\\x.cs'], 'außerhalb des Arbeitsordners: voller Pfad');
        const noRel = gitRows({ state: 'ok', changed: [c('y', { path: 'C:\\p\\y.cs', relPath: null })], changedTotal: 1, commits: [] }).rows[0];
        eq(noRel.relPath, 'C:\\p\\y.cs', 'ohne Anzeigepfad: der Schlüssel');
        """);

    [Fact]
    public void Nicht_verfolgter_Ordner_nur_im_Explorer() => Check("""
        // P-C5: git status meldet einen nicht verfolgten Ordner zusammengefasst mit „\“ am Ende.
        const r = gitRows({ state: 'ok', changed: [{ path: 'C:\\p\\neu\\', relPath: 'neu\\', kind: 'untracked', origPath: null,
          staged: false, unstaged: true, agents: ['Explore'] }], changedTotal: 1, commits: [] });
        const f = r.rows[0];
        eq([f.folder, f.icon, f.kindLabel, f.canDiff, f.canOpen, f.who], [true, 'unknown','nicht verfolgter Ordner', false, false, 'Explore'], 'Ordner');
        eq(gitRows({ state: 'ok', changed: [{ path: 'C:/p/neu/', relPath: 'neu/', kind: 'untracked', agents: [] }], commits: [] }).rows[0].folder,
          true, 'auch mit Schrägstrich');
        """);

    [Fact]
    public void Git_englisch() => JsModule.LoadWithQuery("?lang=en", "git-format.js", "icons.js", "texts/files.js").Check("""
        const s = x => ({ state: 'ok', hint: null, branch: 'main', head: 'a1b2c3d', upstream: 'origin/main', ahead: 1,
          behind: 2, changed: [{}, {}, {}], changedTotal: 3, commits: [], version: 1, at: '2026-10-24T10:00:00Z', ...x });
        eq(gitLabel(s()).title, 'Branch main\n3 uncommitted files\nUpstream origin/main: 1 ahead, 2 behind '
          + '(locally known state)\nClick to show the list.', 'Tooltip');
        eq(gitLabel(s({ changed: [{}], changedTotal: 1 })).title.split('\n')[1], '1 uncommitted file', 'Einzahl');
        eq(gitLabel(s({ changed: [], changedTotal: 0, ahead: 0, behind: 0, upstream: null, branch: null })).title,
          'Detached HEAD a1b2c3d\nNo uncommitted files\nNo upstream\nClick to show the list.', 'Tooltip ohne alles');
        eq(gitLabel(s({ ahead: 0, behind: 0 })).title.split('\n')[2], 'Upstream origin/main: up to date (locally known state)', 'gleichauf');
        eq(gitLabel(s({ branch: null, head: null })).text, '(no branch) · 3 ↑1 ↓2', 'weder Branch noch Hash');
        eq(gitLabel(s({ state: 'error' })).text, 'Git error', 'Fehler');
        eq(gitLabel(s({ state: 'error' })).title, 'git reports an error.', 'Fehler ohne Hinweis');
        eq(gitLabel(s({ state: 'too-old' })).text, 'git is too old.', 'zu alt ohne Hinweis');
        const c = (relPath, kind, agents, x = {}) => ({ path: 'C:\\p\\' + relPath, relPath, kind, origPath: null, staged: false, unstaged: true, agents, ...x });
        const view = gitRows(s({ changed: [c('a.cs', 'modified', []), c('b.cs', 'renamed', ['Explore'], { origPath: 'x.cs', staged: true, unstaged: false }),
          c('neu\\', 'untracked', []), c('d.cs', 'typechange', [], { staged: true })], changedTotal: 9 }));
        eq([view.heading, view.more, view.empty], ['9 uncommitted files', '… and 5 more', ''], 'Überschrift und Rest');
        eq(view.hint, '"unassigned": not changed through Claude\'s file tools, e.g. via shell.', 'Hinweis');
        eq(view.rows.map(r => [r.relPath, r.kindLabel, r.staged, r.who]),
          [['a.cs', 'changed', '', 'unassigned'], ['b.cs', 'renamed from x.cs', 'staged', 'Explore'],
           ['d.cs', 'type changed', 'partly staged', 'unassigned'], ['neu\\', 'untracked folder', '', 'unassigned']], 'Zeilen');
        eq(gitRows(s({ changed: [], changedTotal: 0 })).empty, 'No uncommitted files.', 'leer');
        eq(gitRows(s({ changed: [{}], changedTotal: 1 })).heading, '1 uncommitted file', 'Überschrift Einzahl');
        eq([kindSymbol('added').label, kindSymbol('deleted').label, kindSymbol('copied').label, kindSymbol('untracked').label,
          kindSymbol('conflict').label, kindSymbol('wer-weiss').label], ['new in index', 'deleted', 'copied', 'untracked', 'conflict', 'changed'], 'Arten');
        eq(filesTexts.git.panelLabel, 'Uncommitted files', 'Beschriftung der Liste');
        const all = JSON.stringify(filesTexts);
        eq(/[äöüÄÖÜß„“]/.test(all), false, 'kein deutsches Zeichen im Textmodul');
        """);
}
