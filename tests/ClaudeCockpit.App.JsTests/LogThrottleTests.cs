// LogThrottleTests.cs – Tests für log-throttle.js (createLogThrottle) und seine Verwendung in bridge.js
// Zweck: prüft die Grenze für Meldungen der Seite an das Protokoll des Hosts: Ein Fehler, der
//        sich wiederholt (z. B. einmal je Bild im Zeichenablauf von xterm.js), füllte die Tagesdatei ohne Grenze.
//        Gleiche Meldungen gehen höchstens 20-mal je Minute hinaus, alle zusammen höchstens 100-mal; die letzte
//        erlaubte sagt, dass weitere unterdrückt werden, und die nächste gesendete nennt die Zahl der unterdrückten.
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class LogThrottleTests
{
    private static void Check(string body) => JsModule.Load("log-throttle.js", "bridge.js").Check(body);

    [Fact]
    public void Gleiche_Meldung_höchstens_20_je_Minute() => Check("""
        const admit = createLogThrottle();
        const sent = [];
        for (let i = 0; i < 25; i++) {
          const line = admit('error\nboom', 'boom', 1000 + i);
          if (line !== null) sent.push(line);
        }
        eq(sent.length, 20, '20 von 25');
        eq(sent[0], 'boom', 'unverändert');
        eq(sent[19], 'boom (weitere gleiche Meldungen werden bis zu 60 s lang nicht protokolliert)', 'Hinweis bei der letzten');
        eq([LOG_REPEAT_LIMIT, LOG_TOTAL_LIMIT, LOG_WINDOW_MS], [20, 100, 60000], 'Grenzen');
        """);

    [Fact]
    public void Nach_der_Minute_mit_Zahl_der_unterdrückten() => Check("""
        const admit = createLogThrottle();
        for (let i = 0; i < 25; i++) admit('k', 'boom', 1000);
        eq(admit('k', 'boom', 1000 + 59999), null, 'noch in der Minute');
        eq(admit('k', 'boom', 1000 + 60000), 'boom (gleiche Meldung davor 6-mal nicht protokolliert)', 'neue Minute');
        eq(admit('k', 'boom', 1000 + 60001), 'boom', 'danach wieder unverändert');
        """);

    [Fact]
    public void Verschiedene_Meldungen_zählen_getrennt_aber_höchstens_100() => Check("""
        const admit = createLogThrottle();
        eq(admit('a', 'a', 0), 'a', 'a');
        eq(admit('b', 'b', 0), 'b', 'b zählt getrennt');
        let sent = 2;
        for (let i = 0; i < 150; i++) if (admit('k' + i, 'x' + i, 10) !== null) sent++;
        eq(sent, 100, 'alle zusammen höchstens 100 je Minute');
        eq(admit('neu', 'neu', 59999), null, 'auch eine neue Meldung nicht');
        eq(admit('neu', 'neu', 60000), 'neu (gleiche Meldung davor 1-mal nicht protokolliert)', 'nach der Minute wieder');
        """);

    [Fact]
    public void Bridge_begrenzt_log() => Check("""
        // createBridge(post, { now }) nimmt die Grenze für jede log-Zeile (Fehler in Empfängern, Fehler der Seite).
        let clock = 0;
        const posted = [];
        const bridge = createBridge(json => posted.push(JSON.parse(json)), { now: () => clock });
        bridge.on('output', () => { throw new Error('kaputt'); });
        for (let i = 0; i < 30; i++) bridge.receive({ type: 'output', data: 'x' });
        eq(posted.length, 20, 'nur 20 Zeilen');
        clock = 60000;
        bridge.receive({ type: 'output', data: 'x' });
        eq(posted[20].text.endsWith('(gleiche Meldung davor 10-mal nicht protokolliert)'), true, 'Zahl der unterdrückten');
        bridge.send('ready', { term: 'main' });
        eq(posted[21].type, 'ready', 'andere Nachrichten sind nicht begrenzt');
        """);
}
