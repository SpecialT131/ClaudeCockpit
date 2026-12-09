// TextModuleShape.cs – C#-Hilfe der Textmodul-Tests: Gestalt eines Textobjekts und Vergleich zweier Sprachen
// Zweck: Beschreibt ein Textobjekt (texts/‹bereich›.de.js|.en.js) als Liste „Pfad → Art“,
//        wobei die Art bei Text die Platzhalter {…} und bei Funktionen die Namen des Objektparameters enthält; Diff nennt
//        Abweichungen zwischen zwei Gestalten. Grenze: Ein Parameter, den eine Funktion nur in einem Zweig liest, fehlt in der Gestalt.
// Stand: 2026-12-08
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;
using Jint.Runtime;

namespace ClaudeCockpit.App.JsTests;

internal static partial class TextModuleShape
{
    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();

    private const string Probe = "(f => { const names = new Set(); try { f(new Proxy({}, { get(t, k) { if (typeof k === 'string') names.add(k); return 1; } })); } catch (e) { } return Array.from(names).sort().join(','); })";

    /// <summary>Pfad (mit Punkten) → Art: „text{a,b}“ für Zeichenketten, „fn(a,b)“ für Funktionen, „?Typ“ sonst.</summary>
    public static SortedDictionary<string, string> Describe(Engine engine, JsValue root)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Walk(engine, root, "", result);
        return result;
    }

    private static void Walk(Engine engine, JsValue value, string path, SortedDictionary<string, string> result)
    {
        if (value.IsString())
        {
            var names = Placeholder().Matches(value.AsString()).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal);
            result[path] = "text{" + string.Join(",", names) + "}";
        }
        else if (value is Jint.Native.Function.Function)
        {
            // Jint liefert keinen Quelltext (toString = native code): die Parameternamen entstehen durch Aufruf mit einem Proxy, der
            // die gelesenen Schlüssel merkt (Destrukturierung liest jeden Namen).
            var names = engine.Invoke(engine.Evaluate(Probe), value).AsString();
            result[path] = "fn(" + names + ")";
        }
        else if (value.IsNull())
        {
            result[path] = "text{}";   // null (z. B. thousands in en = Profil der Region) gilt wie ein Text ohne Platzhalter
        }
        else if (value.IsObject())
        {
            foreach (var key in value.AsObject().GetOwnPropertyKeys(Types.String))
            {
                var name = key.AsString();
                Walk(engine, value.AsObject().Get(name), path.Length == 0 ? name : path + "." + name, result);
            }
        }
        else
        {
            result[path] = "?" + value.Type;
        }
    }

    /// <summary>Abweichungen zwischen zwei Gestalten (leer = gleich).</summary>
    public static List<string> Diff(IReadOnlyDictionary<string, string> de, IReadOnlyDictionary<string, string> en)
    {
        var problems = new List<string>();
        foreach (var (path, kind) in de)
        {
            if (!en.TryGetValue(path, out var other)) problems.Add($"{path}: fehlt in en");
            else if (other != kind) problems.Add($"{path}: de {kind}, en {other}");
        }
        foreach (var path in en.Keys.Where(p => !de.ContainsKey(p))) problems.Add($"{path}: fehlt in de");
        return problems;
    }
}
