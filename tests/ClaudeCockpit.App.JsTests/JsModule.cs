// JsModule.cs – lädt ES-Module aus wwwroot/js in eine Jint-Engine und ruft ihre Exporte auf
// Zweck: gemeinsamer Lader aller Jint-Tests (Muster aus referenz/2026-10-20-stufe1-vorklaerungen.md, Abschnitt 1).
//        Jede Instanz hat ihre eigene Engine; Tests teilen also keinen Zustand und dürfen parallel laufen.
//        Die Exporte der geladenen Module stehen zusätzlich als globale Namen bereit, damit Skript-Stücke
//        (Evaluate, Check) sie wie nach einem „import“ benutzen können.
// Stand: 2026-12-14
using System.Text.Json;
using Jint;
using Jint.Native;
using Jint.Runtime;

namespace ClaudeCockpit.App.JsTests;

internal sealed class JsModule
{
    /// <summary>Ordner mit den kopierten Modulen: &lt;Testausgabe&gt;\wwwroot\js.</summary>
    public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "wwwroot", "js");

    private readonly Dictionary<string, JsValue> _exports = new(StringComparer.Ordinal);

    private JsModule(Engine engine) => Engine = engine;

    public Engine Engine { get; }

    /// <summary>
    /// Lädt die Module (Dateinamen relativ zu wwwroot/js, z. B. „win32-input.js“) in eine neue Engine und legt
    /// alle Exporte als globale Namen an. Exportieren zwei Module denselben Namen, ist das ein Fehler des Tests.
    /// </summary>
    public static JsModule Load(params string[] files) => Create(null, null, files);

    /// <summary>Wie <see cref="Load(string[])"/>, aber mit <c>globalThis.location = { search: query }</c> vor dem ersten Import (Sprache und Formatprofil der Seite).</summary>
    public static JsModule LoadWithQuery(string query, params string[] files)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Create(null, query, files);
    }

    /// <summary>Wie <see cref="LoadWithQuery(string, string[])"/> mit Zeitzone der Engine.</summary>
    public static JsModule LoadWithQuery(string query, TimeZoneInfo zone, params string[] files)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(zone);
        return Create(zone, query, files);
    }

    /// <summary>
    /// Wie <see cref="Load(string[])"/>, aber die Engine rechnet die Ortszeit in <paramref name="zone"/> (Options.TimeZone):
    /// Tests um die Zeitumstellung, unabhängig von der Zeitzone des Rechners.
    /// </summary>
    public static JsModule Load(TimeZoneInfo zone, params string[] files)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return Create(zone, null, files);
    }

    private static JsModule Create(TimeZoneInfo? zone, string? query, string[] files)
    {
        ArgumentOutOfRangeException.ThrowIfZero(files.Length);
        // 180 s: Die Grenze schützt nur vor Endlosschleifen in Tests, sie misst keine Leistung;
        // viele schwere Jint-Tests laufen parallel und werden dadurch einzeln langsamer. Gemessen 2026-12-14
        // (24 logische Kerne, ≈ 15 Tests gleichzeitig): CentralStatsHintsTests.Seite_Nachricht_ohne_Nebenwirkung
        // allein 10,3 s, im vollen Lauf über 60 s (Abbruch an der alten Grenze); andere Tests 4- bis 6-mal langsamer.
        var engine = new Engine(o =>
        {
            o.EnableModules(Root).TimeoutInterval(TimeSpan.FromSeconds(180));
            if (zone is not null) o.TimeZone = zone;
        });
        var module = new JsModule(engine);
        if (query is not null) engine.Execute("globalThis.location = { search: " + JsonSerializer.Serialize(query) + " };");
        foreach (var file in files)
        {
            var ns = engine.Modules.Import("./" + file);
            foreach (var key in ns.GetOwnPropertyKeys(Types.String))
            {
                var name = key.AsString();
                if (!module._exports.TryAdd(name, ns.Get(name)))
                    throw new InvalidOperationException($"Export „{name}“ kommt in mehreren Modulen vor ({string.Join(", ", files)}).");
                engine.SetValue(name, module._exports[name]);
            }
        }
        return module;
    }

    /// <summary>Wert eines Exports (Funktion, Konstante, Objekt).</summary>
    public JsValue Get(string export) =>
        _exports.TryGetValue(export, out var value)
            ? value
            : throw new KeyNotFoundException($"Export „{export}“ fehlt.");

    /// <summary>Ruft eine exportierte Funktion auf. C#-Werte wandelt Jint um; JsValue bleibt, wie es ist.</summary>
    public JsValue Invoke(string export, params object?[] args) => Engine.Invoke(Get(export), args);

    /// <summary>Wertet ein Skript-Stück aus (Ergebnis = Wert der letzten Anweisung).</summary>
    public JsValue Evaluate(string script) => Engine.Evaluate(script);

    private static readonly string StripJson = "[" + string.Join(",", SymbolText.Strip) + "]";

    /// <summary>
    /// Führt einen JS-Testkörper aus, der Prüfungen mit eq(actual, expected, name) macht (Vergleich über
    /// JSON.stringify, wie in der Task-9-Vorlage). Der Test scheitert, wenn eine Prüfung rot ist, der Körper wirft
    /// oder gar keine Prüfung lief.
    /// </summary>
    public void Check(string body)
    {
        var json = Engine.Evaluate(
            "(() => {\n" +
            "  const __failures = [];\n" +
            "  let __checks = 0;\n" +
            "  const __strip = new Set(" + StripJson + ");\n" +
            "  function plainWords(s) {\n" +
            "    return Array.from(String(s)).filter(c => { const p = c.codePointAt(0); return !__strip.has(p) && !(p >= 0xE000 && p <= 0xF8FF); }).join(\"\").split(/\\s+/).filter(Boolean).join(\" \");\n" +
            "  }\n" +
            "  function eq(actual, expected, name) {\n" +
            "    __checks++;\n" +
            "    const a = JSON.stringify(actual);\n" +
            "    const e = JSON.stringify(expected);\n" +
            "    if (a !== e) __failures.push(`${name}: erwartet ${e}, erhalten ${a}`);\n" +
            "  }\n" +
            body + "\n" +
            "  ;return JSON.stringify({ checks: __checks, failures: __failures });\n" +
            "})()").AsString();

        using var doc = JsonDocument.Parse(json);
        var checks = doc.RootElement.GetProperty("checks").GetInt32();
        var failures = doc.RootElement.GetProperty("failures").EnumerateArray().Select(f => f.GetString()).ToList();
        Assert.True(checks > 0, "Der Testkörper hat keine Prüfung ausgeführt.");
        if (failures.Count > 0)
            Assert.Fail($"{failures.Count} von {checks} Prüfungen rot:\n" + string.Join("\n", failures));
    }
}
