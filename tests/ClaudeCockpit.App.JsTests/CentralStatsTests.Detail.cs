// CentralStatsTests.Detail.cs – Tests der Kennzahlen der Statistik auf der Seite einer Sitzung und der Zeile im Band
// Zweck: prüft im Schein-DOM, wie der Host die Seite bedient: laufende Sitzung (zweite Reihe mit drei Feldern in derselben Karte), ruhende
//        Sitzung (Karte mit vier Feldern samt „Modell“ „meistgenutzt laut Protokoll“), „Fenstergröße unbekannt“, nicht gezählte Sitzung
//        („–“ mit „noch nicht gezählt“), angehängtes Cockpit (nichts Neues), der Textknopf „Im Bereich „Statistik“ zeigen“ (Bereichswechsel,
//        Auswahl bleibt, Fokus auf den Reiter) und die Zeile im Band (nur bei gewähltem Bereich „Statistik“, laufendem Zählen und nicht
//        aktiver Zentrale). Zeitzone der Engine Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10 Ortszeit (FakeDom).
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsTests
{
    private const string DetailRig = """
        const live = (f = {}) => row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha',
          model: 'Opus 5.5', effort: 'high', context: { used: 300000, size: 1000000 }, ...f });
        const figsOf = () => byClass(view(), 'wb-fig').map(f => [text(f, 'wb-fig__k'), text(f, 'wb-fig__v'), text(f, 'wb-fig__s')]);
        const showBtn = () => walk(view(), n => n.tagName === 'BUTTON' && n.dataset.act === 'stats-show')[0] ?? null;
        const note = () => byId('central-stats-note') ?? null;
        const SHOW = 'Im Bereich „Statistik“ zeigen';
        const NOT = 'noch nicht gezählt';

        """;

    private static void CheckDetail(string body) => Check(DetailRig + body);

    [Fact]   // 5: laufende Sitzung – zweite Reihe in derselben Karte mit „Kontext höchstens“, „Werkzeugaufrufe“ und „Token“
    public void Laufende_Sitzung_zweite_Reihe_drei_Felder() => CheckDetail("""
        open();
        config();
        state([live()], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(byClass(view(), 'wb-figures').length, 1, 'eine Karte');
        eq(byClass(view(), 'wb-figures--rows').length, 1, 'Raster mit zweiter Reihe (Trenner nur dort, M1)');
        eq(figsOf(), [
          ['Modell', 'Opus 5.5', 'laut Statuszeile'], ['Effort', 'high', 'aktuell'], ['Kontext', '30 %', '300k von 1M'],
          ['Kontext höchstens', '60' + N + 'k', '6,0' + N + '% von 1' + N + 'M · Grundlast 20' + N + 'k'],
          ['Werkzeugaufrufe', '16', 'davon 0 in Agenten'],
          ['Token', '18,5' + N + 'M', '86' + N + '% aus dem Cache gelesen']], 'drei Felder nach der ersten Reihe');
        eq([showBtn().textContent, showBtn().className.split(' ').includes('wb-linkbtn')], [SHOW, true], 'darunter der Textknopf');
        onlyAllowed();
        """);

    [Fact]   // Unterzeile der Kennzahl „Effort“; ohne Ultracode wie bisher „aktuell“
    public void Laufende_Sitzung_zeigt_Ultracode_unter_dem_Effort() => CheckDetail("""
        open();
        config();
        state([{ ...live(), ultracode: true }], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(figsOf()[1], ['Effort', 'high', 'Ultracode an'], 'an');
        state([{ ...live(), ultracode: false }], { folders: [folder(P)] });
        eq(figsOf()[1], ['Effort', 'high', 'aktuell'], 'wieder aus');
        onlyAllowed();
        """);

    [Fact]   // 5: ruhende Sitzung – Karte mit vier Feldern, „Modell“ mit „meistgenutzt laut Protokoll“
    public void Ruhende_Sitzung_Karte_mit_Modell_meistgenutzt() => CheckDetail("""
        open();
        config();
        state([live(), row(G(2), { cwd: P, title: 'Zweite in Alpha' })], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + G(2)).fire('click', { detail: 1 });
        eq(byClass(view(), 'wb-figures').length, 1, 'eine Karte, vorher keine');
        eq(figsOf(), [
          ['Modell', 'Opus 5.5', 'meistgenutzt laut Protokoll'],
          ['Kontext höchstens', '70' + N + 'k', '7,0' + N + '% von 1' + N + 'M · Grundlast 40' + N + 'k'],
          ['Werkzeugaufrufe', '4', 'davon 0 in Agenten'],
          ['Token', '5,5' + N + 'M', '92' + N + '% aus dem Cache gelesen']], 'vier Felder');
        eq(showBtn().textContent, SHOW, 'der Textknopf steht auch hier');
        onlyAllowed();
        """);

    [Fact]   // 5: ohne Fenstergröße im Modellkatalog „Fenstergröße unbekannt · Grundlast …“
    public void Ohne_Fenstergroesse_Fenstergroesse_unbekannt() => CheckDetail("""
        open();
        config();
        state([live()], { folders: [folder(P)] });
        xstate({ catalog: [] });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        eq(figsOf()[3], ['Kontext höchstens', '60' + N + 'k', 'Fenstergröße unbekannt · Grundlast 20' + N + 'k'], 'ohne Fenstergröße');
        onlyAllowed();
        """);

    [Fact]   // nicht in stats.db – „–“ mit „noch nicht gezählt“, bei laufenden die zweite Reihe, bei ruhenden die Karte
    public void Nicht_gezaehlt_Strich_und_noch_nicht_gezaehlt() => CheckDetail("""
        open();
        config();
        state([live({ sessionId: G(5) }), row(G(3), { cwd: P, title: 'Nie gezählt' })], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + G(5)).fire('click', { detail: 1 });
        eq(figsOf().slice(3), [['Kontext höchstens', '–', NOT], ['Werkzeugaufrufe', '–', NOT], ['Token', '–', NOT]], 'laufend: zweite Reihe');
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq(figsOf(), [['Modell', '–', NOT], ['Kontext höchstens', '–', NOT], ['Werkzeugaufrufe', '–', NOT], ['Token', '–', NOT]], 'ruhend: Karte');
        eq(showBtn().textContent, SHOW, 'Textknopf auch dann');
        onlyAllowed();
        """);

    [Fact]   // 5: Angehängtes Cockpit (pid:…) – keine neuen Felder, kein Textknopf; ohne Antwort des Hosts auch sonst keine
    public void Angehaengt_keine_neuen_Felder() => CheckDetail("""
        open();
        config();
        state([row('pid:7777', { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 7777, attached: true, backgroundId: 'a1b2c3d4',
          cwd: 'D:\\Beta', title: 'Angehängte', model: 'Opus 5.5', effort: 'high', context: { used: 1000, size: 1000000 } }),
          row('pid:8888', { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 8888, cwd: 'D:\\Beta', title: 'Neues Cockpit',
          model: 'Opus 5.5', effort: 'high', context: { used: 1000, size: 1000000 } }),
          ], { folders: [folder(B)] });
        rowEl('s:pid:7777').fire('click', { detail: 1 });
        eq([byClass(view(), 'wb-figures').length, showBtn()], [1, null], 'noch keine Antwort des Hosts: nur die erste Reihe');
        xstate();
        rowEl('s:pid:7777').fire('click', { detail: 1 });
        eq([figsOf().map(f => f[0]), showBtn()], [['Modell', 'Effort', 'Kontext'], null], 'angehängt: nur die erste Reihe');
        rowEl('s:pid:8888').fire('click', { detail: 1 });
        eq([figsOf().map(f => f[0]), showBtn()], [['Modell', 'Effort', 'Kontext'], null], 'pid:-Zeile: nur die erste Reihe');
        onlyAllowed();
        """);

    [Fact]   // 5: eine neue Übersicht (central-stats) führt die offene Seite einer Sitzung nach, ohne central-select (Zweig digestChanged)
    public void Offene_Seite_wird_durch_central_stats_nachgefuehrt() => CheckDetail("""
        open();
        config();
        state([live()], { folders: [folder(P)] });
        xstate({ sessions: [] });
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const before = count('central-select');
        eq(figsOf().slice(3), [['Kontext höchstens', '–', NOT], ['Werkzeugaufrufe', '–', NOT], ['Token', '–', NOT]], 'vorher: nicht gezählt');
        xstate();
        eq(figsOf().slice(3).map(f => [f[0], f[1]]), [['Kontext höchstens', '60' + N + 'k'], ['Werkzeugaufrufe', '16'], ['Token', '18,5' + N + 'M']],
          'nachher: die Zahlen der Sitzung, ohne neue Auswahl');
        eq(count('central-select'), before, 'kein central-select dazwischen');
        onlyAllowed();
        """);

    [Fact]   // 5: „Gerade nicht in der Liste“ zeigt keine Kennzahlen der Statistik, auch wenn die Übersicht die Sitzung kennt
    public void Gerade_nicht_in_der_Liste_ohne_Kennzahlen_der_Statistik() => CheckDetail("""
        open();
        config();
        state([live(), row(G(2), { cwd: P, title: 'Zweite in Alpha' })], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + G(2)).fire('click', { detail: 1 });
        eq(byClass(view(), 'wb-fig').length, 4, 'in der Liste: vier Felder (Übersicht kennt die Sitzung)');
        state([live()], { folders: [folder(P)] });
        eq([text(view(), 'wb-callout__title'), byClass(view(), 'wb-fig').length, showBtn()], ['Sitzung gerade nicht in der Liste', 0, null],
          'nicht in der Liste: keine Kennzahlen, kein Textknopf');
        onlyAllowed();
        """);

    [Fact]   // 5: „Im Bereich „Statistik“ zeigen“ wechselt den Bereich, die Auswahl bleibt, der Fokus liegt auf dem Reiter
    public void Im_Bereich_Statistik_zeigen_wechselt_Fokus_auf_Reiter() => CheckDetail("""
        open();
        config();
        state([live()], { folders: [folder(P)] });
        xstate();
        rowEl('s:' + RUN).fire('click', { detail: 1 });
        const before = count('central-select');
        showBtn().focus();
        showBtn().fire('click', { detail: 1 });
        eq([last('central-area'), tabX.getAttribute('aria-selected'), paneX.hidden, paneS.hidden, document.activeElement === tabX, count('central-select')],
          [{ type: 'central-area', area: 'stats' }, 'true', false, true, true, before], 'Bereich „Statistik“, Fokus auf dem Reiter, keine neue Auswahl');
        eq(xchips().includes('Sitzung „Läuft in Alpha“'), true, 'die Auswahl bleibt: Umfang ist diese Sitzung');
        onlyAllowed();
        """);

    [Fact]   // 6: Zeile im Band nur bei gewähltem Bereich „Statistik“, laufendem Zählen und nicht aktiver Zentrale
    public void Zeile_im_Band_nur_bei_Statistik_Zaehlen_und_nicht_aktiv() => CheckDetail("""
        const TEXT = 'Statistik: 3 von 44 Projekten gezählt – sie zählt weiter, sobald die Zentrale aktiv ist.';
        showStats();
        xstate({ firstPass: true });
        xreading({ done: 3, total: 44, percent: 7, paused: false }, true);
        eq(note(), null, 'Zentrale aktiv: keine Zeile (die Zählzeile des Bereichs genügt)');
        win.fire('blur');
        eq([text(note(), 'wb-note__text'), note().getAttribute('role'), text(note(), 'wb-icon'), byId('central-notes').hidden], [TEXT, null, '\uE9D2', false],
          'nicht aktiv: die Zeile, ohne Live-Bereich, Symbol E9D2');
        xreading({ done: 4, total: 44, percent: 9, paused: true }, true);
        eq(text(note(), 'wb-note__text'), TEXT.replace('3 von', '4 von'), 'der Zählstand folgt');
        tabS.fire('click', { detail: 1 });
        eq([note(), byId('central-notes').hidden], [null, true], 'anderer Bereich: keine Zeile');
        tabX.fire('click', { detail: 1 });
        eq(text(note(), 'wb-note__text'), TEXT.replace('3 von', '4 von'), 'zurück in „Statistik“: wieder da');
        xreading({ done: 1, total: 1, percent: 100, paused: true }, false);
        eq(text(note(), 'wb-note__text'), 'Statistik: 1 von 1 Projekt gezählt – sie zählt weiter, sobald die Zentrale aktiv ist.', 'ein Projekt: Einzahl');
        win.fire('focus');
        eq(note(), null, 'wieder aktiv: die Zeile geht');
        win.fire('blur');
        xreading(null, false);
        eq([note(), byId('central-notes').hidden], [null, true], 'fertig gezählt: keine Zeile');
        onlyAllowed();
        """);
}
