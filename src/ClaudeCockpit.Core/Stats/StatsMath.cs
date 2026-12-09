// StatsMath.cs – Rechenregeln der Statistik für Claude (MCP), gleich denen des Bereichs „Statistik“ der Zentrale
// Zweck: Gewicht je Antwort, Anteile, „Aus dem Cache“, Grundlast, ≈ Token, Eintrag des Modellkatalogs und die Reihenfolge der
//        Ranglisten – jede Regel wie in central-stats-format.js (Kopf „Rechenregeln“ und Code), damit der Server dieselben Zahlen
//        nennt wie die Seite. Rein; StatsQuery rechnet damit.
// Stand: 2026-12-07
namespace ClaudeCockpit.Core.Stats;

public static class StatsMath
{
    /// <summary>Gewichteter Verbrauch einer Antwort (oder einer Summe von Antworten desselben Modells und derselben Stufe) oder
    /// null, wenn <see cref="ModelWeights"/> das Modell nicht kennt. Einheit wie die Seite: Satz je Mio. Token × Token ÷ 1e6.</summary>
    public static decimal? Weight(long input, long w5, long w1h, long read, long @out, string model, int tier)
    {
        if (string.IsNullOrEmpty(model) || ModelWeights.Find(model) is not { } weight) return null;
        return WeightWith(Rates(weight, tier), input, w5, w1h, read, @out);
    }

    internal static WeightRates Rates(ModelWeight weight, int tier) => tier == 1 && weight.Long is { } l ? l : weight.Rates;

    internal static decimal WeightWith(WeightRates r, long input, long w5, long w1h, long read, long @out) =>
        (input * r.In + w5 * r.W5 + w1h * r.W1h + read * r.Read + @out * r.Out) / 1_000_000m;

    /// <summary>„Aus dem Cache“ in Prozent: Cache lesen ÷ (neue Eingabe + Cache schreiben + Cache lesen); ohne Eingelesenes null.</summary>
    public static decimal? Cache(StatsTokens t)
    {
        ArgumentNullException.ThrowIfNull(t);
        decimal read = t.Read;
        var whole = t.Input + (decimal)t.Write + read;
        return whole > 0 ? read * 100m / whole : null;
    }

    /// <summary>Anteil in Prozent; bei <paramref name="whole"/> ≤ 0 genau 0 (wie shareOf der Seite).</summary>
    public static decimal Share(decimal part, decimal whole) => whole > 0 ? part * 100m / whole : 0m;

    /// <summary>Anteil der Grundlast am Eingelesenen einer Sitzung in Prozent: Grundlast × Anfragen × 100 ÷ Summe des Kontexts,
    /// höchstens 100; null ohne Grundlast, ohne Anfragen oder ohne Kontext.</summary>
    public static decimal? BaselineShare(long? baseline, long requests, long ctxSum)
    {
        if (baseline is not { } b || b < 0 || requests <= 0 || ctxSum <= 0) return null;
        return Math.Min(100m, (decimal)b * requests * 100m / ctxSum);
    }

    /// <summary>≈ Token aus Zeichen: Zeichen ÷ 4, ganzzahlig, vom Nullpunkt weg gerundet (wie StatsStore.Overview).</summary>
    public static long Estimate(long chars) => StatsStore.Estimate(chars);

    /// <summary>Eintrag des Katalogs zu einer Kennung wie catalogOf der Seite, sonst null.</summary>
    public static StatsModelInfo? CatalogOf(string? id, IReadOnlyList<StatsModelInfo> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (string.IsNullOrEmpty(id)) return null;
        StatsModelInfo? best = null;
        foreach (var m in catalog)
        {
            if (m is null || string.IsNullOrEmpty(m.Id)) continue;
            if (m.Id == id) return m;
            if (id.StartsWith(m.Id, StringComparison.Ordinal) && Boundary(id.AsSpan(m.Id.Length)) && (best is null || m.Id.Length > best.Id.Length))
                best = m;
        }
        if (best is not null) return best;
        foreach (var m in catalog)
        {
            if (m is null || string.IsNullOrEmpty(m.Id)) continue;
            if (m.Id.StartsWith(id, StringComparison.Ordinal) && IsDateSuffix(m.Id.AsSpan(id.Length))) return m;
        }
        return null;
    }

    /// <summary>Fenster eines Katalogeintrags; ≤ 0 gilt als unbekannt (normalizeCatalog der Seite).</summary>
    public static long? WindowOf(StatsModelInfo? model) => model?.Window is > 0 ? model.Window : null;

    /// <summary>Name für die Sortierung wie nameKey der Seite: klein, ä→a, ö→o, ü→u, ß→ss.</summary>
    public static string NameKey(string? name) =>
        (name ?? "").ToLowerInvariant().Replace("\u00e4", "a", StringComparison.Ordinal).Replace("\u00f6", "o", StringComparison.Ordinal)
            .Replace("\u00fc", "u", StringComparison.Ordinal).Replace("\u00df", "ss", StringComparison.Ordinal);   // Suchzeichen als Escapes (der Wächter liest rohe Umlaute als Text); Schlüssel nur für ByName, nie gespeichert

    /// <summary>Gleichstand nach Name (nameKey, dann der Name selbst), dann nach Schlüssel.</summary>
    public static int ByName(StatsRankRow a, StatsRankRow b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var c = Sign(string.CompareOrdinal(NameKey(a.Name), NameKey(b.Name)));
        if (c == 0) c = Sign(string.CompareOrdinal(a.Name, b.Name));
        if (c == 0) c = Sign(string.CompareOrdinal(a.Key, b.Key));
        return c;
    }

    /// <summary>Folge der genauen Listen: mit Gewicht vor ohne; mit Gewicht nach Anteil absteigend, ohne nach rohen Token
    /// absteigend; Gleichstand nach <see cref="ByName"/>.</summary>
    public static int ByUse(StatsRankRow a, StatsRankRow b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var ka = a.Share is not null;
        var kb = b.Share is not null;
        if (ka != kb) return ka ? -1 : 1;
        var d = ka ? b.Share!.Value.CompareTo(a.Share!.Value) : (b.Tokens?.Total ?? 0).CompareTo(a.Tokens?.Total ?? 0);
        return d != 0 ? Sign(d) : ByName(a, b);
    }

    /// <summary>Folge der geschätzten Listen: ≈ Token absteigend (reine Bilder als 0), Gleichstand nach <see cref="ByName"/>.</summary>
    public static int ByEst(StatsRankRow a, StatsRankRow b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var d = (b.Est ?? 0).CompareTo(a.Est ?? 0);
        return d != 0 ? Sign(d) : ByName(a, b);
    }

    private static int Sign(int c) => c < 0 ? -1 : c > 0 ? 1 : 0;

    private static bool Boundary(ReadOnlySpan<char> rest) =>
        !rest.IsEmpty && (rest[0] == '[' || rest[0] == '@' || rest[0] == ':' || StartsWithDate(rest));

    /// <summary>„-“ und acht Ziffern, danach keine Ziffer (Muster /^-\d{8}(?!\d)/ der Seite).</summary>
    private static bool StartsWithDate(ReadOnlySpan<char> rest)
    {
        if (rest.Length < 9 || rest[0] != '-') return false;
        for (var i = 1; i <= 8; i++) if (!char.IsAsciiDigit(rest[i])) return false;
        return rest.Length == 9 || !char.IsAsciiDigit(rest[9]);
    }

    /// <summary>Genau „-“ und acht Ziffern (Muster /^-\d{8}$/ der Seite).</summary>
    private static bool IsDateSuffix(ReadOnlySpan<char> rest) => rest.Length == 9 && StartsWithDate(rest);
}
