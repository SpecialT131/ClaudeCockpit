// UsageFormatTests.cs – Tests für usage-format.js (Beschriftungen, Rücksetzzeit, Token, Farbstufe, formatBars)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class UsageFormatTests
{
    private static JsModule Berlin() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js");

    private const string Now = "const now = Date.parse('2026-11-10T12:00:00+01:00');\n";

    [Fact]
    public void Beschriftung_Woche_Sitzung_sonst_roh() => Berlin().Check("""
        eq([windowLabel('seven_day'), windowLabel('five_hour'), windowLabel('weekly_fable')],
           ['Woche', 'Sitzung', 'weekly_fable'], 'Beschriftungen');
        """);

    [Fact]
    public void Ruecksetzung_Wochentag_und_Zeit_ab_sieben_Tagen_Datum() => Berlin().Check(Now + """
        eq(formatReset(1794582000000, now), 'neu Fr 16:00', 'Freitag');
        eq(formatReset(Date.parse('2026-11-20T09:00:00+01:00'), now), 'neu 20.11.', 'zehn Tage');
        eq(formatReset(Date.parse('2026-11-17T12:00:00+01:00'), now), 'neu 17.11.', 'genau sieben Tage');
        eq(formatReset(Date.parse('2026-11-17T11:59:00+01:00'), now), 'neu Di 11:59', 'knapp unter sieben Tagen');
        eq(formatReset(null, now), '', 'fehlt');
        eq(formatReset(Number.NaN, now), '', 'ungültig');
        """);

    [Fact]
    public void Token_kurz() => Berlin().Check("""
        eq([formatTokens(312), formatTokens(57000), formatTokens(57499), formatTokens(1200000), formatTokens(1000000), formatTokens(null),
            formatTokens(999.6), formatTokens(999400), formatTokens(999600)],
           ['312', '57k', '57k', '1,2M', '1M', '–', '1k', '999k', '1M'], 'Token');
        """);

    [Fact]
    public void Stufen_ab_80_warn_ab_95_high() => Berlin().Check("""
        eq([barLevel(79.9), barLevel(80), barLevel(94.9), barLevel(95), barLevel(0), barLevel(null)],
           ['ok', 'warn', 'warn', 'high', 'ok', 'ok'], 'Stufen');
        """);

    [Fact]
    public void Fenster_mit_Zahlen_Titel_und_Vorlesetext() => Berlin().Check(Now + """
        const v = formatBars({
          windows: [{ name: 'seven_day', percent: 58.4, resetsAt: '2026-11-13T16:00:00+01:00', at: '2026-11-10T11:43:00+01:00',
                      firstPercent: 50, firstAt: '2026-11-09T09:00:00+01:00' }],
          context: { tokens: 62000, windowSize: 200000, percent: 31, at: '2026-11-10T11:43:00+01:00' },
          forwarding: true, forwardingNote: null,
        }, now);
        eq(v.windows.length, 1, 'ein Fenster');
        const w = v.windows[0];
        eq([w.name, w.label, w.text, w.percent, w.level], ['seven_day', 'Woche', '58 %', 58, 'ok'], 'Fenster');
        eq(w.title, 'Stand 11:43 · neu Fr 13.11. 16:00', 'Titel');
        eq(w.ariaLabel, 'Woche 58 %, neu Fr 16:00', 'Vorlesetext');
        eq([v.context.text, v.context.percent, v.context.level], ['31 %', 31, 'ok'], 'Kontext');
        eq(v.context.ariaLabel, 'Kontext 31 %, 62k von 200k Token', 'Kontext vorlesen');
        eq(v.context.title, 'Stand 11:43 · 62k von 200k', 'Kontext Titel');
        """);

    [Fact]
    public void Fehlendes_Fenster_zeigt_keine_Angabe_nie_null_Prozent() => Berlin().Check(Now + """
        const v = formatBars({ windows: [], context: { tokens: null, windowSize: null, percent: null, at: null },
                               forwarding: false, forwardingNote: 'Die Statuszeile ist aus.' }, now);
        eq(v.windows.map(w => [w.name, w.label, w.text, w.percent, w.level, w.noData]), [['seven_day', 'Woche', NO_DATA_TEXT, null, 'ok', true]], 'Woche fehlt');
        eq(NO_DATA_TEXT, 'keine Angabe', 'Wortlaut');
        eq(v.windows[0].title, 'Die Statuszeile ist aus.', 'Titel: der Hinweis des Hosts statt des Standardtexts');
        eq(v.windows[0].ariaLabel, 'Woche keine Angabe', 'Vorlesetext');
        eq([v.context.text, v.context.percent, v.context.noData], [NO_DATA_TEXT, null, true], 'Kontext leer');
        eq(v.context.ariaLabel, 'Kontext keine Angabe', 'Kontext vorlesen');
        eq(v.context.title, 'Die Statuszeile ist aus.', 'Kontext Titel');
        const none = formatBars(null, now);
        eq([none.windows.length, none.context.text, none.windows[0].title], [1, NO_DATA_TEXT, NO_DATA_TITLE], 'ohne Daten');
        eq(NO_DATA_TITLE, 'Keine Angabe – die Statuszeile hat noch keinen Stand geliefert.', 'Wortlaut des Titels');
        """);

    [Fact]
    public void Kontext_ohne_Fenstergroesse_nur_Token() => Berlin().Check(Now + """
        const v = formatBars({ windows: [], context: { tokens: 57000, windowSize: null, percent: null, at: null },
                               forwarding: true, forwardingNote: null }, now);
        eq([v.context.text, v.context.percent, v.context.level], ['57k', null, 'ok'], 'nur Token');
        eq(v.context.ariaLabel, 'Kontext 57k Token', 'Vorlesetext');
        """);

    [Fact]
    public void Unbekanntes_Fenster_mit_Rohnamen_und_Reihenfolge_Woche_zuerst() => Berlin().Check(Now + """
        const v = formatBars({
          windows: [{ name: 'weekly_fable', percent: 96, resetsAt: null, at: '2026-11-10T11:43:00+01:00', firstPercent: 1, firstAt: null },
                    { name: 'seven_day', percent: 80, resetsAt: null, at: null, firstPercent: 1, firstAt: null }],
          context: { tokens: null, windowSize: null, percent: null, at: null }, forwarding: true, forwardingNote: null,
        }, now);
        eq(v.windows.map(w => [w.label, w.level]), [['Woche', 'warn'], ['weekly_fable', 'high']], 'Reihenfolge und Stufen');
        """);

    [Fact]
    public void Ungueltiger_Zeittext_gilt_wie_fehlend() => Berlin().Check(Now + """
        const v = formatBars({
          windows: [{ name: 'seven_day', percent: 10, resetsAt: 'gestern', at: 'nie', firstPercent: 1, firstAt: null }],
          context: { tokens: null, windowSize: null, percent: null, at: null }, forwarding: true, forwardingNote: null,
        }, now);
        eq([v.windows[0].title, v.windows[0].ariaLabel], ['', 'Woche 10 %'], 'ohne Zeiten');
        """);

    /// <summary>Beschriftungen, Rücksetzzeit, Stand, Zuwachs und Stufen in Englisch (Formatprofil en-US, 12 Stunden).</summary>
    [Fact]
    public void Formate_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js").Check(Now + """
        eq([windowLabel('seven_day'), windowLabel('five_hour'), windowLabel('weekly_fable')], ['Week', 'Session', 'weekly_fable'], 'Beschriftungen');
        eq(formatReset(1794582000000, now), 'resets Fri 4:00 PM', 'Freitag');
        eq(formatReset(Date.parse('2026-11-20T09:00:00+01:00'), now), 'resets 11/20', 'zehn Tage');
        eq([formatTokens(1200000), formatTokens(57000), formatTokens(null)], ['1.2M', '57k', '–'], 'Token mit Dezimalpunkt');
        const bars = { windows: [{ name: 'seven_day', percent: 58, resetsAt: '2026-11-13T16:00:00+01:00', at: '2026-11-10T11:43:00+01:00',
                                   firstPercent: 54, firstAt: '2026-11-10T10:12:00+01:00' }],
                       context: { tokens: 62000, windowSize: 200000, percent: 96, at: '2026-11-10T11:43:00+01:00' } };
        const view = formatBars(bars, now);
        eq([view.windows[0].label, view.windows[0].text, view.windows[0].title, view.windows[0].ariaLabel],
           ['Week', '58%', 'as of 11:43 AM · resets Fri 11/13 4:00 PM', 'Week 58%, resets Fri 4:00 PM'], 'Woche');
        eq([view.context.text, view.context.title, view.context.ariaLabel, view.context.level],
           ['96%', 'as of 11:43 AM · 62k of 200k', 'Context 96%, 62k of 200k tokens, almost full', 'high'], 'Kontext');
        eq(formatBars({ windows: [{ name: 'seven_day', percent: 85 }] }, now).windows[0].ariaLabel, 'Week 85%, high', 'Stufe warn');
        const head = formatHead(bars, now);
        eq([head.windows[0].growth, head.windows[0].reset, head.windows[0].stamp, head.context.amount],
           ['+4% since 10:12 AM', 'resets Fri 4:00 PM', 'as of 11:43 AM', '62k of 200k'], 'Kopf');
        const none = formatBars(null, now);
        eq([none.windows[0].text, none.windows[0].title, none.context.text], ['no data', 'No data – the status line has not delivered a value yet.', 'no data'], 'ohne Angabe');
        eq([topKindLabel('instruction'), topKindLabel('agent-definition'), topKindLabel('neu'), agentKindTag('teammate'), agentKindTag('workflow-agent'), agentKindTag('main')],
           ['Instruction', 'Agent definition', 'neu', 'Teammate', 'Workflow', ''], 'Arten');
        eq(agentGroupLabel({ kind: 'main', group: 'Hauptsitzung' }), 'Main session', 'Hauptsitzung nach Art');
        eq(agentGroupLabel({ kind: 'subagent', group: 'Explore' }), 'Explore', 'Name bleibt');
        """);
}
