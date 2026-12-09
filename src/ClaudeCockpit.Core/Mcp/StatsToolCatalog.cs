// StatsToolCatalog.cs – die sechs lesenden Werkzeuge des MCP-Servers „cockpit-statistik“ mit Titel, Beschreibung und Eingabe-Schema
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Mcp;

public static class StatsToolCatalog
{
    public const string Status = "stats_status", Summary = "stats_summary", Ranking = "stats_ranking", Series = "stats_series",
        Compare = "stats_compare", Hints = "stats_hints";

    // ---- Zeitraum und Filter (gemeinsam)

    // Einzeilig wie alle Schemas (der Dispatcher schreibt sie ohnehin kompakt neu).
    private const string PeriodSchema =
        """{"type":["string","null"],"description":"Zeitraum: today, yesterday, 7d (heute und 6 Tage davor), 30d, month (mit month), all. Standard 7d. Nicht zusammen mit from/to."}""";

    private const string MonthSchema =
        """{"type":["string","null"],"description":"Monat JJJJ-MM für period month; Standard der laufende Monat."}""";

    private const string FromSchema =
        """{"type":["string","null"],"description":"Erster Tag JJJJ-MM-TT (einschließlich, Ortszeit), statt period."}""";

    private const string ToSchema =
        """{"type":["string","null"],"description":"Letzter Tag JJJJ-MM-TT (einschließlich), nur mit from; fehlt = heute."}""";

    private const string ProjectSchema =
        """{"type":["string","null"],"description":"Projekt: Ordner oder Name aus stats_status; „.“ = Ordner dieser Sitzung."}""";

    private const string SessionSchema =
        """{"type":["string","null"],"description":"Sitzung: Kennung oder ihr Anfang (mindestens 8 Zeichen)."}""";

    private const string ModelSchema =
        """{"type":["string","null"],"description":"Modell: Kennung oder Name aus stats_status."}""";

    private const string EffortSchema =
        """{"type":["string","null"],"description":"Effort, wie Claude ihn nennt, z. B. high."}""";

    private const string AgentTypeSchema =
        """{"type":["string","null"],"description":"Agentenart: nur Antworten in Agenten dieser Art."}""";

    private const string WhoSchema =
        """{"type":["string","null"],"description":"all (Standard), main (nur Hauptsitzungen) oder agents (nur Agenten)."}""";

    private const string AreaSchema =
        """{"type":"string","description":"Bereich: projects, sessions, models, efforts, model_effort, agents, tools, mcp, skills, files."}""";

    private const string CompareAreaSchema =
        """{"type":["string","null"],"description":"Bereich wie bei stats_ranking (projects, sessions, models, efforts, model_effort, agents, tools, mcp, skills, files); fehlt = Kennzahlen. sort wählt die verglichene Zahl."}""";

    private const string SortSchema =
        """{"type":["string","null"],"description":"Folge: share (Standard), answers, tokens, calls, est oder name. calls und est nur bei tools, mcp, skills, files; answers nur bei den übrigen."}""";

    private const string LimitSchema =
        """{"type":"integer","minimum":1,"maximum":100,"description":"Höchstens so viele Zeilen (1–100, Standard 20); der Rest als eine Zeile „weitere ‹n›“ mit Summen."}""";

    private const string StepSchema =
        """{"type":["string","null"],"description":"Schritt: day (Standard), week (Montag bis Sonntag, beschriftet mit dem Montag) oder month."}""";

    private const string SplitSchema =
        """{"type":["string","null"],"description":"Aufteilung: none (Standard), model, project, who, effort oder agent."}""";

    private const string AgainstSchema =
        """{"type":["string","null"],"description":"Zeitraum B: previous (Standard, gleich lang direkt davor), last_week (7 Tage früher) oder last_month (ein Monat früher); oder from_b/to_b."}""";

    private const string FromBSchema =
        """{"type":["string","null"],"description":"Erster Tag von B, JJJJ-MM-TT (einschließlich), statt against."}""";

    private const string ToBSchema =
        """{"type":["string","null"],"description":"Letzter Tag von B, JJJJ-MM-TT (einschließlich), nur mit from_b; fehlt = heute."}""";

    private const string RangeAndFilter =
        $"\"period\":{PeriodSchema},\"month\":{MonthSchema},\"from\":{FromSchema},\"to\":{ToSchema},\"project\":{ProjectSchema},"
        + $"\"session\":{SessionSchema},\"model\":{ModelSchema},\"effort\":{EffortSchema},\"agent_type\":{AgentTypeSchema},\"who\":{WhoSchema}";

    // ---- Schemas der Werkzeuge

    private const string StatusSchema = """{"type":"object","properties":{},"additionalProperties":false}""";

    private const string SummarySchema =
        $$"""{"type":"object","properties":{{{RangeAndFilter}}},"additionalProperties":false}""";

    private const string RankingSchema =
        $$"""{"type":"object","properties":{{{RangeAndFilter}},"area":{{AreaSchema}},"sort":{{SortSchema}},"limit":{{LimitSchema}}},"required":["area"],"additionalProperties":false}""";

    private const string SeriesSchema =
        $$"""{"type":"object","properties":{{{RangeAndFilter}},"step":{{StepSchema}},"split":{{SplitSchema}}},"additionalProperties":false}""";

    private const string CompareSchema =
        $$"""{"type":"object","properties":{{{RangeAndFilter}},"against":{{AgainstSchema}},"from_b":{{FromBSchema}},"to_b":{{ToBSchema}},"area":{{CompareAreaSchema}},"sort":{{SortSchema}},"limit":{{LimitSchema}}},"additionalProperties":false}""";

    private const string HintsSchema =
        """{"type":"object","properties":{"level":{"type":["string","null"],"description":"warn oder info; fehlt = beide."},"rule":{"type":["string","null"],"description":"Eine Regel wie H1, H2 …; fehlt = alle."},"include_seen":{"type":"boolean","description":"Auch Hinweise, die der Owner als gesehen markiert hat; Standard false."}},"additionalProperties":false}""";

    /// <summary>Alle Werkzeuge in fester Reihenfolge (stats_status zuerst, wie die Anleitung).</summary>
    public static IReadOnlyList<McpToolDefinition> All { get; } =
    [
        new(Status, "Statistik: Stand",
            "Stand der Zählung, vorhandene Tage, Projekte (Name, Ordner), Modelle (Kennung, Name, Fenster) und Begriffe. Zuerst aufrufen.",
            StatusSchema, ReadOnly: true),
        new(Summary, "Statistik: Überblick",
            "Überblick eines Zeitraums: Antworten, Token nach Art, Anteil Haupt/Agenten, Aus dem Cache, Grundlast, Kontext höchstens.",
            SummarySchema, ReadOnly: true),
        new(Ranking, "Statistik: Rangliste",
            "Rangliste eines Bereichs (Projekte, Sitzungen, Modelle, Efforts, Agenten, Werkzeuge, MCP, Skills, Dateien) nach Anteil oder anderer Folge.",
            RankingSchema, ReadOnly: true),
        new(Series, "Statistik: Verlauf",
            "Verlauf je Tag, Woche oder Monat, wahlweise aufgeteilt nach Modell, Projekt, Haupt/Agenten, Effort oder Agentenart.",
            SeriesSchema, ReadOnly: true),
        new(Compare, "Statistik: Vergleich",
            "Vergleicht zwei Zeiträume A und B mit Unterschied: ohne Bereich die Kennzahlen, mit Bereich die Ranglisten nebeneinander.",
            CompareSchema, ReadOnly: true),
        new(Hints, "Statistik: Hinweise",
            "Warnungen und Hinweise der Zentrale aus ihrer letzten Prüfung (Regel, Zahlen, Quelle), mit „geprüft am …“.",
            HintsSchema, ReadOnly: true),
    ];

    /// <summary>Das Werkzeug mit genau diesem Namen (ordinal), sonst null.</summary>
    public static McpToolDefinition? Find(string name)
    {
        foreach (var tool in All)
            if (string.Equals(tool.Name, name, StringComparison.Ordinal)) return tool;
        return null;
    }
}
