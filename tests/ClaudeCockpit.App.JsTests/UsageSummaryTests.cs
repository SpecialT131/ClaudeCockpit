// UsageSummaryTests.cs – Tests für usage-summary.js („Zusammenfassung kopieren“ des Reiters „Nutzung“)
// Zweck: genauer Markdown-Text für einen kleinen Bericht
//        (Überschrift mit Stand, Zeile Woche und Kontext, Tabellen der größten Posten und der Agentenarten, beide
//        Dateilisten), ohne Inhalte von Dateien, mit „≈“ für Geschätztes und „–“ für unbekannte Größen (Hook-Rückfall),
//        Striche in Namen entschärft, leerer Bericht ohne Fehler, Quelltext ohne innerHTML. Zeitzone Europe/Berlin, „jetzt“
//        ist Di 2026-11-10 11:43 (Ortszeit).
// Stand: 2026-12-09
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class UsageSummaryTests
{
    private const string Data = """
        const now = Date.parse('2026-11-10T11:43:00+01:00');
        const bars = {
          windows: [{ name: 'seven_day', percent: 58, resetsAt: '2026-11-13T16:00:00+01:00', at: '2026-11-10T11:43:00+01:00',
                      firstPercent: 54, firstAt: '2026-11-10T10:12:00+01:00' }],
          context: { tokens: 62000, windowSize: 200000, percent: 31, at: '2026-11-10T11:43:00+01:00' },
          forwarding: true, forwardingNote: null };
        const report = {
          top: [
            { kind: 'read', name: 'spezifikation.md', path: 'C:\\p\\docs\\spezifikation.md', totalTokens: 360000, tokensPerLoad: 40000, count: 9, big: true, approx: true },
            { kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 117600, tokensPerLoad: 9800, count: 12, big: false, approx: false },
          ],
          agents: [
            { group: 'Hauptsitzung', kind: 'main', runs: 1, models: ['opus'], new: 210000, cached: 3100000, share: 0.41 },
            { group: 'code-reviewer', kind: 'subagent', runs: 4, models: ['opus'], new: 165000, cached: 1900000, share: 0.32 },
          ],
          instructions: [{ path: 'C:\\p\\CLAUDE.md', count: 12, by: [], reasons: ['Start', '/compact'], tokensPerLoad: 9800, approx: false, big: false, content: 'GEHEIM' }],
          reads: [{ path: 'C:\\p\\docs\\spezifikation.md', count: 9, by: [{ group: 'code-reviewer', count: 4 }, { group: 'Hauptsitzung', count: 2 }],
                   reasons: [], tokensPerLoad: 40000, approx: true, big: true, text: 'GEHEIM' }],
          context: { last: null, lastAt: null, skillNames: ['a'], mcpServerNames: [] },
          charsPerToken: 2, calibrated: false, hookFallback: false };
        """;

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js", "usage-summary.js").Check(Data + body);

    [Fact]
    public void Genauer_Text_fuer_einen_kleinen_Bericht() => Check("""
        const expected = [
          '## Nutzung (Stand 11:43)',
          '',
          'Woche 58 % (+4 % seit 10:12) neu Fr 16:00 · Kontext 31 % (62k von 200k)',
          '',
          '### Größte Posten',
          '| Art | Name | Ladungen | je Ladung | insgesamt |',
          '|---|---|---|---|---|',
          '| gelesen | C:\\p\\docs\\spezifikation.md | 9× | ≈ 40k | ≈ 360k |',
          '| Anweisung | C:\\p\\CLAUDE.md | 12× | 10k | 118k |',
          '',
          '### Nach Agentenart',
          '| Wer | Läufe | Modell | neu | aus dem Cache | Anteil (neu) |',
          '|---|---|---|---|---|---|',
          '| Hauptsitzung | – | opus | 210k | 3,1M | 41 % |',
          '| code-reviewer | 4 | opus | 165k | 1,9M | 32 % |',
          '',
          '### Dateien – von Claude selbst geladen',
          '| Datei | Ladungen | Art | wodurch | Auslöser | je Ladung |',
          '|---|---|---|---|---|---|',
          '| C:\\p\\CLAUDE.md | 12× | – | Start, /compact | – | 10k |',
          '',
          '### Dateien – mit Read gelesen',
          '| Datei | gelesen | von | je Lesen |',
          '|---|---|---|---|',
          '| C:\\p\\docs\\spezifikation.md | 9× | code-reviewer 4, Hauptsitzung 2 | ≈ 40k |',
          '',
          '≈ = geschätzt, „–“ = Größe unbekannt. Ohne Inhalte der Dateien.',
        ].join('\n');
        eq(usageSummary(report, bars, now), expected, 'Text');
        eq(usageSummary(report, bars, now).includes('GEHEIM'), false, 'keine Dateiinhalte');
        """);

    [Fact]
    public void Unbekannte_Groesse_zeigt_Strich_nie_null() => Check("""
        const r = { ...report, instructions: [{ path: 'C:\\p\\CLAUDE.md', count: 2, by: [], reasons: ['Start'], tokensPerLoad: 0, approx: true, big: false }],
                    top: [{ kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 0, tokensPerLoad: 0, count: 2, big: false, approx: true }] };
        const text = usageSummary(r, bars, now);
        eq(text.includes('| C:\\p\\CLAUDE.md | 2× | – | Start | – | – |'), true, 'Dateiliste: –');
        eq(text.includes('| Anweisung | C:\\p\\CLAUDE.md | 2× | – | – |'), true, 'Größte Posten: – und – (nicht 0, nicht ≈ 0)');
        eq(text.includes('≈ 0'), false, 'nie ≈ 0');
        """);

    [Fact]
    public void Leerer_oder_fehlender_Bericht_wirft_nicht() => Check("""
        const text = usageSummary(null, null, now);
        eq(text.startsWith('## Nutzung (Stand 11:43)'), true, 'Überschrift');
        eq(text.includes('Woche – · Kontext –'), true, 'Woche und Kontext ohne Werte');
        eq((text.match(/Keine Einträge\./g) ?? []).length, 4, 'vier leere Listen');
        eq(usageSummary({}, undefined, now).includes('### Größte Posten'), true, 'leeres Objekt');
        """);

    [Fact]
    public void Striche_und_Umbrueche_in_Namen_halten_die_Tabelle() => Check("""
        const r = { ...report, top: [{ kind: 'skill', name: 'a|b\nc', path: null, totalTokens: 5000, tokensPerLoad: 5000, count: 1, big: false, approx: false }] };
        const text = usageSummary(r, bars, now);
        eq(text.split('\n').find(l => l.startsWith('| Skill')), '| Skill | a\\|b c | 1× | 5k | 5k |', 'Strich entschärft, Umbruch zu Leerzeichen');
        """);

    [Fact]
    public void Insgesamt_nimmt_totalTokens_des_Hosts_wie_die_Anzeige() => Check("""
        const r = { ...report, top: [{ kind: 'instruction', name: 'CLAUDE.md', path: 'C:\\p\\CLAUDE.md', totalTokens: 7000, tokensPerLoad: 9800, count: 12, big: false, approx: false }] };
        eq(usageSummary(r, bars, now).split('\n').find(l => l.startsWith('| Anweisung')), '| Anweisung | C:\\p\\CLAUDE.md | 12× | 10k | 7k |', 'totalTokens statt je Ladung mal Zahl');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML()
    {
        var source = File.ReadAllText(Path.Combine(JsModule.Root, "usage-summary.js"));
        Assert.DoesNotMatch(@"\binnerHTML\b|\bouterHTML\b|insertAdjacentHTML|scrollIntoView", Regex.Replace(source, @"^//.*$", "", RegexOptions.Multiline));
    }

    /// <summary>Überschriften, Spaltenköpfe, Zeilen und Fuß der Zusammenfassung in Englisch.</summary>
    [Fact]
    public void Zusammenfassung_englisch() => JsModule.LoadWithQuery("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&hpad=0&clock=12&am=AM&pm=PM", TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "usage-format.js", "usage-summary.js").Check(Data + """
        const lines = usageSummary(report, bars, now).split('\n');
        const has = line => eq(lines.includes(line), true, 'Zeile fehlt: ' + line);
        has('## Usage (as of 11:43 AM)');
        has('Week 58% (+4% since 10:12 AM) resets Fri 4:00 PM · Context 31% (62k of 200k)');
        has('### Largest items');
        has('| Kind | Name | Loads | Per load | Total |');
        has('| read | C:\\p\\docs\\spezifikation.md | 9× | ≈ 40k | ≈ 360k |');
        has('| Instruction | C:\\p\\CLAUDE.md | 12× | 10k | 118k |');
        has('### By agent type');
        has('| Who | Runs | Model | new | from cache | Share (new) |');
        has('| Main session | – | opus | 210k | 3.1M | 41% |');
        has('### Files – loaded by Claude itself');
        has('| File | Loads | Kind | Why | Trigger | Per load |');
        has('### Files – read with Read');
        has('| File | Reads | By | Per read |');
        has('≈ = estimated, "–" = size unknown. Without file contents.');
        """);
}
