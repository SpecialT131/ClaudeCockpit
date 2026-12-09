// FormatSourceTests.cs – Wächter und Verhaltenstests: Formate nur über format.js, Fakten über key
// Zweck: (1) Kein Modul außer format.js baut Zahlen, Datum, Uhrzeit oder Wochentage von Hand;
//        Rechenstellen tragen die Marke „format-ok: Rechnung“. (2) Fakten und Beschriftungen werden über ein Feld key
//        gewählt, nie über den deutschen Wortlaut. (3) Die Zeiten der Zentrale folgen dem Formatprofil (en-US) und
//        bleiben bei de-DE zeichengleich.
// Stand: 2026-12-08
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class FormatSourceTests
{
    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static readonly string[] Banned = [".replace('.', ',')", "toLocaleString", "['So'", "const plural"];
    private static readonly string[] Getters = ["getDate()", "getMonth()", "getHours()", "getMinutes()"];
    private const string Mark = "format-ok: Rechnung";

    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(JsModule.Root, "*.js", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "vendor" + Path.DirectorySeparatorChar)
                && !string.Equals(Path.GetFileName(f), "format.js", StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "texts" + Path.DirectorySeparatorChar));

    [Fact]
    public void Formate_nur_ueber_format_js()
    {
        var found = new List<string>();
        foreach (var file in Sources())
        {
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                var marked = line.Contains(Mark, StringComparison.Ordinal);
                if (Banned.Any(b => line.Contains(b, StringComparison.Ordinal))
                    || (!marked && Getters.Any(g => line.Contains(g, StringComparison.Ordinal))))
                    found.Add($"{Path.GetFileName(file)}:{n}");
            }
        }
        Assert.True(found.Count == 0, "Handgebaute Formate: " + string.Join(", ", found));
    }

    // Tag und Monat aus ISO-Text („JJJJ-MM-TT“) nie mit slice(8, 10) bzw. slice(5, 7) in eine Vorlage mit „.“ oder „/“ setzen
    private static readonly Regex IsoParts = new(@"\.slice\((?:8, ?10|5, ?7)\)\}[./]|[./]\$\{[^}]*\.slice\((?:8, ?10|5, ?7)\)\}", RegexOptions.CultureInvariant);

    [Fact]
    public void Keine_Datumsteile_aus_ISO_Text()
    {
        var found = new List<string>();
        foreach (var file in Sources())
        {
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                if (!line.Contains(Mark, StringComparison.Ordinal) && IsoParts.IsMatch(line)) found.Add($"{Path.GetFileName(file)}:{n}");
            }
        }
        Assert.True(found.Count == 0, "Datumsteile aus ISO-Text (stattdessen formatDate aus format.js): " + string.Join(", ", found));
    }

    [Fact]
    public void Fakten_werden_ueber_key_gewaehlt()
    {
        var word = new Regex(@"label === '[A-ZÄÖÜ]", RegexOptions.CultureInvariant);
        var found = new List<string>();
        foreach (var file in Sources())
        {
            var n = 0;
            foreach (var line in File.ReadLines(file))
            {
                n++;
                if (word.IsMatch(line)) found.Add($"{Path.GetFileName(file)}:{n}");
            }
        }
        Assert.True(found.Count == 0, "Auswahl über Beschriftung: " + string.Join(", ", found));
    }

    [Fact]
    public void Fakten_der_Aufgabendetails_tragen_key()
    {
        JsModule.Load("central-tasks-format.js").Check("""
            const d = { state: 'running', lastTool: 'Read', started: '2026-12-04T09:00:00Z' };
            const view = runDetailView({ task: { id: 't', name: 'A', folder: 'C:\\x' }, run: { state: 'running' }, detail: d, actions: {}, nowMs: Date.parse('2026-12-04T09:05:00Z'), runner: null });
            const keys = view.facts.map(f => f.key).filter(Boolean);
            eq(keys.includes('lastTool'), true, 'lastTool');
            """);
    }

    [Fact]
    public void rowTimeKind_unabhaengig_vom_Wortlaut()
    {
        JsModule.Load(Berlin, "central-format.js").Check("""
            const now = Date.parse('2026-12-04T12:00:00Z');
            eq(rowTimeKind('2026-12-04T09:00:00Z', now), 'time', 'heute');
            eq(rowTimeKind('2026-12-03T09:00:00Z', now), 'yesterday', 'gestern');
            eq(rowTimeKind('2026-11-20T09:00:00Z', now), 'date', 'früher');
            eq(rowTimeKind('Unsinn', now), '', 'ungültig');
            """);
    }

    [Fact]
    public void Zeiten_der_Zentrale_folgen_dem_Profil()
    {
        const string body = """
            const now = Date.parse('2026-12-04T12:00:00Z');
            return [rowTime('2026-12-04T00:05:00Z', now), whenText('2026-11-20T14:30:00Z', now), longWhenText('2026-11-20T14:30:00Z', now)];
            """;
        // de-DE: unverändert; en-US: 12-h-Uhr, Monat/Tag, englische Wochentage (Berlin = UTC+1 im Winter).
        JsModule.Load(Berlin, "central-format.js").Check($"eq((() => {{ {body} }})(), ['01:05', '20.11. 15:30', 'Fr 20.11.2026, 15:30'], 'de');");
        JsModule.LoadWithQuery(EnUs, Berlin, "central-format.js")
            .Check($"eq((() => {{ {body} }})(), ['1:05 AM', '11/20 3:30 PM', 'Fri 11/20/2026, 3:30 PM'], 'en');");
    }
}
