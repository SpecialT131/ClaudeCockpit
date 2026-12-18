// IconsTests.cs – Tests der Symboltabelle ICONS und der Hilfe icon() in js/icons.js
// Zweck: Die eine Tabelle der Symbole des Cockpits (Entwurf Gestaltung Cockpit, 4.3) hält genau die Liste des Entwurfs,
//        liegt im privaten Bereich der Symbolschrift, stimmt mit den Tabellen der Zentrale überein und die Zeichen der Symbolschrift stehen nur als Escape-Folgen und nur in
//        icons.js und den Modulen mit eigener Tabelle.
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using Jint;

namespace ClaudeCockpit.App.JsTests;

public sealed class IconsTests
{
    private static readonly string[] CentralTables =
        ["CENTRAL_ICONS", "SIDE_ICONS", "FILES_ICONS", "DETAIL_ICONS", "ARTIFACT_ICONS", "STATS_ICONS", "TALK_ICONS", "TASK_ICONS"];

    private const string FakeDocument = """
        globalThis.document = { createElement: tag => {
          const attrs = {};
          return { tagName: tag, className: '', textContent: '',
            setAttribute(k, v) { attrs[k] = String(v); }, getAttribute(k) { return k in attrs ? attrs[k] : null; } };
        } };
        """;

    [Fact]
    public void ICONS_genau_die_Tabelle_des_Entwurfs() =>
        JsModule.Load("icons.js").Check("""
            const expected = {
              running: '', waiting: '', idle: '', done: '', error: '', ended: '',
              unknown: '', check: '', pending: '', warn: '', info: '', mic: '',
              record: '', chevronDown: '', chevronRight: '', chevronLeft: '', chevronUp: '',
              search: '', sidebar: '', tasks: '', archive: '', agentWindow: '',
              central: '', release: '', reframe: '', settings: '', terminal: '',
              markdown: '', text: '', program: '', usage: '', close: '', agents: '',
              folder: '', message: '', artifact: '', team: '', background: '',
              back: '', history: '', changed: '', copy: '', play: '', more: '',
              refresh: '', external: '', prompt: '', tool: '', send: '', reply: '',
              forward: '', mail: '', workflow: '', flag: '', lock: '', attach: '',
              sent: '',
              added: '', deleted: '', renamed: '', typechange: '',
              artifactDoc: '', read: '', linked: ''
            };
            // UX Teil 4, Task 2 (R0-5): sechs Namen für die Nebenfenster, als Escape-Folgen.
            Object.assign(expected, {
              pause: '', budget: '', calendar: '', unlock: '', explorer: '', editor: ''
            });
            // Statistik-Hinweise, Task 8: „all“ (Gruppe „Alle Projekte“), derselbe Wert wie in STATS_ICONS und ARTIFACT_ICONS.
            Object.assign(expected, { all: '' });
            // Erste Anleitung, Task 4: lightbulb (Hinweis-Blase, Anleitung), E82F als Escape-Folge.
            Object.assign(expected, { lightbulb: '' });
            // Unendlich-Sitzung Teil 1, Task 10: sessionSwitch (Knopf des Sitzungswechsels), E8EE als Escape-Folge.
            Object.assign(expected, { sessionSwitch: '\uE8EE' });
            // Update-Funktion Teil 2, Task 9: update (Knopf und Menü der Update-Funktion), E74A als Escape-Folge.
            Object.assign(expected, { update: '\uE74A' });
            eq(Object.keys(expected).length, 74, 'Liste hat 74 Namen');
            eq(Object.keys(ICONS).sort(), Object.keys(expected).sort(), 'Namen');
            for (const k of Object.keys(expected)) eq(ICONS[k] === expected[k], true, 'Codepunkt ' + k);
            """);

    [Fact]
    public void ICONS_eingefroren_und_im_privaten_Bereich() =>
        JsModule.Load("icons.js").Check("""
            eq(Object.isFrozen(ICONS), true, 'eingefroren');
            for (const [k, v] of Object.entries(ICONS)) {
              eq([v.length, v.charCodeAt(0) >= 0xE000 && v.charCodeAt(0) <= 0xF8FF], [1, true], 'privater Bereich ' + k);
            }
            """);

    [Fact]
    public void icon_baut_einen_aria_hidden_Span() =>
        JsModule.Load("icons.js").Check(FakeDocument + """

            const s = icon('running');
            eq([s.tagName, s.className, s.getAttribute('aria-hidden'), s.textContent === ICONS.running],
               ['span', 'wb-icon', 'true', true], 'Grundform');
            eq(icon('running', { size: 'small' }).className, 'wb-icon wb-icon--small', 'small');
            eq(icon('running', { size: 'head' }).className, 'wb-icon wb-icon--head', 'head');
            eq(icon('running', { size: 'large' }).className, 'wb-icon wb-icon--large', 'large');
            eq(icon('running', { spin: true }).className.split(' ').includes('wb-icon--spin'), true, 'spin');
            const msg = fn => { try { fn(); return null; } catch (e) { return String(e.message); } };
            eq(msg(() => icon('done', { spin: true })), 'Nur „running“ dreht sich', 'spin nur running');
            eq(msg(() => icon('gibtsnicht')), 'Unbekanntes Symbol: gibtsnicht', 'unbekannt');
            eq(msg(() => icon('done', { size: 'riesig' })) !== null, true, 'Größe unbekannt');
            """);

    [Fact]
    public void icon_ohne_document_null() =>
        JsModule.Load("icons.js").Check("""
            eq(typeof document === 'undefined' || typeof document.createElement !== 'function', true, 'kein DOM');
            eq(icon('running'), null, 'null ohne document');
            globalThis.document = {};
            eq(icon('running'), null, 'null ohne createElement');
            """);

    [Fact]
    public void Gleiche_Namen_wie_die_Tabellen_der_Zentrale()
    {
        (string File, string Table)[] sources =
        [
            ("central-format.js", "CENTRAL_ICONS"), ("central-side.js", "SIDE_ICONS"), ("central-files-format.js", "FILES_ICONS"),
            ("central-detail-view.js", "DETAIL_ICONS"), ("central-artifacts-format.js", "ARTIFACT_ICONS"),
            ("central-stats-format.js", "STATS_ICONS"), ("central-talks-format.js", "TALK_ICONS"),
            ("central-tasks-format.js", "TASK_ICONS"),
        ];
        Assert.Equal(CentralTables, sources.Select(s => s.Table));
        static Dictionary<string, string> Read(string file, string table) =>
            System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
                JsModule.Load(file).Evaluate($"JSON.stringify({table})").AsString())!;
        var icons = Read("icons.js", "ICONS");
        var common = 0;
        foreach (var (file, table) in sources)
            foreach (var (key, value) in Read(file, table))
            {
                if (!icons.TryGetValue(key, out var mine)) continue;
                common++;
                if (table == "ARTIFACT_ICONS" && key == "unknown") continue;
                Assert.True(value == mine, $"{table}.{key}: Zentrale {Hex(value)}, ICONS {Hex(mine)}");
            }
        Assert.True(common > 0, "keine gemeinsamen Namen");
    }

    private static string Hex(string s) => string.Join(" ", s.Select(c => $"U+{(int)c:X4}"));

    [Fact]
    public void Symbolschrift_nur_als_Escape_und_nur_in_den_Tabellen()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        string[] allowed =
        [
            "icons.js", "artifact-view-policy.js", "central-artifacts-detail.js", "central-artifacts-format.js",
            "central-detail-view.js", "central-files-format.js", "central-files.js", "central-format.js", "central-page.js",
            "central-side.js", "central-start.js", "central-stats-format.js", "central-talks-format.js",
            "central-tasks-format.js", "central-tasks-view.js", "central-tasks.js",
        ];
        var raw = new Regex("[-]");
        var escape = new Regex(@"\\u(E[0-9A-Fa-f]{3}|F[0-8][0-9A-Fa-f]{2})");
        var scanned = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".js") || f.EndsWith(".css") || f.EndsWith(".html")))
        {
            scanned++;
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            Assert.False(raw.IsMatch(text), $"{name}: Zeichen der Symbolschrift im Quelltext, nur als Escape-Folge");
            var inJs = file.StartsWith(Path.Combine(root, "js") + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            if (inJs && escape.IsMatch(text))
                Assert.True(allowed.Contains(name), $"{name}: Escape-Folge der Symbolschrift außerhalb der Tabellen");
        }
        Assert.True(scanned > 20, "zu wenige Dateien gesehen");
    }
}
