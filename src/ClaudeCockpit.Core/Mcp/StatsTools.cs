// StatsTools.cs – die sechs lesenden Werkzeuge des MCP-Servers „cockpit-statistik“ hinter dem Dispatcher (IMcpTools)
// Stand: 2026-12-02
using System.Globalization;
using System.Text.Json;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Werkzeuge des Statistik-Servers (Regeln im Kopf der Datei).</summary>
public sealed class StatsTools(StatsMcpContext context) : IMcpTools
{
    /// <summary>Höchstens so viele Projekte nennt stats_status.</summary>
    public const int MaxProjects = 100;

    // Typen im Protokoll: feste Wörter, nie Werte aus der Eingabe.
    private const string InputError = "Eingabe", RangeError = "Zeitraum", ValueError = "Wert", FilterError = "Filter",
        MatrixError = "Matrix", SeriesError = "Verlauf";

    private const string Dash = "–";

    private static readonly string[] NoRights = [];
    private static readonly string[] Areas = Values(StatsTexts.AreaValues);
    private static readonly string[] Sorts = Values(StatsTexts.SortValues);
    private static readonly string[] Steps = Values(StatsTexts.StepValues);
    private static readonly string[] Splits = Values(StatsTexts.SplitValues);
    private static readonly string[] Againsts = Values(StatsTexts.AgainstValues);
    private static readonly string[] Levels = Values(StatsTexts.LevelValues);
    private static readonly string[] Whos = Values(StatsTexts.WhoValues);
    private static readonly string RuleValues = string.Join(", ", StatsHintRules.All.Select(r => r.Id));

    /// <summary>Kennzahlen des Vergleichs ohne Bereich (aus der Zeile „alle“ der beiden Überblicke).</summary>
    private static readonly Measure[] OverviewMeasures =
    [
        new("Antworten", false, r => r.Answers),
        new("Token zusammen", false, r => r.Tokens?.Total),
        new("Neue Eingabe", false, r => r.Tokens?.Input),
        new("Cache schreiben", false, r => r.Tokens?.Write),
        new("Cache lesen", false, r => r.Tokens?.Read),
        new("Ausgabe", false, r => r.Tokens?.Out),
        new("Aus dem Cache %", true, r => r.Cache),
    ];

    private readonly StatsMcpContext _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <inheritdoc/>
    public IReadOnlyList<McpToolDefinition> Definitions => StatsToolCatalog.All;

    /// <inheritdoc/>
    public async Task<McpToolResult> CallAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tool = StatsToolCatalog.Find(name) ?? throw new ArgumentException("Unbekanntes Werkzeug.", nameof(name));
        var started = _context.Clock.GetTimestamp();
        Reply reply;
        try
        {
            reply = await RunAsync(tool, arguments, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Log($"Werkzeug {tool.Name}: Fehler ({e.GetType().Name}).");
            return new McpToolResult(StatsMcpTexts.InternalError, true);
        }
        if (reply.ErrorType is { } type)
        {
            Log($"Werkzeug {tool.Name}: Fehler ({type}).");
            return new McpToolResult(StatsAnswerText.Error(reply.Text), true);
        }
        var ms = (long)_context.Clock.GetElapsedTime(started).TotalMilliseconds;
        Log($"Werkzeug {tool.Name}: {reply.Rows.ToString(CultureInfo.InvariantCulture)} Zeilen, {ms.ToString(CultureInfo.InvariantCulture)} ms.");
        return new McpToolResult(reply.Text, false);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Ablauf

    private async Task<Reply> RunAsync(McpToolDefinition tool, JsonElement arguments, CancellationToken ct)
    {
        // McpInput kopiert die Werte; arguments gilt nur bis zum Ende dieses Aufrufs (IMcpTools).
        if (McpInput.Read(tool, arguments, NoRights, out var inputError, out _) is not { } args)
            return Reply.Fail(InputError, inputError ?? StatsMcpTexts.InternalError);
        if (tool.Name == StatsToolCatalog.Status) return Status();
        if (tool.Name == StatsToolCatalog.Hints) return Hints(args);

        var request = Prepare(tool.Name, args, out var failure);
        if (request is null) return failure!;
        var freshness = await _context.EnsureFresh(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return Read(request, freshness);
    }

    /// <summary>Eingaben eines Werkzeugs mit Zeitraum (Form geprüft, Werte klein geschrieben, Standards gesetzt).</summary>
    private sealed record Request(string Tool, DateOnly Today, DateOnly RecentFrom, string? Period, string? Month, string? From, string? To,
        StatsFilterInput Filter, StatsArea? Area, string Sort, int Limit, string Step, string Split, string? Against, string? FromB, string? ToB);

    /// <summary>Liest und prüft die Form; null mit <paramref name="failure"/> bei einem Fehler.</summary>
    private Request? Prepare(string tool, McpArgs args, out Reply? failure)
    {
        failure = null;
        var now = _context.Clock.GetUtcNow();
        var today = StatsRange.Today(now, _context.Zone);
        string? period = args.Text("period"), month = args.Text("month"), from = args.Text("from"), to = args.Text("to");
        if (StatsRange.Parse(period, month, from, to, today, null, out var rangeError) is null)
            return Fail(RangeError, rangeError, out failure);
        var filter = new StatsFilterInput(args.Text("project"), args.Text("session"), args.Text("model"), args.Text("effort"),
            args.Text("agent_type"), args.Text("who"));
        if (FilterForm(filter) is { } filterError) return Fail(FilterError, filterError, out failure);

        StatsArea? area = null;
        var areaText = Trimmed(args.Text("area"));
        if (areaText is not null)
        {
            if (!Areas.Contains(areaText.ToLowerInvariant()))
                return Fail(ValueError, StatsTexts.UnknownValue("area", areaText, StatsTexts.AreaValues), out failure);
            area = AreaOf(areaText.ToLowerInvariant());
        }
        else if (tool == StatsToolCatalog.Ranking)
            return Fail(ValueError, StatsTexts.UnknownValue("area", args.Text("area") ?? "", StatsTexts.AreaValues), out failure);

        if (!TryValue(args, "sort", "share", Sorts, StatsTexts.SortValues, out var sort, out var error)
            || !TryValue(args, "step", "day", Steps, StatsTexts.StepValues, out var step, out error)
            || !TryValue(args, "split", "none", Splits, StatsTexts.SplitValues, out var split, out error))
            return Fail(ValueError, error, out failure);

        var against = Trimmed(args.Text("against"));
        var fromB = Trimmed(args.Text("from_b"));
        var toB = Trimmed(args.Text("to_b"));
        if (against is not null && !Againsts.Contains(against.ToLowerInvariant()))
            return Fail(ValueError, StatsTexts.UnknownValue("against", against, StatsTexts.AgainstValues), out failure);
        if (against is not null && (fromB is not null || toB is not null)) return Fail(RangeError, StatsTexts.AgainstAndFromB, out failure);
        if (toB is not null && fromB is null) return Fail(RangeError, StatsTexts.ToBWithoutFromB, out failure);
        if (fromB is not null && !IsDate(fromB)) return Fail(RangeError, StatsTexts.BadDate("from_b", fromB), out failure);
        if (toB is not null && !IsDate(toB)) return Fail(RangeError, StatsTexts.BadDate("to_b", toB), out failure);
        if (fromB is not null && StatsRange.Parse(null, null, fromB, toB, today, null, out var bError) is null)
            return Fail(RangeError, StatsTexts.RangeB(bError ?? ""), out failure);

        // Matrix Bereich × Filter: StatsMatrix prüft nur, ob Modell, Effort oder Agententyp gesetzt sind – das geht vor der
        // Auflösung, also ohne zu warten.
        var raw = new StatsFilter(null, null, Trimmed(filter.Model), Trimmed(filter.Effort), Trimmed(filter.AgentType), StatsWho.All);
        if (area is { } a && StatsMatrix.Check(a, raw) is { } refusal) return Fail(MatrixError, refusal, out failure);

        return new Request(tool, today, CentralStats.RecentFrom(now, _context.Zone), period, month, from, to, filter, area, sort, args.Int("limit") ?? StatsQuery.DefaultLimit,
            step, split, against?.ToLowerInvariant(), fromB, toB);
    }

    /// <summary>Form der Filter ohne die Statistik: who, Länge der Sitzung (Projekt und Modell löst erst die Transaktion auf).</summary>
    private static string? FilterForm(StatsFilterInput input)
    {
        var who = Trimmed(input.Who);
        if (who is not null && !Whos.Contains(who.ToLowerInvariant())) return StatsTexts.UnknownWho(who);
        var session = Trimmed(input.Session);
        if (session is not null && session.Length < StatsFilter.MinSessionChars) return StatsTexts.SessionTooShort(session);
        return null;
    }

    /// <summary>Die eine Lese-Transaktion nach EnsureFresh.</summary>
    private Reply Read(Request q, StatsFreshness freshness)
    {
        var stand = freshness.Stand;
        IReadOnlyList<StatsModelInfo> catalog = stand?.Models ?? [];
        var reply = StatsReader.Read(_context.DatabasePath, (c, t) =>
        {
            var (first, _) = StatsQuery.Days(c, t);
            var range = StatsRange.Parse(q.Period, q.Month, q.From, q.To, q.Today, first, out _)
                ?? throw new InvalidOperationException("Zeitraum nach der Prüfung ungültig.");   // nur „all“ hängt vom ersten Tag ab
            var known = StatsQuery.Known(c, t);
            var filter = StatsFilter.Resolve(q.Filter, known, _context.SessionFolder, out var filterError);
            if (filter is null) return Reply.Fail(FilterError, filterError ?? StatsMcpTexts.InternalError);
            var lastAnswer = stand?.StartedAt is null ? StatsQuery.LastAnswerAt(c, t) : null;
            var standText = StandText(stand, freshness, lastAnswer);
            var filterText = FilterText(filter, known);
            var query = new Query(c, t, filter, catalog, q.RecentFrom);
            return q.Tool switch
            {
                StatsToolCatalog.Summary => SummaryReply(query, new StatsHeader(RangeText(range), filterText, standText), range),
                StatsToolCatalog.Ranking => RankingReply(query, new StatsHeader(RangeText(range), filterText, standText), range,
                    q.Area!.Value, q.Sort, q.Limit),
                StatsToolCatalog.Series => SeriesReply(query, new StatsHeader(RangeText(range), filterText, standText), range, q.Step, q.Split),
                StatsToolCatalog.Compare => CompareReply(query, filterText, standText, range, RangeB(range, q), q.Area, q.Sort, q.Limit),
                _ => throw new ArgumentException("Unbekanntes Werkzeug.", nameof(q)),
            };
        }, out var problem, out var version);
        return reply ?? ReadFailure(problem, version);
    }

    /// <summary>Verbindung, Transaktion und was jede Abfrage braucht.</summary>
    private sealed record Query(SqliteConnection C, SqliteTransaction T, StatsFilter Filter, IReadOnlyList<StatsModelInfo> Catalog, DateOnly RecentFrom);

    // ---------------------------------------------------------------------------------------------------------------
    // stats_status, stats_hints

    private Reply Status()
    {
        var stand = _context.ReadStand();
        IReadOnlyList<StatsModelInfo> catalog = stand?.Models ?? [];
        var reply = StatsReader.Read(_context.DatabasePath, (c, t) =>
        {
            var (first, last) = StatsQuery.Days(c, t);
            var known = StatsQuery.Known(c, t);
            var lastAnswer = stand?.StartedAt is null ? StatsQuery.LastAnswerAt(c, t) : null;
            var range = first is { } f && last is { } l
                ? $"vorhandene Daten {StatsAnswerText.Day(f)} bis {StatsAnswerText.Day(l)}"
                : "noch keine gezählten Antworten";
            var rows = new List<IReadOnlyList<string>>();
            foreach (var (id, name) in known.Models)
                rows.Add(["Modell", name, id, N(StatsMath.WindowOf(StatsMath.CatalogOf(id, catalog)))]);
            var projects = known.Projects
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Folder, StringComparer.Ordinal).ToList();
            foreach (var (folder, name) in projects.Take(MaxProjects)) rows.Add(["Projekt", name, folder, ""]);
            var more = projects.Count - MaxProjects;
            if (more > 0) rows.Add([StatsTexts.Rest(more), "", "", ""]);
            return Page(new StatsHeader(range, "keiner", StandText(stand, null, lastAnswer)),
                ["Art", "Name", "Kennung oder Ordner", "Fenster"], rows, StatsMcpTexts.Terms, null, lastRowIsRest: more > 0);
        }, out var problem, out var version);
        return reply ?? ReadFailure(problem, version);
    }

    private Reply Hints(McpArgs args)
    {
        var levelText = Trimmed(args.Text("level"));
        var level = levelText?.ToLowerInvariant();
        if (levelText is not null && !Levels.Contains(level)) return Reply.Fail(ValueError, StatsTexts.UnknownValue("level", levelText, StatsTexts.LevelValues));
        var ruleText = Trimmed(args.Text("rule"));
        HintRule? rule = null;
        if (ruleText is not null)
        {
            rule = StatsHintRules.All.FirstOrDefault(r => string.Equals(r.Id, ruleText, StringComparison.OrdinalIgnoreCase));
            if (rule is null) return Reply.Fail(ValueError, StatsTexts.UnknownValue("rule", ruleText, RuleValues));
        }
        var includeSeen = args.Bool("include_seen") == true;

        if (_context.ReadReport() is not { } report) return new Reply(StatsMcpTexts.NotChecked, 0, null);
        var items = report.Items
            .Where(i => includeSeen || !i.Seen)
            .Where(i => level is null || string.Equals(i.Level, level, StringComparison.OrdinalIgnoreCase))
            .Where(i => rule is null || string.Equals(i.Rule, rule.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => string.Equals(i.Level, "warn", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(i => i.Project ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => RuleIndex(i.Rule))
            .ThenBy(i => i.Subject, StringComparer.Ordinal)
            .ToList();
        var rows = new List<IReadOnlyList<string>>(items.Count);
        foreach (var i in items)
        {
            var known = StatsHintRules.All.FirstOrDefault(r => string.Equals(r.Id, i.Rule, StringComparison.Ordinal));
            rows.Add([i.Level, i.Rule, known?.Topic ?? "", i.Project ?? "alle Projekte", i.Subject, i.Name ?? "", ValueText(i), LimitText(i),
                i.Unit ?? "", i.Seen ? "ja" : "nein", known?.Source ?? ""]);
        }
        var parts = new List<string>();
        if (level is not null) parts.Add("Stufe " + level);
        if (rule is not null) parts.Add("Regel " + rule.Id);
        parts.Add(includeSeen ? "mit gesehenen" : "ohne gesehene");
        return Page(new StatsHeader("letzte Prüfung der Zentrale", string.Join("; ", parts), StatsMcpTexts.CheckedAt(report.CheckedAt, report.Preliminary)),
            ["Stufe", "Regel", "Thema", "Projekt", "Gegenstand", "Name", "Wert", "Grenze", "Einheit", "gesehen", "Quelle"],
            rows, [.. (report.Preliminary ? [StatsMcpTexts.PreliminaryNote] : Array.Empty<string>()), .. (rows.Count == 0 ? [StatsMcpTexts.NoHints] : Array.Empty<string>())]);
    }

    /// <summary>Wert wie die Seite: „N von M“, „mindestens N“ bei einer unteren Grenze von der Platte.</summary>
    private static string ValueText(StatsHintReportItem i)
    {
        var text = N(i.Value);
        if (i.Value is not null && i.Total is { } total) text += " von " + StatsAnswerText.Number(total);
        return i.AtLeast && i.Value is not null ? "mindestens " + text : text;
    }

    private static string LimitText(StatsHintReportItem i) =>
        StatsMcpTexts.WindowNote(i.Window, i.Model) is { } note ? N(i.Limit) + " (" + note + ")" : N(i.Limit);

    private static int RuleIndex(string id)
    {
        for (var i = 0; i < StatsHintRules.All.Count; i++)
            if (string.Equals(StatsHintRules.All[i].Id, id, StringComparison.Ordinal)) return i;
        return int.MaxValue;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // stats_summary, stats_ranking, stats_series, stats_compare

    private static Reply SummaryReply(Query q, StatsHeader header, StatsRange range)
    {
        var s = StatsQuery.Summary(q.C, q.T, range, q.Filter, q.Catalog, q.RecentFrom);
        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Antworten", N(s.Answers) },
            new[] { "davon in Agenten", N(s.AgentAnswers) },
            new[] { "Token zusammen", N(s.Tokens.Total) },
            new[] { "Neue Eingabe", N(s.Tokens.Input) },
            new[] { "Cache schreiben", N(s.Tokens.Write) },
            new[] { "Cache lesen", N(s.Tokens.Read) },
            new[] { "Ausgabe", N(s.Tokens.Out) },
            new[] { "Aus dem Cache %", P(s.Cache) },
            new[] { "Anteil Hauptsitzungen %", P(s.MainShare) },
            new[] { "Anteil Agenten %", P(s.AgentShare) },
            new[] { "Grundlast, Anteil %", P(s.BaselineShare) },
            new[] { "Grundlast Ø", N(s.BaselineAvg) },
            new[] { "Grundlast höchstens", N(s.BaselineMax) },
            new[] { "Kontext höchstens", N(s.ContextMax) },
            new[] { "Kontext höchstens, Anteil am Fenster %", P(s.ContextPercent) },
        };
        foreach (var (id, answers) in s.Unknown) rows.Add(["Gewicht unbekannt: " + id + ", Antworten", N(answers)]);
        var notes = new List<string>(s.Notes);
        if (s.Unknown.Count > 0) notes.Add(StatsMcpTexts.UnknownWeightNote);
        if (s.Answers == 0) notes.Add(StatsMcpTexts.NoAnswers);
        return Page(header, ["Kennzahl", "Wert"], rows, notes);
    }

    private static Reply RankingReply(Query q, StatsHeader header, StatsRange range, StatsArea area, string sort, int limit)
    {
        var ranking = StatsQuery.Ranking(q.C, q.T, range, q.Filter, q.Catalog, q.RecentFrom, area, sort, limit);
        var runs = StatsMatrix.PartialNote(StatsArea.Agents, q.Filter) is null;   // bei Modell oder Effort fehlt die Spalte Läufe
        var rows = ranking.Rows.Select(r => RankCells(area, r, rest: false, runs)).ToList();
        if (ranking.Rest is { } rest) rows.Add(RankCells(area, rest, rest: true, runs));   // Restzeile der Abfrage zuletzt
        var notes = ranking.Notes.ToList();
        if (rows.Count == 0) notes.Add(StatsMcpTexts.NoAnswers);

        // Kürzt Table weiter: neue Restzeile = weggelassene Zeilen + vorhandene Restzeile.
        IReadOnlyList<string> RestLine(int dropped, IReadOnlyList<string>? _)
        {
            var gone = ranking.Rows.Skip(ranking.Rows.Count - dropped).ToList();
            if (ranking.Rest is { } r) gone.Add(r);
            return RankCells(area, Sum(StatsTexts.Rest(dropped + ranking.More), gone), rest: true, runs);
        }
        return Page(header, [.. LeadColumns(area), .. ValueColumns(area, runs)], rows, notes, RestLine, lastRowIsRest: ranking.Rest is not null);
    }

    private static Reply SeriesReply(Query q, StatsHeader header, StatsRange range, string step, string split)
    {
        var series = StatsQuery.Series(q.C, q.T, range, q.Filter, q.Catalog, q.RecentFrom, step, split);
        var tooLong = StatsTexts.SeriesTooLong(step);
        if (series.Rows.Count == 0 && series.Notes.Contains(tooLong)) return Reply.Fail(SeriesError, tooLong);
        var rows = series.Rows
            .Select(r => (IReadOnlyList<string>)[StatsAnswerText.Day(r.Start), r.Group, N(r.Answers), N(r.Tokens), P(r.Share)])
            .ToList();
        var notes = series.Notes.ToList();
        if (rows.Count == 0) notes.Add(StatsMcpTexts.NoAnswers);

        IReadOnlyList<string> RestLine(int dropped, IReadOnlyList<string>? _)
        {
            var gone = series.Rows.Skip(series.Rows.Count - dropped).ToList();
            decimal? share = gone.Any(r => r.Share is not null) ? gone.Sum(r => r.Share ?? 0) : null;
            return [StatsTexts.Rest(dropped), "", N(gone.Sum(r => r.Answers)), N(gone.Sum(r => r.Tokens)), P(share)];
        }
        return Page(header, ["Beginn", "Gruppe", "Antworten", "Token", "Anteil %"], rows, notes, RestLine);
    }

    private static Reply CompareReply(Query q, string filterText, string standText, StatsRange a, StatsRange b, StatsArea? area,
        string sort, int limit)
    {
        var comparison = StatsQuery.Compare(q.C, q.T, a, q.Filter, q.Catalog, q.RecentFrom, b, area, sort, limit);
        var header = new StatsHeader($"A: {RangeText(a)}; B: {RangeText(b)}", filterText, standText);
        var notes = comparison.Notes.ToList();
        string[] tail = ["A", "B", "Unterschied", "Unterschied in %"];

        if (area is not { } ar)
        {
            var (_, _, totalA, totalB) = comparison.Rows[0];
            var overview = OverviewMeasures.Select(m => (IReadOnlyList<string>)[m.Label, .. Cells(m, totalA, totalB)]).ToList();
            // Die Tabelle hat nur die Kennzahlen des Überblicks: ohne Zeilen für Kontext und Grundlast, Gewicht nur bei unbekannten Modellen.
            notes.RemoveAll(n => n == StatsMatrix.PartialNote(StatsArea.Context, q.Filter));
            if (StatsQuery.Summary(q.C, q.T, a, q.Filter, q.Catalog, q.RecentFrom).Unknown.Count > 0
                || StatsQuery.Summary(q.C, q.T, b, q.Filter, q.Catalog, q.RecentFrom).Unknown.Count > 0)
                notes.Add(StatsMcpTexts.UnknownWeightNote);
            notes.Add(StatsMcpTexts.Compared("Kennzahlen des Überblicks"));
            return Page(header, ["Kennzahl", .. tail], overview, notes);
        }

        var measure = MeasureOf(ar, sort);
        // Restzeile an ihrer Stelle: die letzte Zeile, wenn More > 0.
        var hasRest = comparison.More > 0 && comparison.Rows.Count > 0;
        var data = hasRest ? comparison.Rows.Count - 1 : comparison.Rows.Count;
        var rows = new List<IReadOnlyList<string>>(comparison.Rows.Count);
        for (var i = 0; i < comparison.Rows.Count; i++)
        {
            var (key, name, ra, rb) = comparison.Rows[i];
            var isRest = i >= data;
            rows.Add([.. LeadCells(ar, key, name, (ra ?? rb)?.Extra, isRest), .. Cells(measure, ra, rb)]);
        }
        notes.Add(StatsMcpTexts.Compared(measure.Label));
        if (rows.Count == 0) notes.Add(StatsMcpTexts.NoAnswers);

        IReadOnlyList<string> RestLine(int dropped, IReadOnlyList<string>? _)
        {
            var gone = comparison.Rows.Skip(data - dropped).ToList();   // weggelassene Zeilen und die vorhandene Restzeile
            var name = StatsTexts.Rest(dropped + comparison.More);
            var sumA = Sum(name, gone.Select(x => x.A).OfType<StatsRankRow>().ToList());
            var sumB = Sum(name, gone.Select(x => x.B).OfType<StatsRankRow>().ToList());
            return [.. LeadCells(ar, "", name, null, rest: true), .. Cells(measure, sumA, sumB)];
        }
        return Page(header, [.. LeadColumns(ar), .. tail], rows, notes, RestLine, lastRowIsRest: hasRest);
    }

    /// <summary>Zeitraum B: from_b/to_b, sonst against.</summary>
    private static StatsRange RangeB(StatsRange a, Request q)
    {
        if (q.FromB is not null)
            return StatsRange.Parse(null, null, q.FromB, q.ToB, q.Today, null, out _)
                ?? throw new InvalidOperationException("Zeitraum B nach der Prüfung ungültig.");
        switch (q.Against)
        {
            case "last_week":
                return a.ShiftDays(-7);
            case "last_month":
                if (a.From.Day != 1 || a.To != a.From.AddMonths(1).AddDays(-1)) return a.ShiftMonths(-1);
                var from = a.From.AddMonths(-1);   // ganzer Kalendermonat → der ganze Monat davor
                var to = a.From.AddDays(-1);
                return new StatsRange(from, to, $"{StatsAnswerText.Day(from)} bis {StatsAnswerText.Day(to)}", false);
            default:
                return a.Previous();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Spalten und Zellen

    private static bool IsEstimated(StatsArea area) => area is StatsArea.Tools or StatsArea.Mcp or StatsArea.Skills or StatsArea.Files;

    private static string[] LeadColumns(StatsArea area) => area switch
    {
        StatsArea.Projects => ["Projekt", "Ordner"],
        StatsArea.Sessions => ["Sitzung", "Ordner"],
        StatsArea.Models => ["Modell", "Kennung"],
        StatsArea.Efforts => ["Effort"],
        StatsArea.ModelEffort => ["Modell", "Effort"],
        StatsArea.Agents => ["Agentenart"],
        StatsArea.Tools => ["Werkzeug"],
        StatsArea.Mcp => ["Server", "Werkzeuge"],
        StatsArea.Skills => ["Skill", "davon von dir"],
        StatsArea.Files => ["Datei", "Pfad", "Projektordner"],
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, null),
    };

    /// <summary>Die vorderen Zellen einer Zeile (Name, Ordner, Kennung …); eine Restzeile nennt nur „weitere ‹n›“.</summary>
    private static string[] LeadCells(StatsArea area, string key, string name, string? extra, bool rest)
    {
        if (rest)
        {
            var cells = new string[LeadColumns(area).Length];
            Array.Fill(cells, "");
            cells[0] = name;
            return cells;
        }
        return area switch
        {
            StatsArea.Projects or StatsArea.ModelEffort => [name, extra ?? ""],
            StatsArea.Sessions => [key, extra ?? ""],
            StatsArea.Models => [name, key],
            StatsArea.Mcp or StatsArea.Skills => [name, extra ?? "0"],
            StatsArea.Files => [name, extra ?? "", FileFolder(key)],
            _ => [name],
        };
    }

    /// <summary>Projektordner aus dem Schlüssel einer Datei.</summary>
    private static string FileFolder(string key)
    {
        var at = key.IndexOf('\0', StringComparison.Ordinal);
        return at > 0 ? key[..at] : StatsTexts.NoFolder;
    }

    private static string[] ValueColumns(StatsArea area, bool runs) => IsEstimated(area)
        ? ["Anteil ≈ %", "Aufrufe", "Token ≈", "Bilder"]
        : area == StatsArea.Agents && runs
            ? ["Anteil %", "Antworten", "Token", "Aus dem Cache %", "Läufe"]
            : ["Anteil %", "Antworten", "Token", "Aus dem Cache %"];

    private static IReadOnlyList<string> RankCells(StatsArea area, StatsRankRow r, bool rest, bool runs)
    {
        string[] values = IsEstimated(area)
            ? [P(r.Share), N(r.Calls), N(r.Est), N(r.Images)]
            : area == StatsArea.Agents && runs
                ? [P(r.Share), N(r.Answers), N(r.Tokens?.Total), P(r.Cache), N(r.Runs)]
                : [P(r.Share), N(r.Answers), N(r.Tokens?.Total), P(r.Cache)];
        return [.. LeadCells(area, r.Key, r.Name, r.Extra, rest), .. values];
    }

    /// <summary>Die verglichene Zahl einer Zeile: Name, Prozent oder Anzahl, Wert.</summary>
    private sealed record Measure(string Label, bool Percent, Func<StatsRankRow, decimal?> Value);

    private static Measure MeasureOf(StatsArea area, string sort) => IsEstimated(area)
        ? sort switch
        {
            "calls" => new Measure("Aufrufe", false, r => r.Calls),
            "est" or "tokens" => new Measure("Token ≈", false, r => r.Est),
            _ => new Measure("Anteil ≈ %", true, r => r.Share),
        }
        : sort switch
        {
            "answers" => new Measure("Antworten", false, r => r.Answers),
            "tokens" => new Measure("Token", false, r => r.Tokens?.Total),
            _ => new Measure("Anteil %", true, r => r.Share),
        };

    /// <summary>A, B, Unterschied (A − B), Unterschied in % (bezogen auf B; „–“ bei B = 0 oder unbekannt).</summary>
    private static string[] Cells(Measure m, StatsRankRow? a, StatsRankRow? b)
    {
        var va = a is null ? null : m.Value(a);
        var vb = b is null ? null : m.Value(b);
        decimal? diff = va is { } x && vb is { } y ? x - y : null;
        string Shown(decimal? v) => v is not { } d ? Dash : m.Percent ? P(d) : N((long)d);
        var relative = diff is { } dd && vb is { } baseValue && baseValue != 0 ? P(dd / baseValue * 100) : Dash;
        return [Shown(va), Shown(vb), Shown(diff), relative];
    }

    /// <summary>Summe mehrerer Zeilen als eine Zeile (wie die Restzeile von StatsQuery).</summary>
    private static StatsRankRow Sum(string name, IReadOnlyList<StatsRankRow> rows)
    {
        decimal? share = null;
        long answers = 0;
        StatsTokens? tokens = null;
        long? calls = null, est = null, images = null, runs = null;
        foreach (var x in rows)
        {
            if (x.Share is { } s) share = (share ?? 0) + s;
            answers += x.Answers;
            if (x.Tokens is { } tk) tokens = (tokens ?? StatsTokens.Zero).Plus(tk);
            if (x.Calls is { } cl) calls = (calls ?? 0) + cl;
            if (x.Calls is not null || x.Est is not null) est = (est ?? 0) + (x.Est ?? 0);
            if (x.Images is { } im) images = (images ?? 0) + im;
            if (x.Runs is { } rn) runs = (runs ?? 0) + rn;
        }
        if (est == 0 && images > 0) est = null;   // nur Bilder
        return new StatsRankRow("", name, share, answers, tokens, tokens is null ? null : StatsMath.Cache(tokens), calls, est, images, runs, null);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Kopf

    /// <summary>„‹Name› (‹Tage›)“; ist der Name schon die Tage (from/to, B), nur die Tage.</summary>
    private static string RangeText(StatsRange r)
    {
        var days = r.From == r.To ? StatsAnswerText.Day(r.From) : $"{StatsAnswerText.Day(r.From)} bis {StatsAnswerText.Day(r.To)}";
        return r.Label == days ? days : $"{r.Label} ({days})";
    }

    /// <summary>Die aufgelösten Filter mit Namen aus Known; „keiner“ ohne Filter.</summary>
    private static string FilterText(StatsFilter f, StatsKnown known)
    {
        static string V(string? v) => StatsAnswerText.FilterValue(v);   // jeder Wert einzeln gekürzt, alle Filter bleiben sichtbar
        var parts = new List<string>();
        if (f.Folder is { } folder)
        {
            var project = known.Projects.FirstOrDefault(p => StatsFilter.FolderKey(p.Folder) == folder);
            parts.Add(project.Folder is null ? "Projekt " + V(folder) : $"Projekt {V(project.Name)} ({V(project.Folder)})");
        }
        if (f.SessionId is { } session) parts.Add("Sitzung " + V(session));
        if (f.Model is { } model)
        {
            var name = known.Models.FirstOrDefault(m => string.Equals(m.Id, model, StringComparison.Ordinal)).Name;
            parts.Add(name is null || name == model ? "Modell " + V(model) : $"Modell {V(name)} ({V(model)})");
        }
        if (f.Effort is { } effort) parts.Add("Effort " + V(effort));
        if (f.AgentType is { } agentType) parts.Add("Agentenart " + V(agentType));
        if (f.Who == StatsWho.Main) parts.Add("nur Hauptsitzungen");
        else if (f.Who == StatsWho.Agents) parts.Add("nur Agenten");
        return parts.Count == 0 ? "keiner" : string.Join("; ", parts);
    }

    /// <summary>Stand im Kopf: gezählt bis startedAt; vorläufig; ohne Stand die jüngste gezählte Antwort; dazu der alte
    /// Stand mit Grund, wenn EnsureFresh nicht frisch meldet.</summary>
    private static string StandText(StatsStand? stand, StatsFreshness? freshness, DateTimeOffset? lastAnswer)
    {
        string text;
        if (stand is null) text = StatsMcpTexts.StandUnknown(lastAnswer);
        else if (!stand.Complete)
            text = stand.StartedAt is { } s ? StatsMcpTexts.CountedUntil(s) + "; " + StatsMcpTexts.Provisional : StatsMcpTexts.Provisional;
        else text = stand.StartedAt is { } started ? StatsMcpTexts.CountedUntil(started) : StatsMcpTexts.StandUnknown(lastAnswer);
        if (freshness is { Fresh: false })
            text += "; " + StatsMcpTexts.OldStand(string.IsNullOrWhiteSpace(freshness.Reason) ? StatsMcpTexts.UnknownReason : freshness.Reason);
        return text;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Bausteine

    /// <summary>Ergebnis eines Aufrufs: Text, Zahl der Tabellenzeilen (Protokoll) und bei einem Fehler sein Typ.</summary>
    private sealed record Reply(string Text, int Rows, string? ErrorType)
    {
        public static Reply Fail(string type, string text) => new(text, 0, type);
    }

    private static Request? Fail(string type, string? text, out Reply? failure)
    {
        failure = Reply.Fail(type, text ?? StatsMcpTexts.InternalError);
        return null;
    }

    private static Reply Page(StatsHeader header, IReadOnlyList<string> columns, List<IReadOnlyList<string>> rows, IReadOnlyList<string> notes,
        Func<int, IReadOnlyList<string>?, IReadOnlyList<string>>? restLine = null, bool lastRowIsRest = false) =>
        new(StatsAnswerText.Table(header, columns, rows, notes, restLine, lastRowIsRest), rows.Count, null);

    private static Reply ReadFailure(StatsReadProblem? problem, long version) => problem switch
    {
        StatsReadProblem.Missing => Reply.Fail(nameof(StatsReadProblem.Missing), StatsMcpTexts.Missing),
        StatsReadProblem.OtherVersion => Reply.Fail(nameof(StatsReadProblem.OtherVersion), StatsMcpTexts.OtherVersion(version)),
        StatsReadProblem.Busy => Reply.Fail(nameof(StatsReadProblem.Busy), StatsMcpTexts.Busy),
        _ => Reply.Fail(nameof(StatsReadProblem.Broken), StatsMcpTexts.Broken),
    };

    /// <summary>Ein Wert aus einer festen Liste (klein geschrieben), sonst die Meldung mit den erlaubten Werten.</summary>
    private static bool TryValue(McpArgs args, string field, string fallback, string[] allowed, string allowedText, out string value, out string? error)
    {
        var text = Trimmed(args.Text(field));
        value = text?.ToLowerInvariant() ?? fallback;
        error = text is not null && !allowed.Contains(value) ? StatsTexts.UnknownValue(field, text, allowedText) : null;
        return error is null;
    }

    private static StatsArea AreaOf(string area) => area switch
    {
        "projects" => StatsArea.Projects,
        "sessions" => StatsArea.Sessions,
        "models" => StatsArea.Models,
        "efforts" => StatsArea.Efforts,
        "model_effort" => StatsArea.ModelEffort,
        "agents" => StatsArea.Agents,
        "tools" => StatsArea.Tools,
        "mcp" => StatsArea.Mcp,
        "skills" => StatsArea.Skills,
        _ => StatsArea.Files,
    };

    private static bool IsDate(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string[] Values(string list) => list.Split(", ", StringSplitOptions.RemoveEmptyEntries);

    private static string N(long? value) => value is { } v ? StatsAnswerText.Number(v) : Dash;

    private static string P(decimal? value) => StatsAnswerText.Percent(value);

    private void Log(string line)
    {
        try
        {
            _context.Log(line);
        }
        catch (Exception)
        {
            // Ein Fehler beim Protokollieren darf keine Antwort an Claude verhindern.
        }
    }
}
