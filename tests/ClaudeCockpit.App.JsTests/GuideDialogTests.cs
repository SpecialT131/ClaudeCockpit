// GuideDialogTests.cs – Tests für guide-dialog.js (Modell des Dialogs „Anleitung“) und die Texthilfen aus guide-hints.js
// Zweck: Gruppen mit Zählung, Zeilen mit Zustand und Grund, Schalter; dazu fillText
//        (Platzhalter) und splitLead (fetter Anfang bis zum ersten Doppelpunkt, nur Text, nie HTML).
// Stand: 2026-12-05
namespace ClaudeCockpit.App.JsTests;

public sealed class GuideDialogTests
{
    private static void Check(string body) => JsModule.Load("guide-hints.js", "guide-dialog.js").Check("""
        const fresh = () => ({ error: false, install: 'new', seen: {}, offer: { starts: 0, accepted: false } });
        const seenState = (ids) => { const s = fresh(); for (const id of ids) s.seen[id] = { v: 1, at: '2026-12-04' }; return s; };
        const model = (o) => guideDialogModel({ state: fresh(), enabled: true, current: 'central', visible: () => true, ...o });
        """ + body);

    [Fact]
    public void Gruppen_aktuelles_Fenster_zuerst_mit_Zaehlung() => Check("""
        const m = model({ current: 'agents', state: seenState(['central.projects', 'central.add', 'central.tabs']) });
        eq(m.groups.map(g => g.win), ['agents', 'central', 'cockpit'], 'aktuelles Fenster zuerst, dann der Rest in fester Reihenfolge');
        const central = m.groups.find(g => g.win === 'central');
        eq([central.total, central.seen, central.label], [9, 3, 'Zentrale'], 'Zentrale: 9 ohne whatsnew.guide, 3 gesehen');
        eq(central.rows.some(r => r.id === 'whatsnew.guide'), false, 'whatsnew.guide steht nicht in der Liste (P19)');
        eq(m.groups[0].total, 3, 'Agentenfenster hat 3');
        eq(m.groups.find(g => g.win === 'cockpit').total, 5, 'Cockpit hat 5');
        const c = model({ current: 'central' });
        eq(c.groups[0].win, 'central', 'Zentrale zuerst, wenn sie aktuell ist');
        """);

    [Fact]
    public void Zeilen_mit_Zustand_und_Grund() => Check("""
        const visible = (id) => id === 'central.tab.files' ? { reason: 'needsTab', tab: 'Dateien' }
          : id === 'central.resume' ? { reason: 'needsSession' } : true;
        const m = model({ current: 'central', state: seenState(['central.projects']), visible });
        const rows = Object.fromEntries(m.groups[0].rows.map(r => [r.id, r]));
        eq(rows['central.projects'].status, { seenAt: '04.12.2026' }, 'gesehen: Datum');
        eq(rows['central.add'].status, 'new', 'ungesehen: neu');
        eq(rows['central.add'].show, { enabled: true, reason: null }, 'sichtbares Ziel: Zeigen frei');
        eq(rows['central.resume'].show, { enabled: false, reason: GUIDE_TEXTS.needsSession }, 'Grund aus GUIDE_TEXTS');
        eq(rows['central.tab.files'].show.enabled, false, 'Reiter-Grund: gesperrt');
        eq(rows['central.tab.files'].show.reason, fillText(GUIDE_TEXTS.needsTab, { tab: 'Dateien' }), 'Reiter-Grund mit Namen');
        eq(rows['central.projects'].title, 'Projekte und Sitzungen', 'Titel');
        eq(rows['central.projects'].text.startsWith('Links stehen deine Projekte'), true, 'Text');
        eq(rows['central.projects'].elsewhere, null, 'dieses Fenster: kein Verweis');
        const other = m.groups.find(g => g.win === 'agents').rows[0];
        eq(other.show, null, 'anderes Fenster: kein Zeigen');
        eq(other.elsewhere, 'im Fenster „Agentenfenster“', 'Verweis auf das Fenster');
        // höhere Version in der Tabelle gilt als neu
        const old = fresh(); old.seen['central.add'] = { v: 0, at: '2026-12-04' };
        eq(model({ state: old }).groups[0].rows.find(r => r.id === 'central.add').status, 'new', 'ältere Version: neu');
        eq(formatSeenDate('2026-12-04'), '04.12.2026', 'Datum');
        eq(formatSeenDate('gestern'), '', 'ungültiges Datum');
        """);

    [Fact]
    public void Schalter_folgt_enabled_und_Fehlerzustand_zaehlt_nichts() => Check("""
        eq(model({ enabled: true }).enabled, true, 'an');
        eq(model({ enabled: false }).enabled, false, 'aus');
        const broken = model({ state: { error: true, seen: {} } });
        eq(broken.groups[0].seen, 0, 'ohne Zustand nichts gesehen');
        eq(model({ state: null }).groups.length, 3, 'ohne Zustand trotzdem die Liste');
        """);

    [Fact]
    public void Texthilfen_fillText_und_splitLead() => Check("""
        eq(fillText('Hinweis {n} von {m}: {title}.', { n: 2, m: 4, title: 'Reiter' }), 'Hinweis 2 von 4: Reiter.', 'Platzhalter');
        eq(fillText('{x} und {x}', { x: '<b>' }), '<b> und <b>', 'Text bleibt Text, auch doppelt');
        eq(fillText('ohne {fehlt}', {}), 'ohne {fehlt}', 'unbekannter Platzhalter bleibt');
        eq(splitLead('Seitenleiste: rechts Agenten.'), { lead: 'Seitenleiste:', rest: ' rechts Agenten.' }, 'Anfang bis Doppelpunkt');
        eq(splitLead('Kein Doppelpunkt hier'), { lead: '', rest: 'Kein Doppelpunkt hier' }, 'ohne Doppelpunkt');
        eq(splitLead('Ein sehr langer Anfang ohne baldigen Doppelpunkt, später: Ende'), { lead: '', rest: 'Ein sehr langer Anfang ohne baldigen Doppelpunkt, später: Ende' }, 'nur ein kurzer Anfang');
        eq(hintById('cockpit.sidebar').boldLead, true, 'Seitenleiste: Anfang fett');
        eq(splitLead(hintText(hintById('cockpit.sidebar'), 'text')).lead, 'Seitenleiste:', 'Text der Tabelle');
        """);

    [Fact]
    public void Datum_gesehen_nach_Formatprofil_der_Region() =>
        JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM",
            "guide-hints.js", "guide-dialog.js").Check("""
        eq(formatSeenDate('2026-12-04'), '12/4/2026', 'en-US');
        eq(formatSeenDate('gestern'), '', 'ungültiges Datum');
        eq(guideDialogModel({ state: { error: false, install: 'new', seen: { 'central.projects': { v: 1, at: '2026-12-04' } },
          offer: { starts: 0, accepted: false } }, enabled: true, current: 'central' }).groups[0].rows[0].status, { seenAt: '12/4/2026' }, 'Zeile');
        eq(guideDialogModel({ state: null, enabled: true, current: 'agents' }).groups.map(g => g.label), ['Agents window', 'Hub', 'Cockpit'], 'Namen englisch');
        """);
}
