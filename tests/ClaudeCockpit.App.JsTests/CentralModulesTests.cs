// CentralModulesTests.cs – Tests für die ausgelagerten reinen Bausteine der Zentrale
// Stand: 2026-12-22
using System.Text.RegularExpressions;
using Jint;
using Jint.Runtime;

namespace ClaudeCockpit.App.JsTests;

public sealed class CentralModulesTests
{
    private static readonly string[] PrefsNames =
        ["CENTRAL_PERIODS", "CENTRAL_LIST_MODES", "PREFS_PENDING_MS", "normalizeCentralPrefs", "createCentralPrefs", "samePrefs"];
    private static readonly string[] QuotaNames = ["resetText", "quotaView", "readingView"];
    private static readonly string[] KeysNames = ["waitingTarget", "centralKeyAction"];
    private static readonly string[] DetailViewNames =
    [
        "DETAIL_ICONS", "ELSEWHERE_REASON", "NO_FOLDER_REASON", "NO_BACKGROUND_REASON", "ATTACH_HINT", "NO_FOLDER_TEXT", "TABLE_LIMIT",
        "RECENT_LIMIT", "LOG_CLAMP_LINES", "LOG_LINE_CHARS", "sessionActions", "sessionCallout", "sessionChips", "sessionFigures",
        "sessionFacts", "logLines", "latestSession", "projectActions", "projectCallout", "visibilityAction", "rowMenuItems", "emptyView", "buildDetailView",
    ];

    /// <summary>Exporte von central-page.js vor dem Auslagern: genau diese, nicht mehr und nicht weniger.</summary>
    private static readonly string[] PageNames =
    [
        "CENTRAL_PERIODS", "CENTRAL_LIST_MODES", "PREFS_PENDING_MS", "BUSY_MS", "COPIED_MS", "normalizeCentralPrefs", "createCentralPrefs",
        "quotaView", "readingView", "waitingTarget", "centralKeyAction", "createCentralPage",
    ];

    /// <summary>Exporte von central-detail.js vor dem Auslagern: die reinen Namen und createCentralDetail.</summary>
    private static readonly string[] DetailNames = [.. DetailViewNames, "createCentralDetail"];

    private static readonly string[] NewModules = ["central-prefs.js", "central-quota.js", "central-keys.js", "central-detail-view.js"];

    private static List<string> ExportsOf(JsModule js, string file) =>
        js.Engine.Modules.Import("./" + file).GetOwnPropertyKeys(Types.String).Select(k => k.AsString()).Order(StringComparer.Ordinal).ToList();

    private static List<string> Sorted(IEnumerable<string> names) => names.Order(StringComparer.Ordinal).ToList();

    /// <summary>Quelltext ohne Kommentare (ganze Zeilen mit // und Blöcke /* … */), wie der Quelltext-Test der Zentrale.</summary>
    private static string Code(string file)
    {
        var code = Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, file)), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        return Regex.Replace(code, @"/\*.*?\*/", "", RegexOptions.Singleline);
    }

    /// <summary>wwwroot im Quellbaum (über ClaudeCockpit.slnx oberhalb der Testausgabe), damit keine alte Kopie täuscht.</summary>
    private static string SourceWwwroot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx")))
                return Path.Combine(dir.FullName, "src", "ClaudeCockpit.App", "wwwroot");
        }
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    [Fact]
    public void Ausgelagerte_Regeln_sind_rein()
    {
        foreach (var file in NewModules)
        {
            Assert.True(File.Exists(Path.Combine(JsModule.Root, file)), $"{file} fehlt");
            var code = Code(file);
            Assert.DoesNotMatch(@"\bdocument\b|\bwindow\b|(?<![\w$.])el\(|addEventListener", code);
            Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
            Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView", code);
        }
    }

    [Fact]
    public void Neue_Module_exportieren_genau_die_Namen_des_Plans()
    {
        foreach (var (file, names) in new[] { ("central-prefs.js", PrefsNames), ("central-quota.js", QuotaNames), ("central-keys.js", KeysNames),
                                               ("central-detail-view.js", DetailViewNames) })
            Assert.Equal(Sorted(names), ExportsOf(JsModule.Load(file), file));
    }

    [Fact]
    public void Alte_Namen_bleiben_ueber_central_page_und_central_detail_erreichbar()
    {
        var js = JsModule.Load("central-page.js", "central-detail.js", "bridge.js");
        foreach (var name in new[] { "createCentralPrefs", "centralKeyAction", "quotaView", "buildDetailView" })
            Assert.Equal("function", js.Evaluate($"typeof {name}").AsString());
        // Dieselbe Exportfläche wie vor dem Auslagern: kein Name fehlt, keiner kommt dazu (samePrefs, resetText nur im neuen Modul).
        Assert.Equal(Sorted(PageNames), ExportsOf(js, "central-page.js"));
        Assert.Equal(Sorted(DetailNames), ExportsOf(js, "central-detail.js"));
        // Weitergereicht, nicht kopiert: dieselben Objekte wie im neuen Modul.
        foreach (var (file, names) in new[] { ("central-prefs.js", PrefsNames), ("central-quota.js", QuotaNames), ("central-keys.js", KeysNames),
                                               ("central-detail-view.js", DetailViewNames) })
        {
            var ns = js.Engine.Modules.Import("./" + file);
            foreach (var name in names.Where(n => PageNames.Contains(n) || DetailNames.Contains(n)))
                Assert.True(ns.Get(name).Equals(js.Get(name)), $"{name} aus {file} ist nicht derselbe Wert wie der alte Export");
        }
    }

    [Fact]
    public void Bisher_innere_Helfer_samePrefs_und_resetText() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-prefs.js", "central-quota.js").Check("""
            const a = { listMode: 'time', period: '7d', onlyActive: true };
            eq(samePrefs(a, { ...a }), true, 'gleiche Werte');
            eq(samePrefs(a, { ...a, onlyActive: false }), false, 'onlyActive verschieden');
            eq(samePrefs(normalizeCentralPrefs(null), { listMode: 'project', period: '30d', onlyActive: false }), true, 'Standard');
            const now = Date.UTC(2026, 10, 22, 9, 30);   // Sonntag, 10:30 in Berlin
            eq(resetText('2026-11-22T16:00:00Z', now), 'neu um 17:00', 'derselbe Tag');
            eq(resetText('2026-11-24T08:00:00Z', now), 'neu am Dienstag um 09:00', 'innerhalb einer Woche');
            eq(resetText('2026-12-10T08:00:00Z', now), 'neu am 10.12. um 09:00', 'später');
            eq(resetText('kein Datum', now), '', 'ungültig');
            eq(resetText('2026-11-22T16:00:00Z', NaN), '', 'ohne Uhr');
            """);

    [Fact]
    public void Stylesheets_der_Zentrale_alle_verlinkt_mit_Kopf()
    {
        var root = SourceWwwroot();
        var html = File.ReadAllText(Path.Combine(root, "central.html"));
        var links = Regex.Matches(html, """<link\b[^>]*href="([^"]+)"[^>]*>""").Select(m => m.Groups[1].Value).ToList();
        // Die Folge selbst prüft PageMarkupTests.Zentrale_mit_denselben_Sicherheitskoepfen_und_einem_Modul_im_Kopf.
        var onDisk = Directory.GetFiles(Path.Combine(root, "css"), "central*.css").Select(f => "css/" + Path.GetFileName(f));
        Assert.Equal(Sorted(onDisk), Sorted(links.Where(l => l.StartsWith("css/central", StringComparison.Ordinal))));
        foreach (var page in Directory.GetFiles(root, "*.html").Where(p => Path.GetFileName(p) != "central.html"))
            Assert.DoesNotMatch(@"css/central[\w-]*\.css", File.ReadAllText(page));
        foreach (var file in new[] { "central-side.css", "central-files.css", "central-tasks.css", "central-artifacts.css", "central-stats.css" })
        {
            var text = File.ReadAllText(Path.Combine(root, "css", file));
            Assert.StartsWith($"/*\n  {file} – ", text.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Matches(@"Stand: \d{4}-\d{2}-\d{2}", text[..text.IndexOf("*/", StringComparison.Ordinal)]);
        }
    }

    [Fact]   // Detail und Kontextmenü stehen in
             // central-artifacts-detail.js; die Exportfläche des Bereichs bleibt, bandRowOf kommt aus dem Format-Modul (keine Kopie)
    public void Bereich_Artefakte_Detail_ausgelagert_mit_fester_Exportflaeche()
    {
        var js = JsModule.Load("central-artifacts.js", "central-artifacts-detail.js", "central-artifacts-format.js");
        Assert.Equal(Sorted(["ARTIFACTS_PAGE", "REFS_SHOWN", "artifactsDayKey", "artifactsMemberKey", "createCentralArtifacts"]), ExportsOf(js, "central-artifacts.js"));
        Assert.Equal(["createArtifactsDetail"], ExportsOf(js, "central-artifacts-detail.js"));
        Assert.Contains("bandRowOf", ExportsOf(js, "central-artifacts-format.js"));
        var area = Code("central-artifacts.js");
        var detail = Code("central-artifacts-detail.js");
        // Menü und Detail nur im neuen Modul; die Regel „Zeile der Liste zu einer Kennung“ nur einmal (Format-Modul).
        Assert.DoesNotMatch(@"from\s+'\./context-menu\.js'|createContextMenu|drawArtDetail|artifactDetailView", area);
        Assert.Matches(@"from\s+'\./context-menu\.js'", detail);
        Assert.DoesNotMatch(@"function\s+bandRowOf", area + detail);
        Assert.Matches(@"import\s*\{[^}]*\bbandRowOf\b[^}]*\}\s*from\s+'\./central-artifacts-format\.js'", detail);
    }

    /// <summary>Exporte von central-stats-format.js.</summary>
    private static readonly string[] StatsFormatNames =
    [
        "STATS_TEXTS", "STATS_ICONS", "normalizeStats", "statsScope", "weightOf", "statsView", "statTokens", "statTokensSpoken", "statInt",
        "statPercent", "sessionStats",
    ];

    [Fact]   // die Regeln der Statistik sind rein (kein document, window, el(, kein dom.js), exportieren genau die
             // Namen des Plans, und der Umfang ist der der Artefakte – importiert, nicht kopiert und nicht doppelt exportiert
    public void Statistik_Regeln_rein_mit_den_Exporten_des_Plans()
    {
        const string file = "central-stats-format.js";
        Assert.True(File.Exists(Path.Combine(JsModule.Root, file)), $"{file} fehlt");
        var code = Code(file);
        // „window“ nur als Feld, nie das globale Objekt.
        Assert.DoesNotMatch(@"\bdocument\b|(?<![\w$.])window\b(?!\s*:)|(?<![\w$.])el\(|addEventListener", code);
        Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
        Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView", code);
        Assert.Matches(@"import\s*\{[^}]*\bartifactsScope\b[^}]*\}\s*from\s+'\./central-artifacts-format\.js'", code);
        Assert.DoesNotMatch(@"export\s*\{[^}]*artifactsScope|function\s+artifactsScope", code);
        // Zusammen mit dem Modul der Artefakte ladbar: kein Name doppelt (JsModule wirft sonst).
        var js = JsModule.Load(file, "central-artifacts-format.js");
        Assert.Equal(Sorted(StatsFormatNames), ExportsOf(js, file));
    }

    [Fact]   // Kennzahlen einer Sitzung rein (liest nur das Feld s.window, nie das globale window; nicht über NewModules)
    public void Statistik_Kennzahlen_der_Sitzung_rein_mit_dem_Export_des_Plans()
    {
        const string file = "central-stats-session.js";
        Assert.True(File.Exists(Path.Combine(JsModule.Root, file)), $"{file} fehlt");
        var code = Code(file);
        Assert.DoesNotMatch(@"\bdocument\b|(?<![\w$.])window\b(?!\s*:)|(?<![\w$.])el\(|addEventListener", code);
        Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
        Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView", code);
        var js = JsModule.Load(file, "central-stats-format.js");
        Assert.Equal(new List<string> { "statsSessionFigures" }, ExportsOf(js, file));
    }

    [Fact]   // Regeln und Texte der Hinweise rein, exportieren genau die Namen des Plans, Helfer der Statistik importiert
    public void Statistik_Hinweise_Regeln_rein_mit_den_Exporten_des_Plans()
    {
        const string file = "central-stats-hints-format.js";
        Assert.True(File.Exists(Path.Combine(JsModule.Root, file)), $"{file} fehlt");
        var code = Code(file);
        Assert.DoesNotMatch(@"\bdocument\b|(?<![\w$.])window\b(?!\s*:)|(?<![\w$.])el\(|addEventListener|Date\.now|setTimeout|setInterval", code);
        Assert.DoesNotMatch(@"from\s+'\./dom\.js'", code);
        Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView", code);
        Assert.Matches(@"import\s*\{[^}]*\bstatInt\b[^}]*\}\s*from\s+'\./central-stats-format\.js'", code);
        Assert.Matches(@"import\s*\{[^}]*\bfolderKey\b[^}]*\}\s*from\s+'\./central-format\.js'", code);
        var js = JsModule.Load(file);
        Assert.Equal(Sorted(["HINT_TEXTS", "HINT_LIMITS", "normalizeHints", "hintsView", "hintSentence", "hintShort", "hintFacts", "shownDate"]), ExportsOf(js, file));
    }

    [Fact]   // der Abschnitt ist ein Modul mit genau einem Export; es zeichnet nur aus den reinen Regeln und kennt keine Bridge
    public void Statistik_Hinweise_Abschnitt_genau_ein_Export()
    {
        const string file = "central-stats-hints.js";
        Assert.True(File.Exists(Path.Combine(JsModule.Root, file)), $"{file} fehlt");
        var code = Code(file);
        Assert.DoesNotMatch(@"innerHTML|outerHTML|insertAdjacentHTML|scrollIntoView|postMessage|\bbridge\b|\bhref\b", code);
        Assert.Matches(@"import\s*\{[^}]*\bhintsView\b[^}]*\}\s*from\s+'\./central-stats-hints-format\.js'", code);
        Assert.Matches(@"import\s*\{[^}]*\bkeepOrder\b[^}]*\}\s*from\s+'\./central-list\.js'", code);
        var js = JsModule.Load(file);
        Assert.Equal(new List<string> { "createStatsHints" }, ExportsOf(js, file));
        // „Hinweise“ baut nur dieses Modul: central-stats-view.js stellt den übergebenen Knoten auf.
        Assert.DoesNotMatch(@"'[^'\n]*(wb-stathint|central-stats-hints|central-stats-sec-hints)[^'\n]*'", Code("central-stats-view.js"));
    }

    /// <summary>Klassennamen (.wb-…) eines Stylesheets ohne Kommentare.</summary>
    private static HashSet<string> ClassesOf(string css) =>
        Regex.Matches(Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline), @"\.(wb-[\w-]+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    [Fact]   // Präfix wb-stat… nur im Bereich „Statistik“, nie wb-st… allein
    public void Praefix_wb_stat_nur_im_Bereich_Statistik()
    {
        var root = SourceWwwroot();
        var own = ClassesOf(File.ReadAllText(Path.Combine(root, "css", "central-stats.css")));
        Assert.Contains("wb-statarea", own);
        Assert.Contains("wb-stattab", own);
        // Jede Klasse, die central-stats.css neu einführt, trägt wb-stat…; alle übrigen sind Bausteine anderer Stile (wb-icon, wb-chip …).
        // Ein Präfix wb-st… ohne „at“ träfe die Zustände .wb-st--….
        var others = Directory.GetFiles(Path.Combine(root, "css"), "*.css").Where(f => Path.GetFileName(f) != "central-stats.css")
            .SelectMany(f => ClassesOf(File.ReadAllText(f))).ToHashSet(StringComparer.Ordinal);
        foreach (var name in own.Where(n => !others.Contains(n)))
            Assert.True(name.StartsWith("wb-stat", StringComparison.Ordinal), $"neue Klasse „{name}“ ohne Präfix wb-stat");
        Assert.DoesNotContain(others, n => n.StartsWith("wb-stat", StringComparison.Ordinal));
        // Die Module des Bereichs setzen nur Klassen mit dem Präfix oder Bausteine, die es gibt (kein Tippfehler wie „wb-sttab“).
        foreach (var file in new[] { "central-stats-view.js", "central-stats.js", "central-stats-hints.js" })
        {
            var code = Code(file);
            foreach (Match m in Regex.Matches(code, @"'(wb-[\w-]+)"))
            {
                var name = m.Groups[1].Value;
                Assert.True(own.Contains(name) || others.Contains(name), $"{file}: Klasse „{name}“ gibt es in keinem Stylesheet");
                Assert.False(name.StartsWith("wb-st", StringComparison.Ordinal) && !name.StartsWith("wb-stat", StringComparison.Ordinal), $"{file}: Klasse „{name}“ mit Präfix wb-st…");
            }
        }
    }

    [Fact]   // Präfixe wb-art… und wb-hit… nur im Bereich „Artefakte“, nie wb-a…
    public void Praefixe_wb_art_und_wb_hit_nur_im_Bereich_Artefakte()
    {
        var root = SourceWwwroot();
        var own = ClassesOf(File.ReadAllText(Path.Combine(root, "css", "central-artifacts.css")));
        Assert.Contains("wb-artarea", own);
        Assert.Contains("wb-artrow", own);
        // Jede Klasse, die central-artifacts.css neu einführt, trägt wb-art… oder wb-hit…; alle übrigen sind Bausteine anderer Stile
        // (wb-icon, wb-chip, wb-progress …). Ein Präfix wb-a… ohne „rt“ träfe .wb-actions.
        var others = Directory.GetFiles(Path.Combine(root, "css"), "*.css").Where(f => Path.GetFileName(f) != "central-artifacts.css")
            .SelectMany(f => ClassesOf(File.ReadAllText(f))).ToHashSet(StringComparer.Ordinal);
        foreach (var name in own.Where(n => !others.Contains(n)))
            Assert.True(name.StartsWith("wb-art", StringComparison.Ordinal) || name.StartsWith("wb-hit", StringComparison.Ordinal), $"neue Klasse „{name}“ ohne Präfix wb-art/wb-hit");
        Assert.DoesNotContain(others, n => n.StartsWith("wb-art", StringComparison.Ordinal) || n.StartsWith("wb-hit", StringComparison.Ordinal));
        // Die Module des Bereichs setzen nur Klassen, die es gibt oder die ihr Präfix tragen (kein Tippfehler wie „wb-atrow“).
        foreach (var file in new[] { "central-artifacts-view.js", "central-artifacts.js", "central-artifacts-detail.js" })
        {
            var code = Code(file);
            foreach (Match m in Regex.Matches(code, @"'(wb-a[\w-]*)"))
                Assert.True(m.Groups[1].Value.StartsWith("wb-art", StringComparison.Ordinal) || m.Groups[1].Value == "wb-actions",
                    $"{file}: Klasse „{m.Groups[1].Value}“ mit Präfix wb-a…");
        }
    }

    [Fact]
    public void Uebersicht_ohne_ausgeblendete_Projekte() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-detail-view.js").Check("""
            const NOW = Date.UTC(2026, 11, 22, 10, 10);
            const ALPHA = 'C:\\Projekte\\Alpha', BETA = 'D:\\Beta', GAMMA = 'E:\\Gamma';
            const row = (id, cwd) => ({ sessionId: id, source: 'past', open: 'notOpen', state: 'ended', cwd, title: id, model: null, effort: null,
              lastActivity: '2026-12-22T09:00:00Z', waitingFor: null, pid: null, context: null, backgroundId: null, endHint: null, attached: false });
            const base = { loaded: true, sessions: [row('a1', ALPHA), row('b1', BETA), row('b2', 'd:/beta/')], now: NOW, runs: [], filter: { period: 'all' },
              folders: [{ path: GAMMA, name: 'Gamma', branch: null, lastUsed: '2026-12-01T09:00:00Z', exists: true }] };
            const seen = f => {
              const v = buildDetailView('all', { ...base, ...f });
              return [v.chips.map(c => c.text), v.groups.map(g => [g.table.total, g.table.rows.map(r => r.key)]), v.empty && v.empty.title];
            };
            eq(seen({}), [['3 Projekte', '3 Sitzungen insgesamt'], [[3, ['s:a1', 's:b1', 's:b2']]], null], 'ohne Ausgeblendete');
            const hiddenKeys = new Map([['d:\\beta', BETA], ['e:\\gamma', GAMMA]]);
            eq(seen({ hiddenKeys }), [['1 Projekt', '1 Sitzung insgesamt'], [[1, ['s:a1']]], null], 'Projekte, Sitzungen und Tabellen ohne sie');
            const every = new Map([...hiddenKeys, ['c:\\projekte\\alpha', ALPHA]]);
            eq(seen({ hiddenKeys: every }), [['0 Projekte', '0 Sitzungen insgesamt'], [], null], 'nur Ausgeblendetes: nicht „Noch keine Sitzungen.“');
            const onlyActive = buildDetailView('all', { ...base, hiddenKeys: every, filter: { period: 'all', onlyActive: true } });
            eq(onlyActive.empty !== null, true, 'mit „Nur aktive“ der Satz dazu');
            const beta = buildDetailView('p:d:\\beta', { ...base, hiddenKeys });
            eq([beta.kind, beta.table.total], ['project', 2], 'die Seite des ausgeblendeten Projekts zeigt alles');
            """);

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void CheckDetailEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-detail-view.js").Check("""
            const NOW = Date.UTC(2026, 9, 21, 10, 10);
            const de = text => /[äöüÄÖÜß„“]/.test(String(text));
            const row = f => ({ sessionId: 'abc-1', source: 'past', open: 'notOpen', state: 'ended', cwd: 'C:\\Projects\\Alpha', title: 'Frame', model: null, effort: null,
              lastActivity: '2026-10-21T09:55:00Z', waitingFor: null, pid: null, context: null, backgroundId: null, endHint: null, attached: false,
              endedCockpit: false, ...f });
            const strings = value => (typeof value === 'string' ? [value] : Array.isArray(value) ? value.flatMap(strings)
              : value && typeof value === 'object' ? Object.values(value).flatMap(strings) : []);

            """ + body);

    [Fact]   // Knöpfe, Gründe, Kästen, Chips, Kennzahlen und Fakten der Detailseite ohne deutsche Zeichen
    public void Detail_englisch() => CheckDetailEn("""
        const acts = r => sessionActions(r, { canStart: true });
        const resume = acts(row({}));
        eq([resume.primary.label, resume.others.filter(o => o.act === 'reveal' || o.act === 'copy').map(o => o.label)],
          ['Resume', ['Show in Explorer', 'Copy ID']], 'Fortsetzen, Explorer, Kennung');
        const reasons = [acts(row({ source: 'terminal', open: 'elsewhere' })).primary.reason, acts(row({ open: 'gone', source: 'background' })).primary.reason,
          acts(row({ cwd: null })).primary.reason, acts(row({ source: 'background', open: 'backgroundRunning', backgroundId: null })).primary.reason];
        eq(reasons, ['Running in another program.', 'Can no longer be opened.', 'Folder unknown.', 'The ID of the background session is unknown.'], 'Gründe');
        eq([ELSEWHERE_REASON, NO_FOLDER_REASON, NO_BACKGROUND_REASON, ATTACH_HINT], ['Running in another program.', 'Folder unknown.',
          'The ID of the background session is unknown.', 'Attached – without agents and session state.'], 'Konstanten');
        const attach = acts(row({ source: 'background', open: 'backgroundRunning', backgroundId: 'a1b2' }));
        eq([attach.primary.label, attach.hint], ['Attach', 'Attached – without agents and session state.'], 'Anhängen mit Hinweis');
        eq(acts(row({ sessionId: 'pid:9', source: 'cockpit', endedCockpit: true })).primary.label, 'New session', 'Neue Sitzung');
        const front = acts(row({ source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711 }));
        eq(front.primary.label, 'Bring Cockpit to front', 'Cockpit nach vorn');
        const project = projectActions({ cwd: 'C:\\Projects\\Alpha', exists: true, sessions: [row({})] }, row({}), { canStart: true });
        eq(project.map(a => a.label), ['Resume last', 'New session', 'Show in Explorer', 'More actions'], 'Aktionen eines Projekts');
        eq(projectActions({ cwd: 'E:\\Gamma', exists: false }, null, {}).map(a => a.label), ['Hide project', 'Open folder…'], 'fehlender Ordner');
        const callouts = [sessionCallout(row({ open: 'gone', source: 'background', backgroundId: 'bg1' })), sessionCallout(row({ cwd: null })),
          sessionCallout(row({ attached: true, source: 'background', open: 'backgroundRunning' })),
          sessionCallout(row({ source: 'terminal', open: 'elsewhere', state: 'waiting' })), sessionCallout(row({ source: 'background', open: 'backgroundRunning' })),
          sessionCallout(row({ source: 'cockpit', state: 'ended', endedCockpit: true })), sessionCallout(row({ state: 'waiting', waitingFor: 'permission', open: 'inCockpit', source: 'cockpit' })),
          sessionCallout(row({ state: 'waiting', waitingFor: 'question', open: 'inCockpit', source: 'cockpit' })),
          projectCallout({ exists: false }, null), projectCallout({ exists: true }, row({ endHint: 'no-conversation' }))];
        eq(callouts.map(c => c.title), ['Can no longer be opened', 'Folder unknown', 'Attached – without agents and session state', 'Running in another program',
          'Background session', 'Claude has ended in this Cockpit', 'Waiting for your approval', 'Claude has a question', 'Folder not found', 'No conversation to resume'], 'Kästen');
        eq(callouts[0].text.includes('"claude rm bg1"'), true, 'claude rm mit Kennung');
        eq(callouts[3].text.includes('is waiting for you there'), true, 'wartet dort');
        eq(strings([resume, attach, front, project, callouts, NO_FOLDER_TEXT]).filter(de), [], 'kein deutsches Zeichen');
        const chips = sessionChips(row({ source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711 }), NOW).map(c => c.text);
        eq(chips, ['Idle since 11:55 AM', 'In Cockpit'], 'Chips');
        const figures = sessionFigures(row({ source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711, model: 'opus', effort: 'high',
          context: { used: 62000, size: 200000, percent: 31 } }));
        eq(figures.map(f => [f.label, f.value, f.sub]).slice(0, 3), [['Model', 'opus', 'from the status line'], ['Effort', 'high', 'current'],
          ['Context', '31%', '62k of 200k']], 'Kennzahlen');
        const ultra = sessionFigures(row({ source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 4711, model: 'opus', effort: 'xhigh', ultracode: true }));
        eq([ultra[1].label, ultra[1].value, ultra[1].sub], ['Effort', 'xhigh', 'Ultracode on'], 'Ultracode');
        const facts = sessionFacts(row({ source: 'terminal', open: 'elsewhere' }), { now: NOW });
        eq(facts.map(f => f.label), ['Folder', 'Branch', 'Last active', 'ID', 'Source'], 'Fakten');
        eq(facts[4].value, 'another program', 'Quelle');
        eq(emptyView({ shown: 0, total: 0, project: true }).title, 'No session in this folder yet. "New session" starts the first one.', 'leeres Projekt');
        const menu = rowMenuItems({ kind: 'project', project: { cwd: 'C:\\Projects\\Alpha', exists: true, sessions: [] } }, {});
        eq(menu.items.filter(i => i.id).map(i => [i.label, i.hint]).slice(-1), [['Hide project', 'Del']], 'Menü: Hinweis Del');
        eq(strings([chips, figures, facts, menu.items]).filter(de), [], 'kein deutsches Zeichen in Chips, Kennzahlen, Fakten und Menü');
        const all = buildDetailView('all', { loaded: true, sessions: [row({ source: 'cockpit', open: 'inCockpit', state: 'waiting', pid: 4711, waitingFor: 'permission' })],
          folders: [], now: NOW, runs: [], filter: { period: 'all' } });
        eq([all.title, all.chips.map(c => c.text), all.groups.map(g => g.title), all.actions[0].label],
          ['All projects', ['1 project', '1 session in total'], ['Waiting for you'], 'Open folder…'], 'Alle Projekte, Zeitraum aus centralTalks');
        eq(strings(all).filter(de), [], 'kein deutsches Zeichen in „Alle Projekte“');
        """);

    [Fact]   // Die Fakten der Seite aus dem Archiv hängen am key, nicht am Wortlaut ihrer Beschriftung
    public void Fakten_der_Detailansicht_nach_key_unter_Englisch() => CheckDetailEn("""
        const hit = { sessionId: 's1', title: 'Frame', cwd: 'C:\\Projects\\Alpha', newest: '2026-10-21T09:55:00Z', events: 2, agentEvents: 0, agentNames: [],
          agentCount: 0, spots: [] };
        const view = buildDetailView('s:s1', { loaded: true, sessions: [], folders: [], runs: [], now: NOW, filter: { fullText: true },
          talk: { hit, query: 'Frame' } });
        eq(view.archive, true, 'Seite aus dem Archiv');
        eq(view.facts.map(f => f.key), ['folder', 'id', 'source'], 'Fakten folder, id, source bleiben unter en');
        eq(view.facts.map(f => f.label), ['Folder', 'ID', 'Source'], 'Beschriftungen englisch');
        eq(view.facts[2].value, 'Agent archive', 'die Quelle ist englisch (P9)');
        eq(view.chips.map(c => c.text).includes('from the archive'), true, 'Chip aus dem Archiv');
        eq(strings(view).filter(de), [], 'kein deutsches Zeichen');
        """);
}
