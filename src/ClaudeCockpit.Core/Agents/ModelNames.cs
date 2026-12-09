// ModelNames.cs – Anzeigenamen der Modelle für Kachel, Detailansicht und Statusleiste
// Stand: 2026-11-10
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Agents;

public static partial class ModelNames
{
    /// <summary>Kennung einer künstlichen Antwort von Claude (beginnt mit „&lt;“, etwa „&lt;synthetic&gt;“): kein Modell, keine
    /// Nutzung. null und leer → false.</summary>
    public static bool IsSynthetic(string? modelId) => modelId is ['<', ..];

    private static readonly string[] Aliases = ["opus", "sonnet", "haiku", "fable"];

    /// <summary>
    /// Anzeigename einer Modellkennung:
    /// <list type="number">
    /// <item><c>null</c>, leer oder nur Leerraum → <c>null</c>.</item>
    /// <item>Ein abschließender Klammerteil (<c>[1m]</c>) wird abgetrennt und am Ende mit Leerzeichen wieder angehängt.</item>
    /// <item>Alias (<c>opus</c>, <c>sonnet</c>, <c>haiku</c>, <c>fable</c>, ohne Beachtung der Schreibweise) → Familienname
    /// mit großem Anfangsbuchstaben („Opus“).</item>
    /// <item><c>claude-&lt;familie&gt;-&lt;major&gt;[-&lt;minor&gt;][-…]</c> → „&lt;Familie&gt; &lt;major&gt;[.&lt;minor&gt;]“; ein Teil mit
    /// mehr als zwei Ziffern ist keine Unterversion; ein Datum aus 8 Ziffern (<c>-20250514</c> oder <c>@20250514</c>) entfällt.
    /// Andere Reste (<c>-latest</c>, <c>x</c>) gehören zu keiner bekannten Form.</item>
    /// <item>Sonst die Eingabe unverändert (einschließlich Klammerteil), z. B. <c>claude-3-5-sonnet-20241022</c>.</item>
    /// </list>
    /// </summary>
    public static string? Display(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return null;

        var suffix = SuffixPattern().Match(modelId);
        var core = suffix.Success ? modelId[..suffix.Index] : modelId;
        var tail = suffix.Success ? " " + suffix.Value : string.Empty;

        foreach (var alias in Aliases)
        {
            if (string.Equals(core, alias, StringComparison.OrdinalIgnoreCase)) return Capitalize(alias) + tail;
        }

        var m = IdPattern().Match(core);
        if (!m.Success) return modelId;
        var version = m.Groups[3].Success ? $"{m.Groups[2].Value}.{m.Groups[3].Value}" : m.Groups[2].Value;
        return $"{Capitalize(m.Groups[1].Value)} {version}{tail}";
    }

    private static string Capitalize(string family) => char.ToUpperInvariant(family[0]) + family[1..];

    // [0-9] statt \d: \d träfe auch andere Unicode-Ziffern. \z statt $: $ ließe ein abschließendes „\n“ zu.
    // Rückverfolgung: Bei „claude-sonnet-4-20250514“ scheitert die Unterversion „20“ am Rest, der Teil
    // „-20250514“ ist dann das Datum (→ „Sonnet 4“); Datum = 8 Ziffern nach „-“ oder „@“ (Vertex: „@20251001“).
    // Jede andere Form bleibt roh.
    [GeneratedRegex(@"^claude-([a-z]+)-([0-9]{1,2})(?:-([0-9]{1,2}))?(?:[-@][0-9]{8})?\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\[[^\[\]]*\]\z")]
    private static partial Regex SuffixPattern();
}
