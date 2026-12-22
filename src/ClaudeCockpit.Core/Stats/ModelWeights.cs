// ModelWeights.cs – Gewichte der Token-Arten je Modell nach Anthropics Preisliste
// Zweck: Eingebaute Tabelle der Sätze je Million Token (Eingabe, Cache schreiben 5 min und 1 h, Cache lesen, Ausgabe), mit der die
//        Seite rohe Token gewichtet. Das ist die Verhältnisrechnung der API-Preise; dass die Abo-Limits ihnen folgen, ist
//        eine Annahme (Recherche 2026-11-24-zentrale-7d-verbrauch.md, Punkt 3).
//        Quelle: https://platform.claude.com/docs/en/about-claude/pricing, abgerufen 2026-12-22 (alle Modelle samt älteren;
//        Cache schreiben 1,25-fach bzw. 2-fach, Cache lesen 0,1-fach, bei Opus und Sonnet 5.5/5.6 0,05-fach, bei Fable und
//        Mythos 5.1/5.2 0,025-fach; Haiku 5.5 ab 100 000 Token Prompt mit höheren Sätzen). Feste Kopie der Zahlen als Gegenprobe:
//        tests\ClaudeCockpit.Core.Tests\Daten\modell-gewichte-2026-12-22.txt. Wirft nie; kennt `Find` eine Kennung nicht, bleibt
//        das Gewicht unbekannt (null) statt geraten.
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Stats;

/// <summary>Sätze je Million Token: neu eingegeben, Cache schreiben (5 min, 1 h), Cache lesen, Ausgabe.</summary>
public sealed record WeightRates(decimal In, decimal W5, decimal W1h, decimal Read, decimal Out);

/// <summary>Ein Modell der Tabelle. <c>Long</c> gilt für Antworten, deren Prompt über <see cref="ModelWeights.LongPromptTokens"/> liegt.</summary>
public sealed record ModelWeight(string Prefix, string Name, WeightRates Rates, WeightRates? Long);

public static class ModelWeights
{
    public const string Date = "2026-12-22";
    public const long LongPromptTokens = 100_000;

    public static IReadOnlyList<ModelWeight> All { get; } = Build();

    /// <summary>Das Modell mit dem längsten passenden Präfix der Kennung (auch mit Datum oder Zusatz wie <c>[1m]</c>), sonst null.
    /// Nach dem Präfix darf nur Ende, ein Zusatz in Klammern oder ein Datum (acht Ziffern) folgen: eine spätere Fassung
    /// wie <c>claude-opus-4-9</c> bekommt nicht die Sätze von „Opus 4“.</summary>
    public static ModelWeight? Find(string modelId)
    {
        if (string.IsNullOrEmpty(modelId)) return null;
        ModelWeight? best = null;
        foreach (var w in All)
        {
            if (!modelId.StartsWith(w.Prefix, StringComparison.Ordinal)) continue;
            if (!EndsAtBoundary(modelId.AsSpan(w.Prefix.Length))) continue;
            if (best is null || w.Prefix.Length > best.Prefix.Length) best = w;
        }
        return best;
    }

    private static bool EndsAtBoundary(ReadOnlySpan<char> rest)
    {
        if (rest.IsEmpty || rest[0] == '[' || rest[0] == '@' || rest[0] == ':') return true;
        if (rest[0] != '-') return false;
        rest = rest[1..];
        if (rest.Length < 8) return false;
        for (var i = 0; i < 8; i++) if (!char.IsAsciiDigit(rest[i])) return false;
        return rest.Length == 8 || !char.IsAsciiDigit(rest[8]);
    }

    private static WeightRates R(decimal inp, decimal w5, decimal w1h, decimal read, decimal outp) => new(inp, w5, w1h, read, outp);

    private static ModelWeight M(string prefix, string name, decimal inp, decimal read, decimal outp)
        => new(prefix, name, R(inp, inp * 1.25m, inp * 2m, read, outp), null);

    private static IReadOnlyList<ModelWeight> Build() =>
    [
        M("claude-fable-5-2", "Fable 5.2", 8m, 0.20m, 40m),
        M("claude-mythos-5-2", "Mythos 5.2", 8m, 0.20m, 40m),
        M("claude-fable-5-1", "Fable 5.1", 10m, 0.25m, 50m),
        M("claude-mythos-5-1", "Mythos 5.1", 10m, 0.25m, 50m),
        M("claude-fable-5", "Fable 5", 10m, 1m, 50m),
        M("claude-mythos-5", "Mythos 5", 10m, 1m, 50m),
        M("claude-opus-5-6", "Opus 5.6", 4m, 0.20m, 20m),
        M("claude-opus-5-5", "Opus 5.5", 4m, 0.20m, 20m),
        M("claude-opus-5", "Opus 5", 5m, 0.50m, 25m),
        M("claude-opus-4-8", "Opus 4.8", 5m, 0.50m, 25m),
        M("claude-opus-4-7", "Opus 4.7", 5m, 0.50m, 25m),
        M("claude-opus-4-6", "Opus 4.6", 5m, 0.50m, 25m),
        M("claude-opus-4-5", "Opus 4.5", 5m, 0.50m, 25m),
        M("claude-opus-4-1", "Opus 4.1", 15m, 1.50m, 75m),
        M("claude-opus-4", "Opus 4", 15m, 1.50m, 75m),
        M("claude-sonnet-5-6", "Sonnet 5.6", 2m, 0.10m, 10m),
        M("claude-sonnet-5-5", "Sonnet 5.5", 2m, 0.10m, 10m),
        M("claude-sonnet-5", "Sonnet 5", 2m, 0.20m, 10m),
        M("claude-sonnet-4-6", "Sonnet 4.6", 3m, 0.30m, 15m),
        M("claude-sonnet-4-5", "Sonnet 4.5", 3m, 0.30m, 15m),
        M("claude-sonnet-4", "Sonnet 4", 3m, 0.30m, 15m),
        new("claude-haiku-5-5", "Haiku 5.5", R(0.10m, 0.125m, 0.20m, 0.01m, 0.50m), R(0.50m, 0.625m, 1m, 0.05m, 2.50m)),
        M("claude-haiku-4-5", "Haiku 4.5", 1m, 0.10m, 5m),
    ];
}
