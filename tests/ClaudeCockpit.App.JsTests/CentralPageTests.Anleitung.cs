// CentralPageTests.Anleitung.cs – Tests für die Hinweise der „Ersten Anleitung“ in central-page.js (Teildatei von CentralPageTests)
// Zweck: die Zentrale fragt die Folge erst beim ersten Stand und nur bei aktivem,
//        nicht minimiertem Fenster ohne Cockpits im Rahmen; Ereignis-Hinweise (Reiter, Fortsetzen) kommen bei ihrem Auslöser und je Auswahl
//        einmal; ohne `guide.enabled` in config geschieht nichts; ⚙ → „Anleitung …“ öffnet den Dialog mit „n von 9“ ohne Nachricht an den
//        Host. Die Antworten des Hosts sind hier Fehlerstände (guide-state mit error), damit die Blase selbst (GuideBubbleTests) nicht
//        ins Schein-DOM greift.
// Stand: 2026-12-04
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    private const string GuideRig = """
        const guideOn = (on = true) => config({}, { guide: { enabled: on } });
        const fail = () => host('guide-state', { error: true, install: null, seen: {}, offer: { starts: 0, accepted: false }, granted: false });
        const requests = () => sent().filter(m => m.type === 'guide-request');
        const ok = () => host('guide-state', { error: false, install: 'new', seen: {}, offer: { starts: 0, accepted: false }, granted: false });

        """;

    [Fact]
    public void Anleitung_ohne_guide_in_config_fragt_nichts() => Check(Three + GuideRig + """
        open();
        config();
        state(three());
        eq(requests().length, 0, 'ohne guide.enabled nichts');
        guideOn(false);
        state(three());
        eq(requests().length, 0, 'ausgeschaltet nichts');
        """);

    [Fact]   // nur bei aktivem Fenster
    public void Anleitung_wartet_bei_inaktivem_Fenster_bis_zum_Aktivwerden() => Check(Three + GuideRig + """
        open();
        guideOn();
        win.fire('blur');
        eq(requests().length, 0, 'vor dem Stand nichts');
        state(three());
        eq(requests().length, 0, 'inaktiv: wartet');
        win.fire('focus');
        eq(requests().map(m => m.series), ['central'], 'beim Aktivwerden die Folge der Zentrale');
        eq(Array.isArray(requests()[0].known) && requests()[0].known.length > 0, true, 'mit den bekannten Kennungen');
        fail();
        state(three());
        win.fire('blur'); win.fire('focus');
        eq(requests().length, 1, 'nur einmal je Seite');
        """);

    [Fact]   // Cockpits im Rahmen
    public void Anleitung_wartet_solange_Cockpits_im_Rahmen_stehen() => Check(Framed + GuideRig + """
        open();
        guideOn();
        state(framed([WAIT, RUN]), frameOf([WAIT, RUN]));
        eq(requests().length, 0, 'Spalten im Rahmen: wartet');
        state(framed([]), frameOf([]));
        eq(requests().map(m => m.series), ['central'], 'ohne Spalten kommt die Folge');
        """);

    [Fact]   // Reiter beim ersten Öffnen
    public void Anleitung_Reiter_loest_Einzelhinweis_aus() => Check(Three + GuideRig + """
        open();
        guideOn();
        state(three());
        fail();
        tabTasks.fire('click', { detail: 1 });
        eq(requests().map(m => m.series ?? null), ['central', null], 'der Reiter fragt einen Einzelhinweis (ohne Folge)');
        fail();
        eq(sent().filter(m => m.type === 'guide-seen').length, 0, 'die Seite merkt nichts selbst');
        """);

    [Fact]   // central.resume bei der ersten Detailseite einer Sitzung
    public void Anleitung_Fortsetzen_beim_Waehlen_einer_Sitzung_einmal_je_Wahl() => Check(Three + GuideRig + """
        open();
        guideOn();
        state(three());
        fail();
        rowEl('s:' + PAST).fire('click', { detail: 1 });
        const n = requests().length;
        eq(n, 2, 'Folge und central.resume');
        fail();
        state(three());
        eq(requests().length, n, 'ein neuer Stand fragt nicht erneut');
        """);

    [Fact]   // ⚙ → „Anleitung …“, „n von 9“, Esc schließt
    public void Anleitung_Menue_oeffnet_Dialog_mit_n_von_9() => Check(Three + GuideRig + """
        open();
        guideOn();
        state(three());
        fail();
        gear.fire('click', { detail: 1 });
        const menu = document.getElementById('central-settings-menu');
        const entries = walk(menu, n => n.tagName === 'BUTTON').map(b => text(b, 'context-menu__label'));
        eq(entries.slice(-4), ['claude.ai im Cockpit: abmelden und Daten löschen', 'Anleitung …', 'Voraussetzungen …',
          'Alle Einstellungen: config.json im Editor öffnen'], 'Eintrag vor Voraussetzungen');
        const before = sent().length;
        walk(menu, n => n.tagName === 'BUTTON')[entries.indexOf('Anleitung …')].fire('click', { detail: 1 });
        const dialogNode = walk(document.body, n => n.className.split(' ').includes('wb-guide-dialog'))[0];
        eq(dialogNode !== undefined, true, 'Dialog steht im Dokument');
        const heads = walk(dialogNode, n => n.className.split(' ').includes('wb-guide-dialog__h')).map(n => n.textContent);
        eq(heads[0].includes('von 9'), true, 'Zentrale zuerst, „0 von 9“: ' + heads[0]);
        eq(sent().length, before + 1, 'Öffnen schickt genau eine Anfrage');
        eq(sent().at(-1).type, 'guide-request', 'die Anfrage nach dem frischen Stand');
        eq(sent().at(-1).known.length, 18, 'mit allen Kennungen');
        const scrim = walk(document.body, n => n.className.split(' ').includes('wb-guide-scrim'))[0];
        scrim.fire('keydown', { key: 'Escape', ctrlKey: false, altKey: false, metaKey: false, shiftKey: false, preventDefault() {}, stopPropagation() {} });
        eq(walk(document.body, n => n.className.split(' ').includes('wb-guide-dialog')).length, 0, 'Esc schließt den Dialog');
        onlyAllowed();
        """);

    [Fact]   // „Alle erneut zeigen“ setzt zurück und fragt die Folge mit force und all neu an
    public void Anleitung_Alle_erneut_zeigen_fragt_die_Folge_mit_force_an() => Check(Three + GuideRig + """
        open();
        guideOn();
        state(three());
        fail();
        gear.fire('click', { detail: 1 });
        const menu = document.getElementById('central-settings-menu');
        const entries = walk(menu, n => n.tagName === 'BUTTON').map(b => text(b, 'context-menu__label'));
        walk(menu, n => n.tagName === 'BUTTON')[entries.indexOf('Anleitung …')].fire('click', { detail: 1 });
        host('guide-state', { error: false, install: 'new', seen: { 'central.projects': { v: 1, at: '2026-12-04' } }, offer: { starts: 0, accepted: false }, granted: false });
        const before = sent().length;
        const foot = walk(document.body, n => n.className.split(' ').includes('wb-guide-dialog__foot'))[0];
        const reset = walk(foot, n => n.tagName === 'BUTTON')[0];
        reset.fire('click', { detail: 1 });
        const out = sent().slice(before);
        eq(out.map(m => m.type), ['guide-reset', 'guide-request'], 'erst zurücksetzen, dann die Folge anfragen');
        eq(out[1].series, 'central', 'Folge der Zentrale');
        eq(out[1].force, true, 'mit force');
        eq(walk(document.body, n => n.className.split(' ').includes('wb-guide-dialog')).length, 0, 'Dialog zu');
        """);
}
