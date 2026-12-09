// GuidePlanTests.cs – Tests für guide-plan.js (reiner Ablauf der „Ersten Anleitung“)
// Zweck: was beim Öffnen fällig ist,
//        Weiter überspringt unsichtbare Schritte und zählt neu, X merkt den Rest, Angebot im Cockpit, F6 und Esc der Blase.
// Stand: 2026-12-05
namespace ClaudeCockpit.App.JsTests;

public sealed class GuidePlanTests
{
    private static void Check(string body) => JsModule.Load("guide-hints.js", "guide-plan.js").Check("""
        const fresh = () => ({ error: false, install: 'new', seen: {}, offer: { starts: 0, accepted: false } });
        const withSeen = (ids) => { const s = fresh(); for (const id of ids) s.seen[id] = { v: 1, at: '2026-12-04' }; return s; };
        const on = { enabled: true, hasProjects: true };
        """ + body);

    [Fact]
    public void Zentrale_frisch_Folge_vier_ohne_Projekte_drei() => Check("""
        const a = atOpen('central', fresh(), on);
        eq(a.series.length, 4, 'vier');
        eq(a.single, null, 'kein Einzelhinweis');
        eq(stepLabel(createSeries(a.series)), '1 von 4', 'Zählung');
        const b = atOpen('central', fresh(), { enabled: true, hasProjects: false });
        eq(b.series.includes('central.scope'), false, 'ohne scope');
        eq(stepLabel(createSeries(b.series)), '1 von 3', 'Zählung ohne Projekte');
        const c = atOpen('agents', fresh(), on);
        eq(c.series, ['agents.views', 'agents.frames', 'agents.detail'], 'Agentenfenster');
        eq(atOpen('cockpit', fresh(), on), { series: null, single: null }, 'Cockpit keine Folge beim Öffnen');
        """);

    [Fact]
    public void Weiter_ueberspringt_unsichtbare_und_zaehlt_neu() => Check("""
        const ids = ['central.projects', 'central.add', 'central.scope', 'central.tabs'];
        const s0 = createSeries(ids);
        const first = nextStep(s0, id => id !== 'central.add');
        eq(first.done, false, 'nicht fertig');
        eq(first.series.ids[first.series.i], 'central.scope', 'nächster sichtbarer');
        eq(stepLabel(first.series), '2 von 3', 'zählt neu');
        const last = nextStep(first.series, () => true);
        eq(stepLabel(last.series), '3 von 3', 'dritter');
        eq(nextStep(last.series, () => true).done, true, 'danach fertig');
        eq(nextStep(s0, () => false).done, true, 'alle übrigen unsichtbar → fertig');
        // unsichtbare Schritte schon beim Start weg
        eq(createSeries(ids, id => id !== 'central.scope').ids.length, 3, 'beim Start');
        // der Ablauf der Folge liest nie die Eingabe
        eq(s0.ids.length, 4, 'Eingabe unverändert');
        """);

    [Fact]
    public void Nach_einem_Schritt_nur_noch_einzeln() => Check("""
        const s = withSeen(['central.projects']);
        const a = atOpen('central', s, on);
        eq(a.series, null, 'keine Folge mehr');
        eq(a.single, 'central.add', 'nächster einzeln');
        // sichtbarer nächster Schritt: ein unsichtbarer wird übergangen
        eq(atOpen('central', s, { ...on, visible: id => id !== 'central.add' }).single, 'central.scope', 'unsichtbar übersprungen');
        // höhere Version in der Tabelle: wieder ungesehen
        const old = fresh(); old.seen['central.projects'] = { v: 0, at: 'x' };
        eq(isSeen(old, hintById('central.projects')), false, 'ältere Version');
        eq(isSeen(withSeen(['central.projects']), hintById('central.projects')), true, 'gleiche Version');
        const newer = fresh(); newer.seen['central.projects'] = { v: 2, at: 'x' };
        eq(isSeen(newer, hintById('central.projects')), true, 'neuere Version');
        eq(atOpen('central', old, on).series.length, 4, 'ohne gesehenen Schritt weiter Folge');
        """);

    [Fact]
    public void Bestand_sieht_nur_whatsnew() => Check("""
        const all = GUIDE_HINTS.filter(h => h.id !== 'whatsnew.guide').map(h => h.id);
        const s = withSeen(all);
        s.install = 'existing';
        eq(atOpen('central', s, on), { series: null, single: 'whatsnew.guide' }, 'nur whatsnew');
        eq(atOpen('agents', s, on), { series: null, single: null }, 'Agentenfenster nichts');
        s.seen['whatsnew.guide'] = { v: 1, at: 'x' };
        eq(atOpen('central', s, on), { series: null, single: null }, 'danach nichts');
        """);

    [Fact]
    public void X_merkt_den_Rest() => Check("""
        const ids = ['central.projects', 'central.add', 'central.scope', 'central.tabs'];
        const s = createSeries(ids); s.i = 1;
        eq(closeItems(s), [{ id: 'central.add', v: 1 }, { id: 'central.scope', v: 1 }, { id: 'central.tabs', v: 1 }], 'drei Einträge');
        eq(closeItems({ ids: ['gibt.es.nicht'], i: 0 }), [], 'unbekannte Kennung entfällt');
        """);

    [Fact]
    public void Angebot_faellig_weiter_und_Grenze() => Check("""
        eq(offerView(fresh(), true), { due: true, again: false }, 'frisch');
        const acc = fresh(); acc.offer.accepted = true;
        eq(offerView(acc, true), { due: true, again: true }, 'angenommen');
        const three = fresh(); three.offer.starts = 3;
        eq(offerView(three, true).due, false, '3 Starts');
        const two = fresh(); two.offer.starts = 2;
        eq(offerView(two, true).due, true, '2 Starts');
        eq(offerView(withSeen(['cockpit.offer']), true).due, false, 'Angebot gesehen');
        eq(offerView(withSeen(['cockpit.tools', 'cockpit.sidebar', 'cockpit.windows']), true).due, false, 'alle drei gesehen');
        eq(offerView(withSeen(['cockpit.tools']), true).due, true, 'einer gesehen');
        eq(offerView(fresh(), false).due, false, 'ausgeschaltet');
        eq(noThanksItems().map(i => i.id), ['cockpit.offer', 'cockpit.tools', 'cockpit.sidebar', 'cockpit.windows'], 'Nein danke');
        """);

    [Fact]
    public void Abgeschaltet_zeigt_nichts() => Check("""
        const none = { series: null, single: null };
        eq(atOpen('central', fresh(), { enabled: false, hasProjects: true }), none, 'aus');
        eq(atOpen('agents', fresh(), { enabled: false }), none, 'aus ohne Projekte');
        eq(atOpen('central', null, on), none, 'ohne Zustand');
        eq(atOpen('central', { ...fresh(), error: true }, on), none, 'Fehler');
        eq(offerView(null, true), { due: false, again: false }, 'Angebot ohne Zustand');
        eq(offerView({ ...fresh(), error: true }, true).due, false, 'Angebot bei Fehler');
        """);

    [Fact]
    public void F6_und_Esc_der_Blase() => Check("""
        const k = (key, extra = {}) => ({ key, shiftKey: false, ctrlKey: false, altKey: false, metaKey: false, ...extra });
        eq(guideKey(k('F6'), { open: true, inBubble: false }), 'enter', 'F6 hinein');
        eq(guideKey(k('F6'), { open: true, inBubble: true }), 'leave', 'F6 zurück');
        eq(guideKey(k('F6', { shiftKey: true }), { open: true, inBubble: false }), 'enter', 'Umschalt+F6 hinein');
        eq(guideKey(k('F6', { shiftKey: true }), { open: true, inBubble: true }), 'leave', 'Umschalt+F6 zurück');
        eq(guideKey(k('F6'), { open: false, inBubble: false }), null, 'geschlossen');
        eq(guideKey(k('Escape'), { open: true, inBubble: true }), 'close', 'Esc drin');
        eq(guideKey(k('Escape'), { open: true, inBubble: false }), null, 'Esc draußen');
        eq(guideKey(k('Escape', { ctrlKey: true }), { open: true, inBubble: true }), null, 'Strg+Esc');
        eq(guideKey(k('F6', { altKey: true }), { open: true, inBubble: false }), null, 'Alt+F6');
        eq(guideKey(k('a'), { open: true, inBubble: true }), null, 'andere Taste');
        """);

    [Fact]
    public void stepLabel_englisch() => JsModule.LoadWithQuery("?lang=en", "guide-hints.js", "guide-plan.js").Check("""
        eq(stepLabel({ i: 1, ids: ['a', 'b', 'c', 'd'] }), '2 of 4', 'Schritt');
        """);
}
