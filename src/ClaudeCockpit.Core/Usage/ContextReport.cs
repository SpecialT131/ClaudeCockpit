// ContextReport.cs – Leser der Markdown-Fassung von /context
// Zweck: Claude Code 2.1.322 schreibt die Ausgabe von /context als Nutzereintrag mit isMeta ins Protokoll; sie beginnt
//        mit „## Context Usage“. Der Leser nimmt nur den Kopf (Model, Tokens) und die Tabellen unter „### …“ für
//        Bereiche, Memory Files, Skills, MCP-Server (je Server) und Custom Agents; jede Zeile einzeln, kaputte Zeilen
//        entfallen, unbekannte Abschnitte werden übergangen. Zahlen wie „5.1k“, „1m“, „~480“ (ungefähr). Zeilen
//        „and ‹n› more“ werden zu einer Sammelzeile (ungefähr): Name leer, die Zahl im Feld More. Keine Listen von Modellen oder Größen.
// Stand: 2026-12-06
using System.Globalization;

namespace ClaudeCockpit.Core.Usage;

/// <summary>Ein Posten mit Token. <paramref name="Detail"/>: bei Memory Files der Typ, bei Skills und Agenten die Quelle,
/// bei MCP-Servern die Zahl der Werkzeuge. <paramref name="More"/>: gesetzt nur bei der Sammelzeile („and 88 more“, Zahl der
/// zusammengefassten Einträge; <paramref name="Name"/> ist dann leer, die Seite zeigt den Text in ihrer Sprache).</summary>
public sealed record NamedTokens(string Name, string? Detail, long Tokens, bool Approx, int? More = null)
{
    /// <summary>Sammelzeile: das Feld More oder (Zeilen, die noch den alten Namen „‹n› weitere“ tragen) dessen Endung.</summary>
    public bool IsCollapsed => More is not null || Name.EndsWith(" weitere", StringComparison.Ordinal);
}

public sealed record ContextReport(
    string? Model, long? UsedTokens, long? WindowTokens,
    IReadOnlyList<NamedTokens> Categories, IReadOnlyList<NamedTokens> MemoryFiles, IReadOnlyList<NamedTokens> Skills,
    IReadOnlyList<NamedTokens> McpServers, IReadOnlyList<NamedTokens> CustomAgents)
{
    private const string Heading = "## Context Usage";
    private const string CategorySection = "Estimated usage by category";

    /// <summary>true, wenn der Text nach führendem Leerraum mit „## Context Usage“ beginnt.</summary>
    public static bool IsReportText(string? text) =>
        text is not null && text.AsSpan().TrimStart().StartsWith(Heading, StringComparison.Ordinal);

    /// <summary>Liest den Bericht; null, wenn der Text keiner ist. Wirft nie.</summary>
    public static ContextReport? Parse(string markdown)
    {
        if (!IsReportText(markdown)) return null;
        string? model = null;
        long? used = null, window = null;
        List<NamedTokens> categories = [], memory = [], skills = [], servers = [], agents = [];
        List<NamedTokens>? target = null;
        var section = "";

        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                section = line[4..].Trim();
                target = section switch
                {
                    CategorySection => categories,
                    "Memory Files" => memory,
                    "Skills" => skills,
                    "Other MCP tools, by server" => servers,
                    "Custom Agents" => agents,
                    _ => null,
                };
                continue;
            }
            if (line.StartsWith("**Model:**", StringComparison.Ordinal)) { model = line["**Model:**".Length..].Trim(); continue; }
            if (line.StartsWith("**Tokens:**", StringComparison.Ordinal))
            {
                (used, window) = ParseHead(line["**Tokens:**".Length..]);
                continue;
            }
            if (target is null || !line.StartsWith('|')) continue;
            if (Row(line, section) is { } item) target.Add(item);
        }
        return new ContextReport(model is { Length: > 0 } ? model : null, used, window, categories, memory, skills, servers, agents);
    }

    /// <summary>Zahl mit Endung k oder m, optional mit „~“ davor; sonst null.</summary>
    public static (long Tokens, bool Approx)? ParseTokens(string text)
    {
        if (text is null) return null;
        var t = text.Trim();
        var approx = t.StartsWith('~');
        if (approx) t = t[1..].Trim();
        var factor = 1d;
        if (t.EndsWith('k') || t.EndsWith('K')) { factor = 1000; t = t[..^1]; }
        else if (t.EndsWith('m') || t.EndsWith('M')) { factor = 1_000_000; t = t[..^1]; }
        if (t.Length == 0 || !double.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || n < 0)
            return null;
        return ((long)Math.Round(n * factor, MidpointRounding.AwayFromZero), approx);
    }

    private static (long? Used, long? Window) ParseHead(string text)
    {
        var parts = text.Split('/');
        if (parts.Length < 2) return (null, null);
        var used = ParseTokens(parts[0]);
        var rest = parts[1].Trim();
        var space = rest.IndexOf(' ');
        var window = ParseTokens(space < 0 ? rest : rest[..space]);
        return (used?.Tokens, window?.Tokens);
    }

    private static NamedTokens? Row(string line, string section)
    {
        var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToList();
        if (cells.Count < 2) return null;
        // Kopf- und Trennzeilen scheitern an ParseTokens („Tokens“, „---“).
        var tokensCell = section == CategorySection ? cells[1] : cells[^1];
        if (ParseTokens(tokensCell) is not { } tokens) return null;

        // „and 88 more |  | ~6.8k“
        if (cells[0].StartsWith("and ", StringComparison.Ordinal) && cells[0].EndsWith(" more", StringComparison.Ordinal))
        {
            var count = cells[0][4..^5].Trim();
            if (count.Length > 0 && count.All(char.IsAsciiDigit) && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var more))
                return new NamedTokens("", null, tokens.Tokens, true, more);
        }
        if (section == CategorySection) return new NamedTokens(cells[0], null, tokens.Tokens, tokens.Approx);
        if (cells.Count < 3) return null;
        return section == "Memory Files"
            ? new NamedTokens(string.Join('|', cells.Skip(1).Take(cells.Count - 2)), cells[0], tokens.Tokens, tokens.Approx)
            : new NamedTokens(cells[0], cells[1].Length > 0 ? cells[1] : null, tokens.Tokens, tokens.Approx);
    }
}
