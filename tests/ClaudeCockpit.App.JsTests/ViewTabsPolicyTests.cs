// ViewTabsPolicyTests.cs – Tests für view-tabs-policy.js (Regeln der Reiterleiste über dem Terminal)
// Stand: 2026-11-26
namespace ClaudeCockpit.App.JsTests;

public sealed class ViewTabsPolicyTests
{
    private static void Check(string body) => JsModule.Load("view-tabs-policy.js").Check(body);

    [Fact]
    public void Reiter_öffnen_umschalten_schließen() => Check("""
        const t = createTabs({ max: 3 });
        eq([t.active, t.list], ['terminal', []], 'Start');
        eq(t.open('C:\\p\\docs\\plan.md'), { id: 'p1', created: true, refused: false }, 'neu');
        eq(t.open('c:/P/DOCS/Plan.md'), { id: 'p1', created: false, refused: false }, 'schon offen, andere Schreibweise');
        t.open('C:\\p\\a.log'); t.open('C:\\p\\b.txt');
        eq(t.open('C:\\p\\c.txt'), { id: null, created: false, refused: true }, 'Höchstzahl: nichts still schließen');
        eq([t.active, t.list.map(x => x.id)], ['p3', ['p1', 'p2', 'p3']], 'nach der Ablehnung');
        t.activate('p2');
        eq(t.close('p2'), 'p3', 'aktiver zu → rechter Nachbar');
        eq(t.close('p3'), 'p1', 'kein rechter → linker');
        eq(t.close('p1'), 'terminal', 'letzter → Terminal');
        eq(t.close('terminal'), 'terminal', 'Terminal bleibt');
        eq(t.open('C:\\p\\x.md').id, 'p4', 'Kennungen nie wieder vergeben');
        """);

    [Fact]
    public void Reiter_zyklisch_wechseln() => Check("""
        const t = createTabs({ max: 12 });
        eq(t.next(), 'terminal', 'ohne Reiter');
        eq(t.prev(), 'terminal', 'ohne Reiter rückwärts');
        t.open('C:\\p\\a.md'); t.open('C:\\p\\b.md');
        eq(t.active, 'p2', 'neuer Reiter rechts angehängt und aktiv');
        eq(t.next(), 'terminal', 'nach dem letzten das Terminal');
        eq(t.next(), 'p1', 'dann der erste');
        eq(t.prev(), 'terminal', 'zurück zum Terminal');
        eq(t.prev(), 'p2', 'vom Terminal zum letzten');
        """);

    [Fact]
    public void Aktivieren_Pfade_und_Liste() => Check("""
        const t = createTabs();
        t.open('C:\\p\\a.md');
        eq(t.activate('terminal'), true, 'Terminal aktivieren');
        eq(t.active, 'terminal', 'Terminal aktiv');
        eq(t.activate('p9'), false, 'unbekannte Kennung');
        eq(t.active, 'terminal', 'unbekannte Kennung ändert nichts');
        eq(t.open('C:/P/A.MD'), { id: 'p1', created: false, refused: false }, 'schon offen');
        eq(t.active, 'p1', 'schon offener Reiter wird aktiv');
        eq(t.pathOf('p1'), 'C:\\p\\a.md', 'Pfad wie zuerst geöffnet');
        t.setPath('p1', 'C:\\p\\c.md');
        eq([t.pathOf('p1'), t.open('c:/p/C.md').id], ['C:\\p\\c.md', 'p1'], 'Pfad nachgezogen, Schlüssel mit');
        eq([t.open('C:\\P\\a.md'), t.list.length], [{ id: 'p1', created: false, refused: false }, 1], 'alte Schreibweise findet den Reiter weiter (Review Task 7, K2)');
        eq([t.idOf('c:/p/A.MD'), t.idOf('C:\\p\\c.md'), t.idOf('C:\\p\\x.md'), t.idOf(null)], ['p1', 'p1', null, null], 'idOf über alle Schlüssel');
        eq([t.pathOf('terminal'), t.pathOf('p7')], [null, null], 'kein Pfad');
        t.open('C:\\p\\b.md'); t.activate('p1');
        eq(t.close('p2'), 'p1', 'anderer Reiter zu: der aktive bleibt');
        eq(t.close('p5'), 'p1', 'unbekannte Kennung');
        eq(t.close('terminal'), 'p1', 'Terminal schließt nie, auch nicht bei aktivem Reiter');
        eq(t.list, [{ id: 'p1', path: 'C:\\p\\c.md' }], 'Liste');
        t.list.push({ id: 'x', path: 'y' });
        eq(t.list.length, 1, 'Liste ist eine Kopie');
        eq([TERMINAL_TAB, MAX_PREVIEW_TABS], ['terminal', 12], 'Konstanten');
        const full = createTabs();
        for (let i = 1; i <= 12; i++) full.open(`C:\\p\\f${i}.txt`);
        eq([full.open('C:\\p\\f13.txt').refused, full.list.length], [true, 12], 'Standard: höchstens 12 (E17)');
        """);

    [Fact]
    public void Gleiche_Namen_bekommen_den_Ordner() => Check("""
        eq(tabLabels([{ id: 'p1', path: 'C:\\p\\README.md' }, { id: 'p2', path: 'C:\\p\\docs\\README.md' }, { id: 'p3', path: 'C:\\p\\a.log' }]),
           [{ id: 'p1', label: 'README.md · p', title: 'C:\\p\\README.md' },
            { id: 'p2', label: 'README.md · docs', title: 'C:\\p\\docs\\README.md' },
            { id: 'p3', label: 'a.log', title: 'C:\\p\\a.log' }], 'Ordner nur bei gleichem Namen');
        eq(tabLabels([{ id: 'p1', path: 'C:\\p\\readme.md' }, { id: 'p2', path: 'C:/p/docs/README.md' }]).map(x => x.label),
           ['readme.md · p', 'README.md · docs'], 'Groß- und Kleinschreibung egal, / wie \\');
        eq(tabLabels([{ id: 'p2', path: 'C:\\p\\docs\\README.md' }]).map(x => x.label), ['README.md'], 'allein wieder ohne Ordner');
        eq(tabLabels([]), [], 'leer');
        """);

    [Fact]
    public void Hinweis_am_Reiter_Terminal() => Check("""
        const wait = terminalBadge({ waiting: 1, turnsSeen: 2, turns: 3, previewActive: true });
        const done = terminalBadge({ waiting: 0, turnsSeen: 2, turns: 3, previewActive: true });
        eq([wait, done], ['waiting', 'done'], 'Freigabe vor fertig: Zustandsnamen, kein Zeichen');
        eq(terminalBadge({ waiting: 0, turnsSeen: 0, turns: 1, previewActive: true }), 'done', 'fertig seit dem letzten Blick: derselbe Zustand bei anderen Zahlen');
        eq(terminalBadge({ waiting: 3, turnsSeen: 5, turns: 5, previewActive: true }), 'waiting', 'Freigabe auch ohne neue Antwort: derselbe Zustand');
        eq(terminalBadge({ waiting: 0, turnsSeen: 2, turns: 2, previewActive: true }), null, 'nichts Neues');
        eq(terminalBadge({ waiting: 1, turnsSeen: 2, turns: 3, previewActive: false }), null, 'Terminal sichtbar');
        eq(terminalBadge({ waiting: 0, turnsSeen: 2, previewActive: true }), null, 'turns fehlt');
        eq(terminalBadge({ waiting: 0, turnsSeen: null, turns: 3, previewActive: true }), null, 'noch nie gesehen');
        eq(seenTurns(null, 5, false), 5, 'erste Meldung (nach dem Neuladen)');
        eq(seenTurns(5, 6, false), 5, 'verdeckt: bleibt');
        eq(seenTurns(5, 6, true), 6, 'Terminal sichtbar: gesehen');
        eq(seenTurns(5, 0, false), 0, 'Zähler zurück');
        eq(seenTurns(4, undefined, true), 4, 'turns fehlt');
        eq(seenTurns(null, undefined, false), null, 'noch nichts gemeldet');
        """);

    // Abdocken wählt den Nachbarn wie Schließen; der Eintrag bleibt (abgedockt) im Modell.
    [Fact]
    public void Abdocken_zeigt_den_Nachbarn_wie_Schließen() => Check("""
        const t = createTabs({ max: 12 });
        t.open('C:\\p\\a.md'); t.open('C:\\p\\b.md'); t.open('C:\\p\\c.md');
        t.activate('p2');
        eq(t.detach('p2'), 'p3', 'aktiver abgedockt → rechter Nachbar');
        eq([t.list.map(x => x.id), t.active, t.isDetached('p2'), t.isDetached('p3')], [['p1', 'p3'], 'p3', true, false], 'Leiste nur mit angedockten');
        eq(t.detach('p3'), 'p1', 'kein rechter → linker');
        eq(t.detach('p1'), 'terminal', 'letzter → Terminal');
        eq([t.count, t.list, t.detachedList], [3, [], [{ id: 'p2', path: 'C:\\p\\b.md' }, { id: 'p3', path: 'C:\\p\\c.md' }, { id: 'p1', path: 'C:\\p\\a.md' }]],
           'alle Einträge bleiben, in der Reihenfolge des Abdockens');
        eq([t.detach('p2'), t.detach('p9'), t.detach('terminal'), t.count], ['terminal', 'terminal', 'terminal', 3], 'schon abgedockt, unbekannt, Terminal: nichts');
        t.open('C:\\p\\d.md'); t.open('C:\\p\\e.md');
        eq([t.detach('p4'), t.list.map(x => x.id)], ['p5', ['p5']], 'anderer Reiter abgedockt: der aktive bleibt');
        eq([t.activate('p4'), t.active], [false, 'p5'], 'ein abgedockter wird nie aktiv');
        eq([t.pathOf('p4'), t.idOf('c:/p/D.md'), t.isDetached('terminal'), t.isDetached('p5')], ['C:\\p\\d.md', 'p4', false, false], 'Pfad und Schlüssel bleiben');
        eq([t.close('p4'), t.isDetached('p4'), t.pathOf('p4'), t.count, t.active], ['p5', false, null, 4, 'p5'], 'abgedockter zu (Fenster geschlossen): ohne Wirkung auf active');
        """);

    // angedockte und abgedockte zählen gemeinsam.
    [Fact]
    public void Abgedockte_zählen_zur_Höchstzahl() => Check("""
        const t = createTabs({ max: 3 });
        t.open('C:\\p\\a.md'); t.open('C:\\p\\b.md');
        t.detach('p1');
        eq(t.open('C:\\p\\c.md'), { id: 'p3', created: true, refused: false }, 'zwei angedockt, einer abgedockt: noch Platz');
        eq(t.open('C:\\p\\d.md'), { id: null, created: false, refused: true }, 'Gesamtzahl 3: abgelehnt, nichts still geschlossen');
        eq([t.count, t.list.length, t.detachedList.length], [3, 2, 1], 'Zählung');
        t.close('p1');
        eq(t.open('C:\\p\\d.md'), { id: 'p4', created: true, refused: false }, 'Vorschaufenster zu: wieder Platz');
        """);

    // Eine abgedockte Datei bekommt keinen zweiten Reiter; open meldet sie, der aktive Reiter bleibt.
    [Fact]
    public void Öffnen_einer_abgedockten_Datei() => Check("""
        const t = createTabs();
        t.open('c:\\w\\a.md'); t.open('c:\\w\\b.md');
        t.detach('p1');
        t.activate('terminal');
        eq(t.open('C:/W/A.md'), { id: 'p1', created: false, refused: false, detached: true }, 'abgedockt gefunden, andere Schreibweise');
        eq([t.active, t.list.map(x => x.id), t.count], ['terminal', ['p2'], 2], 'active unverändert, kein zweiter Eintrag');
        eq(t.open('C:/W/B.md'), { id: 'p2', created: false, refused: false }, 'angedockt gefunden: wie bisher, ohne detached');
        eq(t.active, 'p2', 'angedockter wird aktiv');
        """);

    [Fact]
    public void Strg_Tab_und_Beschriftung_ohne_abgedockte() => Check("""
        const t = createTabs();
        t.open('C:\\p\\docs\\liesmich.md'); t.open('C:\\p\\src\\liesmich.md'); t.open('C:\\p\\c.md');
        eq(t.detach('p2'), 'p3', 'nicht aktiver abgedockt: der aktive bleibt');
        t.activate('terminal');
        eq([t.next(), t.next(), t.next(), t.next()], ['p1', 'p3', 'terminal', 'p1'], 'Strg+Tab überspringt den abgedockten');
        eq([t.prev(), t.prev(), t.prev()], ['terminal', 'p3', 'p1'], 'Strg+Umschalt+Tab ebenso');
        eq(tabLabels(t.list).map(x => x.label), ['liesmich.md', 'c.md'], 'gleicher Name nur neben einem abgedockten: ohne Ordner');
        """);

    // Beim Andocken kommt der Reiter rechts hinter die angedockten und wird aktiv.
    [Fact]
    public void Andocken_hängt_rechts_an_und_aktiviert() => Check("""
        const t = createTabs();
        t.open('C:\\p\\a.md'); t.open('C:\\p\\b.md'); t.open('C:\\p\\c.md');
        t.detach('p1');
        eq(t.attach('p1'), true, 'abgedockt → angedockt');
        eq([t.list.map(x => x.id), t.active, t.isDetached('p1'), t.detachedList, t.count], [['p2', 'p3', 'p1'], 'p1', false, [], 3],
           'rechts hinter den angedockten, aktiv');
        eq([t.attach('p1'), t.attach('p2'), t.attach('p9'), t.attach('terminal')], [false, false, false, false], 'angedockt, unbekannt, Terminal: false');
        eq(t.active, 'p1', 'active unverändert');
        eq([t.next(), t.next()], ['terminal', 'p2'], 'Strg+Tab in der neuen Reihenfolge');
        """);

    // Nach dem Neuladen übernimmt die Seite die abgedockten Kennungen und zählt darüber weiter.
    [Fact]
    public void Übernehmen_nach_dem_Neuladen_zählt_weiter() => Check("""
        const t = createTabs();
        eq(t.adopt('p7', 'C:\\p\\a.md'), true, 'abgedockter Reiter aus preview-windows');
        eq([t.isDetached('p7'), t.list, t.detachedList, t.count, t.active], [true, [], [{ id: 'p7', path: 'C:\\p\\a.md' }], 1, 'terminal'],
           'abgedockt, ohne Platz in der Leiste, nicht aktiv');
        eq(t.open('C:\\p\\b.md').id, 'p8', 'Zähler über der übernommenen Kennung');
        eq(t.adopt('p7', 'C:\\p\\c.md'), false, 'bekannte Kennung');
        eq(t.adopt('p8', 'C:\\p\\f.md'), false, 'Kennung eines angedockten');
        eq(t.adopt('p9', 'c:/P/A.md'), false, 'bekannter Pfadschlüssel (andere Schreibweise): abgelehnt');
        eq(t.adopt('w1', 'C:\\p\\d.md'), true, 'Kennung ohne p‹n›');
        eq(t.open('C:\\p\\e.md').id, 'p10', 'Ruling V27: auch die abgelehnte p9 hebt den Zähler – nie eine Kennung doppelt');
        eq([t.adopt('terminal', 'C:\\p\\g.md'), t.adopt('', 'C:\\p\\h.md'), t.adopt('p 30', 'C:\\p\\i.md'), t.adopt('p' + '3'.repeat(40), 'C:\\p\\i.md'),
            t.adopt('P30', 'C:\\p\\b.md'), t.adopt('p-30', 'C:\\p\\b.md'), t.adopt(null, 'C:\\p\\j.md'), t.adopt(30, 'C:\\p\\j.md')],
           [false, false, false, false, false, false, false, false], 'Terminal und ungültige Formen (auch zu lang, P groß, Zeichen außer Ziffern)');
        eq(t.open('C:\\p\\k.md').id, 'p11', 'ungültige Formen heben nichts');
        eq([t.adopt('p20', ''), t.adopt('p21', null)], [false, false], 'gültige Kennung ohne Pfad: abgelehnt');
        eq(t.open('C:\\p\\l.md').id, 'p22', '… hebt den Zähler aber (V27)');
        t.reserve('p30'); t.reserve('P40'); t.reserve('p-50'); t.reserve('p' + '6'.repeat(40)); t.reserve(70); t.reserve(null);
        eq(t.open('C:\\p\\m.md').id, 'p31', 'reserve: nur eine gültige p‹n› hebt den Zähler');
        eq(t.adopt('p3', 'C:\\p\\n.md'), true, 'kleinere Nummer: übernommen');
        eq(t.open('C:\\p\\o.md').id, 'p32', 'der Zähler sinkt nie');
        eq(t.adopt('p99999999999999999999', 'C:\\p\\q.md'), true, 'zu große Nummer: übernommen');
        eq(t.open('C:\\p\\r.md').id, 'p33', 'ohne Wirkung auf den Zähler (Kennungen bleiben p‹Ziffern›)');
        eq(t.open('C:/P/D.md'), { id: 'w1', created: false, refused: false, detached: true }, 'übernommene Datei: kein zweiter Reiter (D10)');
        """);
    // der feste Reiter „Nutzung“.
    [Fact]
    public void Nutzung_ist_ein_fester_Reiter_hinter_Terminal_und_zaehlt_nicht() => Check("""
        const t = createTabs({ max: 2 });
        eq([t.usageOpen, t.order, t.activate('usage')], [false, ['terminal'], false], 'zu: nicht aktivierbar');
        eq([t.openUsage(), t.openUsage()], [{ created: true }, { created: false }], 'nur einmal da');
        eq([t.active, t.usageOpen, t.count, t.list], ['usage', true, 0, []], 'aktiv, aber weder in list noch in count');
        t.open('C:\\p\\a.md'); t.open('C:\\p\\b.md');
        eq([t.order, t.count, t.open('C:\\p\\c.md').refused], [['terminal', 'usage', 'p1', 'p2'], 2, true], 'Reihenfolge; die Höchstzahl gilt nur für Dateien');
        t.activate('usage');
        eq([t.next(), t.next(), t.next(), t.next()], ['p1', 'p2', 'terminal', 'usage'], 'Strg+Tab zyklisch über die Nutzung');
        eq([t.prev(), t.prev()], ['terminal', 'p2'], 'Strg+Umschalt+Tab');
        eq(TAB_ID.test(USAGE_TAB) && USAGE_TAB, 'usage', 'Kennung');
        eq(t.adopt('usage', 'C:\\p\\x.md'), false, 'kein Datei-Reiter mit der Kennung „usage“');
        """);

    [Fact]
    public void Nutzung_schliessen_waehlt_den_Nachbarn_wie_bei_Dateien() => Check("""
        const t = createTabs({ max: 5 });
        t.openUsage(); t.open('C:\\p\\a.md');
        t.activate('usage');
        eq([t.closeUsage(), t.active, t.usageOpen, t.order], ['p1', 'p1', false, ['terminal', 'p1']], 'aktiv: rechter Nachbar');
        t.openUsage();
        eq(t.active, 'usage', 'wieder offen und aktiv');
        t.activate('p1');
        eq([t.closeUsage(), t.active], ['p1', 'p1'], 'inaktiv: der aktive bleibt');
        eq(t.closeUsage(), 'p1', 'schon zu: nichts');
        t.close('p1');
        t.openUsage();
        eq([t.closeUsage(), t.active], ['terminal', 'terminal'], 'ohne Dateien: Terminal');
        // Datei-Reiter ohne Nachbarn: sein linker Nachbar ist die Nutzung.
        t.openUsage(); t.open('C:\\p\\b.md');
        eq([t.close('p2'), t.active], ['usage', 'usage'], 'der letzte Datei-Reiter fällt auf die Nutzung zurück');
        t.open('C:\\p\\c.md');
        eq([t.detach('p3'), t.active], ['usage', 'usage'], 'Abdocken ebenso');
        """);
}
