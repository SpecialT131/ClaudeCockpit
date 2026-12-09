// TeamFormatTests.cs – Tests für team-format.js (Aufgabenliste, Kopf des Team-Rahmens, Teammate-Farben)
// Zweck: hält die reinen Regeln der Aufgaben und Teams fest: Reihenfolge in Arbeit → offen → erledigt je nach Nummer, Zähler und Fortschritt, „⛓ blockiert
//        durch“ nur mit offenen Blockern, Besitzer in seiner Farbe, die gehaltene erledigte Liste („alle ‹n›
//        erledigt“), der Kopf „Team · ‹n› Mitglieder“ und die Abbildung von Claudes Farbnamen auf --teammate-*.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class TeamFormatTests
{
    private static void Check(string body) => JsModule.Load("team-format.js").Check(Helpers + body);

    private const string Helpers = """
        const task = (id, status, x = {}) => ({ id, subject: 'Aufgabe ' + id, status, owner: null, ownerColor: null, blockedBy: [], ...x });
        const list = (items, x = {}) => ({ items, allDone: false, total: items.length, ...x });

        """;

    [Fact]
    public void Aufgabenliste_sortiert_mit_Zählern() => Check("""
        const v = taskListView(list([task('1', 'completed', { owner: 'forscher-api', ownerColor: 'blue' }),
          task('2', 'in_progress', { owner: 'forscher-api', ownerColor: 'blue' }), task('3', 'completed'),
          task('4', 'pending', { owner: 'widerleger', ownerColor: 'green', blockedBy: ['2'] }), task('5', 'pending'),
          task('10', 'pending')]));
        eq(v.rows.map(r => r.text),
           ['#2 Aufgabe 2', '#4 Aufgabe 4', '#5 Aufgabe 5', '#10 Aufgabe 10', '#1 Aufgabe 1', '#3 Aufgabe 3'],
           'in Arbeit, offen, erledigt; je nach Nummer numerisch („10“ nach „5“)');
        eq([v.rows.map(r => r.icon).filter((x, i, all) => all.indexOf(x) === i).length, v.rows[1].icon === v.rows[3].icon, v.rows[4].icon === v.rows[5].icon], [3, true, true], 'je Zustand ein eigenes Zeichen');
        eq(v.counts, { pending: 3, inProgress: 1, completed: 2 }, 'Zähler');
        eq(v.countsText, 'Aufgaben · 3 offen · 1 in Arbeit · 2 erledigt', 'Zeile des Blocks (N2)');
        eq(v.progress, { done: 2, inProgress: 1, total: 6 }, 'Fortschritt');
        eq(progressText(v.progress.done, v.progress.total), '2/6 erledigt', 'Zähler im Kopf in Wörtern');
        eq([v.rows.map(r => r.icon).filter((x, i, all) => all.indexOf(x) === i), v.rows.map(r => r.status).filter((x, i, all) => all.indexOf(x) === i)],
          [['running', 'pending', 'check'], ['in_progress', 'pending', 'completed']], 'Symbolnamen aus ICONS und Zustand je Zeile');
        eq(v.rows.map(r => [r.id, r.stateLabel, r.dim]), [['2', 'in Arbeit', false], ['4', 'offen', false], ['5', 'offen', false],
           ['10', 'offen', false], ['1', 'erledigt', true], ['3', 'erledigt', true]], 'Zustand als Text, nur erledigte gedimmt');
        const odd = taskListView(list([task('b', 'pending'), task('7', 'blocked'), task('a', 'pending'), task('07', 'pending')]));
        eq(odd.rows.map(r => r.id), ['7', '07', 'a', 'b'], 'Nummern vor Text, gleiche Nummer stabil');
        eq([odd.rows[0].icon === v.rows[1].icon, odd.rows[0].stateLabel, odd.counts.pending], [true, 'offen', 4], 'unbekannter Zustand zählt als offen');
        eq(taskListView(list([task('3', 'pending', { subject: '' })])).rows[0].text, '#3', 'ohne Betreff nur die Nummer');
        """);

    [Fact]
    public void Blockiert_nur_durch_offene() => Check("""
        const blocked = items => taskListView(list(items)).rows.find(r => r.id === '4').blockedText;
        eq(blocked([task('1', 'completed'), task('2', 'in_progress'), task('4', 'pending', { blockedBy: ['2', '1'] })]),
           '⛓ blockiert durch #2', 'erledigte Blocker fallen weg (M4)');
        eq(blocked([task('1', 'completed'), task('4', 'pending', { blockedBy: ['1'] })]), '', 'nur erledigte Blocker');
        eq(blocked([task('4', 'pending', { blockedBy: ['7'] })]), '⛓ blockiert durch #7', 'Blocker außerhalb der Liste bleibt');
        eq(blocked([task('2', 'pending'), task('3', 'pending'), task('4', 'pending', { blockedBy: ['2', '3', '2'] })]),
           '⛓ blockiert durch #2, #3', 'mehrere, ohne Doppelte');
        eq(blocked([task('2', 'pending'), task('4', 'completed', { blockedBy: ['2'] })]), '', 'eine erledigte Aufgabe ist nicht blockiert');
        eq(blocked([task('4', 'pending', { blockedBy: null })]), '', 'ohne Blocker');
        """);

    [Fact]
    public void Besitzer_und_Farbe() => Check("""
        const rows = taskListView(list([task('1', 'pending', { owner: 'widerleger', ownerColor: 'green' }), task('2', 'pending'),
          task('3', 'pending', { owner: 'forscher-x' }), task('4', 'pending', { owner: '  ', ownerColor: 'blue' })])).rows;
        eq(rows.map(r => [r.owner, r.ownerColorVar]),
           [['widerleger', '--teammate-green'], [null, null], ['forscher-x', '--teammate-neutral'], [null, null]],
           'Besitzer in seiner Farbe, ohne Farbe neutral, ohne Besitzer nichts');
        eq(taskListView(list([task('1', 'pending'), task('2', 'pending', { owner: 'alpha' })])).hasOwners, true, 'eine Zeile mit Besitzer');
        eq(taskListView(list([task('1', 'pending'), task('2', 'completed')])).hasOwners, false, 'ohne Besitzer keine Spalte (N13)');
        """);

    [Fact]
    public void Alle_erledigt_gehalten() => Check("""
        const held = taskListView({ items: [], allDone: true, total: 3 });
        eq([plainWords(held.allDoneText), held.rows, held.countsText, held.progress, held.counts, held.hasOwners],
           ['alle 3 erledigt', [], '', { done: 3, inProgress: 0, total: 3 }, { pending: 0, inProgress: 0, completed: 3 }, false],
           'gelöschte Liste gehalten (N2, N13)');
        eq(progressText(held.progress.done, held.progress.total), '3/3 erledigt', 'Kopf');
        eq([progressText(2, 5), allDoneText(5), held.allDoneText], ['2/5 erledigt', 'alle 5 erledigt', 'alle 3 erledigt'], 'Wörter ohne Zeichen');
        const withItems = taskListView({ items: [task('1', 'completed', { owner: 'alpha' }), task('2', 'completed')], allDone: true, total: 2 });
        eq([plainWords(withItems.allDoneText), withItems.rows, withItems.countsText, withItems.progress],
           ['alle 2 erledigt', [], '', { done: 2, inProgress: 0, total: 2 }], 'mit Einträgen ebenso ohne Zeilen');
        eq(taskListView(list([task('1', 'completed')])).allDoneText, '', 'allDone false');
        """);

    [Fact]
    public void Fehlende_Liste() => Check("""
        const empty = { counts: { pending: 0, inProgress: 0, completed: 0 }, countsText: '', progress: { done: 0, inProgress: 0, total: 0 },
          rows: [], allDoneText: '', hasOwners: false };
        eq([taskListView(null), taskListView(undefined), taskListView({ items: [], allDone: false, total: 0 }), taskListView('x')],
           [empty, empty, empty, empty], 'ohne Liste kein Block');
        eq(progressText(0, 0), '', 'kein Zähler im Kopf');
        eq([progressText(null, null), progressText(undefined, undefined)], ['', ''], 'ohne Fortschritt');
        """);

    [Fact]
    public void Kopf_des_Rahmens() => Check("""
        eq([teamHeadText({ members: [1, 2, 3] }), teamHeadText({ members: [1] }), teamHeadText({ members: [] }), teamHeadText(null),
            teamHeadText({})], ['Team · 3 Mitglieder', 'Team · 1 Mitglied', 'Team', 'Team', 'Team'], 'Kopf ohne Namen (N2)');
        """);

    [Fact]
    public void Teammate_Farben() => Check("""
        eq(TEAMMATE_COLORS, ['red', 'blue', 'green', 'yellow', 'purple', 'orange', 'pink', 'cyan'], 'Claudes Farbnamen (P13)');
        eq(Object.isFrozen(TEAMMATE_COLORS), true, 'unveränderlich');
        eq([teammateColorVar('blue'), teammateColorVar(' Green '), teammateColorVar('magenta'), teammateColorVar(null),
            teammateColorVar(42), teammateColorVar('')],
           ['--teammate-blue', '--teammate-green', '--teammate-neutral', '--teammate-neutral', '--teammate-neutral', '--teammate-neutral'],
           'Name der Variablen ohne var(), unbekannt neutral');
        """);

    [Fact]
    public void Team_englisch() => JsModule.LoadWithQuery("?lang=en", "team-format.js").Check(Helpers + """
        const v = taskListView(list([task('1', 'completed'), task('2', 'in_progress'), task('3', 'pending', { blockedBy: ['2', '1'] }), task('4', 'pending')]));
        eq(v.countsText, 'Tasks · 2 open · 1 in progress · 1 done', 'Zähler');
        eq(v.rows.map(r => r.stateLabel), ['in progress', 'open', 'open', 'done'], 'Zustandswörter');
        eq(v.rows.find(r => r.id === '3').blockedText, '⛓ blocked by #2', 'blockiert durch');
        eq([allDoneText(4), progressText(3, 5), progressText(0, 0), teamHeadText({ members: [] }), teamHeadText({ members: [1] }), teamHeadText({ members: [1, 2] })],
          ['all 4 done', '3/5 done', '', 'Team', 'Team · 1 member', 'Team · 2 members'], 'Texte des Kopfs');
        const all = [v.countsText, ...v.rows.map(r => r.stateLabel + r.blockedText), allDoneText(4), progressText(3, 5), teamHeadText({ members: [1, 2] })];
        eq(all.every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
