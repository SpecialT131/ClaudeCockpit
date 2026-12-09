// CentralPageTests.Englisch.cs – englische Texte der Seite der Zentrale (Teildatei von CentralPageTests)
// Zweck: Kopf (Marke „Hub“, Suche „Search titles or folders“, Taste „Ctrl+F“, Abzeichen), Kontingent (Stufen,
//        Rücksetzzeiten, Stand, leerer Zustand, „Reading back …“) und die Meldungen unter der Liste ohne deutsche Zeichen; Deutsch wortgleich
//        steht in CentralPageTests (Kontingent_unten_links, Abzeichen).
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    /// <summary>Wie CheckEn, dazu die Textmodule der Seite (Exporte stehen im Test bereit).</summary>
    private static void CheckPageEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
                "texts/central.js", "texts/central-talks.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + body);

    [Fact]   // Marke, Suche, Taste und Abzeichen der Kopfzeile
    public void Kopf_englisch() => CheckPageEn(Three + """
        const german = /[äöüÄÖÜß„“]/;
        eq([centralTexts.head.brand, centralTexts.head.searchKey, centralTexts.head.onlyActive], ['Hub', 'Ctrl+F', 'Only active'], 'Marke, Taste, Schalter');
        eq(centralTalksTexts.talks.placeholderPlain, 'Search titles or folders', 'Suchfeld');
        eq([centralTexts.head.today, centralTexts.head.days7, centralTexts.head.days30, centralTexts.head.all], ['Today', '7 days', '30 days', 'All'], 'Zeitraum');
        open();
        config();
        state(three(), { folders: [folder('C:\\Projekte\\Alpha', { branch: 'main' })] });
        eq([badge.hidden, badgeText.textContent, badge.getAttribute('aria-label')], [false, '1 waiting for you',
          '1 waiting for you, brings the first waiting session to the front'], 'Abzeichen');
        state([...three(), row(G(9), { source: 'terminal', open: 'elsewhere', state: 'waiting', lastActivity: iso(-30) })]);
        eq(badgeText.textContent, '2 waiting for you', 'zwei wartende');
        eq([waitingTarget([]), waitingTarget(null)], [null, null], 'ohne wartende kein Abzeichen');
        eq(german.test(badge.getAttribute('aria-label')), false, 'kein deutsches Zeichen');
        state(three(), { agents: 'failed' });
        eq(german.test(text(notes, 'wb-note__text')), false, 'Hinweis zu claude agents ohne Deutsch');
        eq(text(notes, 'wb-note__text'), 'Sessions outside the Cockpit are missing right now – the query to Claude failed.', 'Abfrage gescheitert');
        state(three(), { version: '1.2.3' });
        eq(versionEl.textContent, 'Claude Cockpit 1.2.3', 'Programmversion');
        onlyAllowed();
        """);

    [Fact]   // Stufen, Rücksetzzeiten, Stand und leerer Zustand des Kontingents; Nachlesen
    public void Kontingent_englisch() => CheckPageEn(Three + """
        const german = /[äöüÄÖÜß„“]/;
        open();
        config();
        state([], { quota: { windows: [{ name: 'seven_day', percent: 46, resetsAt: iso(3 * 86400) }, { name: 'five_hour', percent: 97, resetsAt: iso(3 * 3600) },
          { name: 'seven_day_opus', percent: 80, resetsAt: iso(2 * 86400) }], at: iso(0), live: true } });
        const bars = walk(quotaBody, n => n.getAttribute('role') === 'progressbar').map(b => b.getAttribute('aria-label'));
        eq(bars.some(b => b.endsWith(', almost full')), true, 'Stufe fast voll');
        eq(bars.some(b => b.endsWith(', high')), true, 'Stufe hoch');
        const notes2 = walk(quotaBody, n => n.className === 'wb-quota__note').map(n => n.textContent);
        eq(notes2.every(t => /^resets (at \d|\w+ at \d)/.test(t)), true, 'Rücksetzzeiten: ' + notes2.join(' | '));
        eq(notes2.some(t => /^resets at \d+:\d\d (AM|PM)$/.test(t)), true, 'heute mit 12-Stunden-Uhr: ' + notes2.join(' | '));
        eq(german.test([quotaSum.textContent, ...bars, ...notes2].join(' ')), false, 'kein deutsches Zeichen');
        state([], { quota: { windows: [{ name: 'seven_day', percent: 50, resetsAt: null }], at: '2026-10-16T09:43:00Z', live: false } });
        eq(/^As of \w+ \d+:\d\d (AM|PM)$/.test(text(quotaBody, 'wb-quota__stamp')), true, 'gemerkter Stand: ' + text(quotaBody, 'wb-quota__stamp'));
        state([], { quota: null });
        eq([quotaSum.textContent, text(quotaBody, 'wb-quota__empty')], ['unknown', 'No data yet – a Cockpit with a status line provides it.'], 'kein Stand');
        """);

    [Fact]   // „Reading back …“ in allen Formen (Band, Alle Projekte, Projekt, Auswahl), Prozent ohne Leerzeichen
    public void Nachlesen_englisch() => CheckPageEn("""
        const r = (done, total, percent) => ({ done, total, percent });
        eq(readingView(r(2, 44, 18), false, { scope: 'all' }), { text: 'Reading back… 3 of 44 projects, 18%', percent: 18 }, 'Alle Projekte');
        eq(readingView(r(0, 1, 7), false, { scope: 'all' }).text, 'Reading back… 1 of 1 project, 7%', 'ein Projekt');
        eq(readingView(r(1, 3, 50), false, { scope: 'project' }).text, 'Reading back this project… 50%', 'Projekt');
        eq(readingView(r(0, 3, 5), false, { scope: 'selection' }).text, 'Reading back the projects of the selection… 1 of 3, 5%', 'Auswahl');
        eq(readingView(r(0, 1, 5), false, { scope: 'selection' }).text, 'Reading back the project of the selection… 5%', 'Auswahl mit einem Projekt');
        eq(readingView(r(1, 3, 33), false).text, 'Reading back… 2 of 3 projects, 33%', 'Band');
        eq(readingView(r(0, 1, 9), false).text, 'Reading back earlier sessions… 9%', 'frühere Sitzungen');
        eq(readingView(r(0, 1, 9), true).text, 'Reading back earlier sessions… 9% (paused while the Hub is not active)', 'pausiert');
        """);
}
