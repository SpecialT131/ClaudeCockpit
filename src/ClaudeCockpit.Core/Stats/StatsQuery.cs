// StatsQuery.cs – Abfragen der Statistik für Claude (MCP) auf stats.db, mit denselben Zahlen wie der Bereich „Statistik“ der Zentrale
// Zweck: Überblick, Ranglisten je Bereich, Verlauf und Vergleich für die Werkzeuge des Servers cockpit-statistik, dazu was
//        die Statistik kennt (Projekte, Sitzungen, Modelle), ihre Tage und die jüngste gezählte Antwort. Liest nur, in der
//        Lese-Transaktion des Aufrufers; keine Parameterlisten, keine Temp-Tabellen.
// Stand: 2026-12-02
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

public static class StatsQuery
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 100;

    /// <summary>Höchstens so viele Zeilen hat ein Verlauf; darüber kommt die Meldung <see cref="StatsTexts.SeriesTooLong"/>.</summary>
    public const int MaxSeriesRows = 400;

    private const string ProjectMark = "\u0001";   // Gruppe „Projekt“ im Verlauf, bis der Name feststeht

    private static readonly string[] Sorts = ["share", "answers", "tokens", "calls", "est", "name"];
    private static readonly string[] Steps = ["day", "week", "month"];
    private static readonly string[] Splits = ["none", "model", "project", "who", "effort", "agent"];

    // ------------------------------------------------------------------ öffentlich

    /// <summary>Überblick über Umfang (Filter) und Zeitraum.</summary>
    public static StatsSummary Summary(SqliteConnection c, SqliteTransaction t, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, DateOnly recentFrom)
    {
        Require(c, t, r, f, models);
        _ = recentFrom;   // gleiche Form wie die übrigen Abfragen; ≈ kommt im Überblick nicht vor
        return SummaryOf(c, t, Scope.Load(c, t, f), r, f, models);
    }

    /// <summary>Rangliste eines Bereichs, sortiert nach <paramref name="sort"/> (<see cref="StatsTexts.SortValues"/>), gekürzt auf
    /// <paramref name="limit"/> (1–100) mit dem Rest als einer Zeile.</summary>
    public static StatsRanking Ranking(SqliteConnection c, SqliteTransaction t, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, DateOnly recentFrom, StatsArea area, string sort, int limit)
    {
        Require(c, t, r, f, models);
        RequireRanking(area, sort, limit);
        var rows = Full(c, t, Scope.Load(c, t, f), r, f, models, recentFrom, area, sort, out var notes);
        if (rows.Count <= limit) return new StatsRanking(rows, 0, null, notes);
        var rest = rows.GetRange(limit, rows.Count - limit);
        return new StatsRanking(rows.GetRange(0, limit), rest.Count, SumRows(StatsTexts.Rest(rest.Count), rest), notes);
    }

    /// <summary>Verlauf: je Schritt (<see cref="StatsTexts.StepValues"/>) und Gruppe (<see cref="StatsTexts.SplitValues"/>).</summary>
    public static StatsSeries Series(SqliteConnection c, SqliteTransaction t, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, DateOnly recentFrom, string step, string split)
    {
        Require(c, t, r, f, models);
        _ = recentFrom;
        if (!Steps.Contains(step, StringComparer.Ordinal)) throw new ArgumentOutOfRangeException(nameof(step), step, StatsTexts.StepValues);
        if (!Splits.Contains(split, StringComparer.Ordinal)) throw new ArgumentOutOfRangeException(nameof(split), split, StatsTexts.SplitValues);
        var scope = Scope.Load(c, t, f);
        decimal whole = 0;
        var firstOfFolder = new Dictionary<string, int>(StringComparer.Ordinal);
        var cells = new Dictionary<(int Start, bool Fixed, string Group), SeriesAcc>();   // Fixed: feste Gruppe (Text der Ausgabe), sonst Wert aus den Daten
        ReadAnswers(c, t, scope, r, f, a =>
        {
            var folder = scope.Sessions[a.S].Folder;
            if (folder is not null && (!firstOfFolder.TryGetValue(folder, out var first) || a.S < first)) firstOfFolder[folder] = a.S;
            var start = StepStart(step, DateOnly.FromDayNumber(a.Day)).DayNumber;
            var (isFixed, group) = a.Weight is null ? (true, StatsTexts.SeriesUnknown) : split switch
            {
                "model" => (false, a.Model),
                "project" => folder is null ? (true, StatsTexts.NoFolder) : (false, ProjectMark + folder),
                "who" => (true, a.InAgent ? StatsTexts.SeriesAgents : StatsTexts.SeriesMain),
                "effort" => a.Effort.Length == 0 ? (true, StatsTexts.NoEffort) : (false, a.Effort),
                "agent" => a.InAgent ? (a.AgentType.Length == 0 ? (true, StatsTexts.NoAgentType) : (false, a.AgentType)) : (true, StatsTexts.SeriesMain),
                _ => (true, StatsTexts.SeriesAll),
            };
            if (!cells.TryGetValue((start, isFixed, group), out var x)) cells[(start, isFixed, group)] = x = new SeriesAcc();
            x.Answers++;
            x.Tokens += a.Total;
            if (a.Weight is { } w)
            {
                x.Weight += w;
                whole += w;
            }
            else x.Unknown = true;
        });
        if (cells.Count > MaxSeriesRows) return new StatsSeries([], [StatsTexts.SeriesTooLong(step)]);

        // Gruppe „Projekt“: cwd der ersten Sitzung (nach Stelle) je Ordner unter den Sitzungen, die erscheinen (wie projects).
        string Label(string group) => group.StartsWith(ProjectMark, StringComparison.Ordinal)
            ? scope.Sessions[firstOfFolder[group[ProjectMark.Length..]]].Cwd ?? group[ProjectMark.Length..]
            : group;
        var rows = cells
            .Select(e => (e.Key.Start, e.Key.Fixed, Group: e.Key.Fixed ? e.Key.Group : Label(e.Key.Group), e.Value))
            .OrderBy(e => e.Start)
            .ThenBy(e => e.Value.Unknown ? 1 : 0)
            .ThenByDescending(e => e.Value.Weight)
            .ThenBy(e => e.Group, StringComparer.Ordinal)
            .ThenBy(e => e.Fixed ? 0 : 1)
            .Select(e => new StatsSeriesRow(DateOnly.FromDayNumber(e.Start), e.Group, e.Value.Answers, e.Value.Tokens,
                e.Value.Unknown ? null : StatsMath.Share(e.Value.Weight, whole)))
            .ToList();
        return new StatsSeries(rows, []);
    }

    /// <summary>Vergleich der Zeiträume <paramref name="r"/> (A) und <paramref name="b"/> (B). Mit Bereich: beide Ranglisten
    /// ungekürzt, verbunden über den Schlüssel, nach A, dann B, danach gekürzt. Ohne Bereich: eine Zeile „alle“ aus den
    /// Überblicken (Antworten, Token und Cache der bekannten Antworten).</summary>
    public static StatsComparison Compare(SqliteConnection c, SqliteTransaction t, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, DateOnly recentFrom, StatsRange b, StatsArea? area, string sort, int limit)
    {
        Require(c, t, r, f, models);
        ArgumentNullException.ThrowIfNull(b);
        var scope = Scope.Load(c, t, f);
        if (area is not { } ar)
        {
            var sa = SummaryOf(c, t, scope, r, f, models);
            var sb = SummaryOf(c, t, scope, b, f, models);
            return new StatsComparison([("", StatsTexts.SeriesAll, TotalRow(sa), TotalRow(sb))], 0, Union(sa.Notes, sb.Notes));
        }
        RequireRanking(ar, sort, limit);
        var rowsA = Full(c, t, scope, r, f, models, recentFrom, ar, sort, out var notesA);
        var rowsB = Full(c, t, scope, b, f, models, recentFrom, ar, sort, out var notesB);
        var inB = new Dictionary<string, StatsRankRow>(StringComparer.Ordinal);
        foreach (var y in rowsB) inB.TryAdd(y.Key, y);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var joined = new List<(string Key, string Name, StatsRankRow? A, StatsRankRow? B)>();
        foreach (var x in rowsA)
        {
            if (!seen.Add(x.Key)) continue;
            joined.Add((x.Key, x.Name, x, inB.TryGetValue(x.Key, out var y) ? y : ZeroOf(x)));
        }
        foreach (var y in rowsB)
        {
            if (seen.Add(y.Key)) joined.Add((y.Key, y.Name, ZeroOf(y), y));
        }
        var notes = Union(notesA, notesB);
        if (joined.Count <= limit) return new StatsComparison(joined, 0, notes);
        var rest = joined.GetRange(limit, joined.Count - limit);
        var name = StatsTexts.Rest(rest.Count);
        var shown = joined.GetRange(0, limit);
        shown.Add(("", name, SumRows(name, rest.Select(x => x.A!).ToList()), SumRows(name, rest.Select(x => x.B!).ToList())));
        return new StatsComparison(shown, rest.Count, notes);
    }

    /// <summary>Was die Statistik kennt: Projekte aus sessions.cwd je FolderKey (cwd der ersten Sitzung
    /// nach id, Name = letzter Ordnerteil), alle Sitzungskennungen, Modelle aus answers (Name aus ModelWeights, sonst Kennung).</summary>
    public static StatsKnown Known(SqliteConnection c, SqliteTransaction t)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(t);
        var projects = new List<(string Folder, string Name)>();
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var ids = new List<string>();
        var idSet = new HashSet<string>(StringComparer.Ordinal);   // klein geschrieben: eine Sitzung in zwei Schreibweisen zählt einmal (Scope.Load)
        using (var cmd = Command(c, t, "SELECT sid, cwd FROM sessions ORDER BY id;"))
        using (var rd = cmd.ExecuteReader())
        {
            while (rd.Read())
            {
                var sid = rd.IsDBNull(0) ? "" : rd.GetString(0);
                if (sid.Length > 0 && idSet.Add(sid.ToLowerInvariant())) ids.Add(sid);
                var cwd = rd.IsDBNull(1) ? null : rd.GetString(1);
                if (StatsFilter.FolderKey(cwd) is { } key && folders.Add(key)) projects.Add((cwd!, StatsFilter.FolderName(cwd)));
            }
        }
        var models = new List<(string Id, string Name)>();
        using (var cmd = Command(c, t, "SELECT DISTINCT model FROM answers;"))
        using (var rd = cmd.ExecuteReader())
        {
            while (rd.Read())
            {
                var id = rd.IsDBNull(0) ? "" : rd.GetString(0);
                if (id.Length > 0) models.Add((id, ModelName(id)));
            }
        }
        models.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
        return new StatsKnown(projects, ids, models);
    }

    /// <summary>Erster und letzter Tag mit gezählten Antworten (null ohne Antworten).</summary>
    public static (DateOnly? First, DateOnly? Last) Days(SqliteConnection c, SqliteTransaction t)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(t);
        using var cmd = Command(c, t, "SELECT min(day), max(day) FROM answers WHERE model <> '';");
        using var rd = cmd.ExecuteReader();
        if (!rd.Read() || rd.IsDBNull(0) || rd.IsDBNull(1)) return (null, null);
        return (DayOf(rd.GetInt64(0)), DayOf(rd.GetInt64(1)));
    }

    /// <summary>Zeit der jüngsten gezählten Antwort = max(sessions.last_at) als UTC; null ohne Sitzung oder ohne Zeit.</summary>
    public static DateTimeOffset? LastAnswerAt(SqliteConnection c, SqliteTransaction t)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(t);
        using var cmd = Command(c, t, "SELECT max(last_at) FROM sessions;");
        return cmd.ExecuteScalar() is long ticks ? new DateTimeOffset(Math.Clamp(ticks, 0, DateTime.MaxValue.Ticks), TimeSpan.Zero) : null;
    }

    /// <summary>Beginn des Schritts eines Tags: der Tag, der Montag seiner Woche oder der Erste seines Monats.</summary>
    public static DateOnly StepStart(string step, DateOnly day) => step switch
    {
        "week" => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        "month" => new DateOnly(day.Year, day.Month, 1),
        _ => day,
    };

    // ------------------------------------------------------------------ Überblick

    private static StatsSummary SummaryOf(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models)
    {
        var total = new Acc();
        var known = new Acc();
        decimal mainWeight = 0, agentWeight = 0;
        long agentAnswers = 0;
        var unknown = new Dictionary<string, long>(StringComparer.Ordinal);
        var seen = new HashSet<int>();
        ReadAnswers(c, t, scope, r, f, a =>
        {
            total.Add(a);
            seen.Add(a.S);
            if (a.InAgent) agentAnswers++;
            if (a.Weight is { } w)
            {
                known.Add(a);
                if (a.InAgent) agentWeight += w;
                else mainWeight += w;
            }
            else unknown[a.Model] = unknown.GetValueOrDefault(a.Model) + 1;
        });
        var bezug = total.Weight;
        decimal? mainShare = total.Answers > 0 ? StatsMath.Share(mainWeight, bezug) : null;
        decimal? agentShare = total.Answers > 0 ? StatsMath.Share(agentWeight, bezug) : null;

        var notes = new List<string>();
        decimal? baselineShare = null, contextPercent = null;
        long? baselineAvg = null, baselineMax = null, contextMax = null;
        if (StatsMatrix.PartialNote(StatsArea.Context, f) is { } missing) notes.Add(missing);
        else if (seen.Count > 0)
        {
            var ctx = ReadContext(c, t, scope, r);
            decimal weighted = 0, baselineSum = 0;
            long requests = 0;
            var withBaseline = 0;
            int? top = null;
            long topMax = 0;
            foreach (var s in seen.Order())   // Sitzungen, die erscheinen, in ihrer Folge (Gleichstand beim Kontext: die erste)
            {
                var session = scope.Sessions[s];
                var cx = ctx.GetValueOrDefault(s);
                if (StatsMath.BaselineShare(session.Baseline, cx.Requests, cx.Sum) is { } share)
                {
                    weighted += share * cx.Requests;
                    requests += cx.Requests;
                }
                if (session.Baseline is { } bl)
                {
                    baselineSum += bl;
                    withBaseline++;
                    if (baselineMax is null || bl > baselineMax) baselineMax = bl;
                }
                if (cx.Max > 0 && (top is null || cx.Max > topMax))
                {
                    top = s;
                    topMax = cx.Max;
                }
            }
            if (requests > 0) baselineShare = weighted / requests;
            if (withBaseline > 0) baselineAvg = (long)Math.Round(baselineSum / withBaseline, MidpointRounding.AwayFromZero);
            if (top is { } ts)
            {
                contextMax = topMax;
                var main = MainModel(c, t, scope.Sessions[ts]);
                if (StatsMath.WindowOf(main is null ? null : StatsMath.CatalogOf(main, models)) is { } window)
                    contextPercent = topMax * 100m / window;
            }
        }
        var unknownList = unknown.Select(e => (e.Key, e.Value))
            .OrderByDescending(e => e.Value).ThenBy(e => e.Key, StringComparer.Ordinal).ToList();
        return new StatsSummary(total.Answers, agentAnswers, known.Tokens, mainShare, agentShare, StatsMath.Cache(known.Tokens),
            baselineShare, baselineAvg, baselineMax, contextMax, contextPercent, unknownList, notes);
    }

    // ------------------------------------------------------------------ Ranglisten

    /// <summary>Alle Zeilen eines Bereichs in ihrer Folge (ungekürzt) samt Hinweisen; Matrix-Meldung → keine Zeilen.</summary>
    private static List<StatsRankRow> Full(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, DateOnly recentFrom, StatsArea area, string sort, out List<string> notes)
    {
        notes = [];
        if (StatsMatrix.Check(area, f) is { } refusal)
        {
            notes.Add(refusal);
            return [];
        }
        return area switch
        {
            StatsArea.Tools or StatsArea.Mcp or StatsArea.Skills or StatsArea.Files =>
                Sorted(EstRows(c, t, scope, r, f, recentFrom, area), EstOrder(sort, notes)),
            StatsArea.ModelEffort => PairRows(c, t, scope, r, f, models, sort, notes),
            _ => Sorted(ExactRows(c, t, scope, r, f, area, notes), ExactOrder(sort, notes)),
        };
    }

    private static List<StatsRankRow> ExactRows(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f,
        StatsArea area, List<string> notes)
    {
        if (area is not (StatsArea.Projects or StatsArea.Sessions or StatsArea.Models or StatsArea.Efforts or StatsArea.Agents))
            throw new ArgumentOutOfRangeException(nameof(area), area, null);
        decimal bezug = 0;
        var groups = new Dictionary<string, Acc>(StringComparer.Ordinal);
        var firstSession = new Dictionary<string, int>(StringComparer.Ordinal);
        ReadAnswers(c, t, scope, r, f, a =>
        {
            if (a.Weight is { } w) bezug += w;
            if (area == StatsArea.Agents && !a.InAgent) return;
            var key = area switch
            {
                StatsArea.Projects => scope.Sessions[a.S].Folder ?? "",
                StatsArea.Sessions => scope.Sessions[a.S].Sid,
                StatsArea.Models => a.Model,
                StatsArea.Efforts => a.Effort,
                _ => a.AgentType,
            };
            if (!groups.TryGetValue(key, out var acc)) groups[key] = acc = new Acc();
            acc.Add(a);
            if (!firstSession.TryGetValue(key, out var first) || a.S < first) firstSession[key] = a.S;
        });

        Dictionary<string, long>? runs = null;
        if (area == StatsArea.Agents)
        {
            if (StatsMatrix.PartialNote(StatsArea.Agents, f) is { } note) notes.Add(note);
            else if (f.Who != StatsWho.Main)
            {
                runs = ReadRuns(c, t, scope, r, f);
                foreach (var type in runs.Keys)
                    if (!groups.ContainsKey(type)) groups[type] = new Acc { HasWeight = true };   // nur Läufe: Anteil 0 (Seite)
            }
        }

        var rows = new List<StatsRankRow>(groups.Count);
        foreach (var (key, acc) in groups)
        {
            string name;
            string? extra = null;
            long? runCount = null;
            switch (area)
            {
                case StatsArea.Projects:
                    var cwd = scope.Sessions[firstSession[key]].Cwd;
                    name = key.Length == 0 ? StatsTexts.NoFolder : StatsFilter.FolderName(cwd) is { Length: > 0 } n ? n : StatsTexts.NoFolder;
                    extra = cwd;
                    break;
                case StatsArea.Sessions:
                    name = StatsTexts.SessionName(key);
                    extra = scope.Sessions[firstSession[key]].Cwd;
                    break;
                case StatsArea.Models:
                    name = ModelName(key);
                    break;
                case StatsArea.Efforts:
                    name = key.Length == 0 ? StatsTexts.NoEffort : key;
                    break;
                default:
                    name = key.Length == 0 ? StatsTexts.NoAgentType : key;
                    if (runs is not null) runCount = runs.GetValueOrDefault(key);
                    break;
            }
            rows.Add(ExactRow(key, name, acc, bezug, runCount, extra));
        }
        return rows;
    }

    /// <summary>model_effort: Zeilen je Modell in der Folge nach <paramref name="sort"/>, darin die Efforts in der Folge der Spalten
    /// der Seite (pair: Efforts des Katalogs zuerst für die Modelle in der Folge byUse, dann des ganzen Katalogs, Übrige nach
    /// Zeichen, '' zuletzt).</summary>
    private static List<StatsRankRow> PairRows(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f,
        IReadOnlyList<StatsModelInfo> models, string sort, List<string> notes)
    {
        decimal bezug = 0;
        var byModel = new Dictionary<string, Acc>(StringComparer.Ordinal);
        var pairs = new Dictionary<(string Model, string Effort), Acc>();
        var present = new HashSet<string>(StringComparer.Ordinal);
        ReadAnswers(c, t, scope, r, f, a =>
        {
            if (a.Weight is { } w) bezug += w;
            if (!byModel.TryGetValue(a.Model, out var m)) byModel[a.Model] = m = new Acc();
            m.Add(a);
            if (!pairs.TryGetValue((a.Model, a.Effort), out var p)) pairs[(a.Model, a.Effort)] = p = new Acc();
            p.Add(a);
            present.Add(a.Effort);
        });
        var modelRows = byModel.Select(e => ExactRow(e.Key, ModelName(e.Key), e.Value, bezug, null, null)).ToList();

        // Spalten wie die Seite: die Folge der Modelle dort ist immer byUse.
        var columns = new List<string>();
        void Take(IReadOnlyList<string>? efforts)
        {
            if (efforts is null) return;
            foreach (var e in efforts)
                if (!string.IsNullOrEmpty(e) && present.Contains(e) && !columns.Contains(e, StringComparer.Ordinal)) columns.Add(e);
        }
        foreach (var row in Sorted(modelRows, StatsMath.ByUse)) Take(StatsMath.CatalogOf(row.Key, models)?.Efforts);
        foreach (var m in models) Take(m?.Efforts);
        columns.AddRange(present.Where(e => e.Length > 0 && !columns.Contains(e, StringComparer.Ordinal)).OrderBy(e => e, StringComparer.Ordinal));
        if (present.Contains("")) columns.Add("");

        var rows = new List<StatsRankRow>(pairs.Count);
        foreach (var model in Sorted(modelRows, ExactOrder(sort, notes)))
        {
            foreach (var effort in columns)
            {
                if (!pairs.TryGetValue((model.Key, effort), out var acc)) continue;
                rows.Add(ExactRow(model.Key + "\u0000" + effort, model.Name, acc, bezug, null, effort.Length == 0 ? StatsTexts.NoEffort : effort));
            }
        }
        return rows;
    }

    private static List<StatsRankRow> EstRows(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f,
        DateOnly recentFrom, StatsArea area)
    {
        var kind = area switch
        {
            StatsArea.Tools => "tool",
            StatsArea.Mcp => "mcp",
            StatsArea.Skills => "skill",
            _ => "file",
        };
        var groups = new Dictionary<string, EstAcc>(StringComparer.Ordinal);
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in ReadTools(c, t, scope, r, f, recentFrom))
        {
            if (!string.Equals(row.Kind, kind, StringComparison.Ordinal)) continue;
            var key = row.Key;
            if (area == StatsArea.Files)
            {
                key = (scope.Sessions[row.S].Folder ?? "") + "\u0000" + row.Key;
                paths.TryAdd(key, row.Key);
            }
            else if (area == StatsArea.Mcp)
            {
                var at = row.Key.LastIndexOf('/');
                key = at > 0 ? row.Key[..at] : row.Key;
            }
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new EstAcc();
            g.Calls += row.Calls;
            g.Est += row.Est;
            g.Images += row.Images;
            if (row.ByUser) g.UserCalls += row.Calls;
            if (area == StatsArea.Mcp) (g.Tools ??= new HashSet<string>(StringComparer.Ordinal)).Add(row.Key);
        }
        long sum = 0;
        foreach (var g in groups.Values) sum += g.Est;
        var rows = new List<StatsRankRow>(groups.Count);
        foreach (var (key, g) in groups)
        {
            switch (area)
            {
                case StatsArea.Skills:
                    var onlyUser = g.Calls > 0 && g.UserCalls >= g.Calls;
                    rows.Add(EstRow(key, onlyUser ? "/" + key : key, g, sum, g.UserCalls > 0 ? Digits(g.UserCalls) : null));
                    break;
                case StatsArea.Mcp:
                    rows.Add(EstRow(key, key, g, sum, Digits(g.Tools?.Count ?? 0)));
                    break;
                case StatsArea.Files:
                    var path = paths[key];
                    var cut = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
                    rows.Add(EstRow(key, cut < 0 ? path : path[(cut + 1)..], g, sum, path));
                    break;
                default:
                    rows.Add(EstRow(key, key, g, sum, null));
                    break;
            }
        }
        return rows;
    }

    private static Comparison<StatsRankRow> ExactOrder(string sort, List<string> notes)
    {
        switch (sort)
        {
            case "answers": return (a, b) => Then(b.Answers.CompareTo(a.Answers), StatsMath.ByUse(a, b));
            case "tokens": return (a, b) => Then((b.Tokens?.Total ?? 0).CompareTo(a.Tokens?.Total ?? 0), StatsMath.ByUse(a, b));
            case "name": return StatsMath.ByName;
            case "calls" or "est": AddOnce(notes, StatsTexts.SortNotApplicable(sort)); return StatsMath.ByUse;
            default: return StatsMath.ByUse;
        }
    }

    private static Comparison<StatsRankRow> EstOrder(string sort, List<string> notes)
    {
        switch (sort)
        {
            case "calls": return (a, b) => Then((b.Calls ?? 0).CompareTo(a.Calls ?? 0), StatsMath.ByEst(a, b));
            case "name": return StatsMath.ByName;
            case "answers": AddOnce(notes, StatsTexts.SortNotApplicable(sort)); return StatsMath.ByEst;
            default: return StatsMath.ByEst;   // share, est und tokens (≈ Token) – dieselbe Folge
        }
    }

    private static int Then(int first, int second) => first != 0 ? first : second;

    /// <summary>Stabile Sortierung (wie Array.prototype.sort der Seite).</summary>
    private static List<StatsRankRow> Sorted(List<StatsRankRow> rows, Comparison<StatsRankRow> order) =>
        rows.Order(Comparer<StatsRankRow>.Create(order)).ToList();

    private static StatsRankRow ExactRow(string key, string name, Acc acc, decimal bezug, long? runs, string? extra) =>
        new(key, name, acc.HasWeight ? StatsMath.Share(acc.Weight, bezug) : null, acc.Answers, acc.Tokens, StatsMath.Cache(acc.Tokens),
            null, null, null, runs, extra);

    /// <summary>Geschätzte Zeile wie estRow der Seite: reine Bilder (≈ 0, Bilder &gt; 0) ohne ≈.</summary>
    private static StatsRankRow EstRow(string key, string name, EstAcc g, long sum, string? extra) =>
        new(key, name, StatsMath.Share(g.Est, sum), 0, null, null, g.Calls, g.Est == 0 && g.Images > 0 ? null : g.Est, g.Images, null, extra);

    /// <summary>Summe mehrerer Zeilen als eine Zeile (Rest): Anteile, Antworten, Token, Aufrufe, ≈, Bilder und Läufe addiert.</summary>
    private static StatsRankRow SumRows(string name, IReadOnlyList<StatsRankRow> rows)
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

    /// <summary>Gegenstück einer Zeile, die im anderen Zeitraum fehlt: alles 0, unbekanntes bleibt unbekannt.</summary>
    private static StatsRankRow ZeroOf(StatsRankRow x) =>
        new(x.Key, x.Name, x.Share is null ? null : 0m, 0, x.Tokens is null ? null : StatsTokens.Zero, null,
            x.Calls is null ? null : 0, x.Calls is null && x.Est is null ? null : 0, x.Images is null ? null : 0,
            x.Runs is null ? null : 0, x.Extra);

    private static StatsRankRow TotalRow(StatsSummary s) =>
        new("", StatsTexts.SeriesAll, null, s.Answers, s.Tokens, s.Cache, null, null, null, null, null);

    // ------------------------------------------------------------------ Lesen

    /// <summary>Jede gezählte Antwort im Zeitraum, gefiltert in C#, an <paramref name="each"/>.</summary>
    private static void ReadAnswers(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f, Action<Answer> each)
    {
        var rates = new Dictionary<(string, int), WeightRates?>();
        using var cmd = Command(c, t, $"SELECT session, day, in_agent, agent_type, model, tier, effort, input, w5, w1h, read, out FROM answers{DayWhere(r)};", r);
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            if (!scope.IndexOf.TryGetValue(rd.GetInt64(0), out var s) || !scope.Mask[s]) continue;
            var inAgent = rd.GetInt64(2) != 0;
            if (f.Who == StatsWho.Main && inAgent) continue;
            if (f.Who == StatsWho.Agents && !inAgent) continue;
            if (f.AgentType is not null && !inAgent) continue;
            var model = rd.GetString(4);
            if (model.Length == 0) continue;   // ohne echtes Modell zählt nichts (Seite)
            if (f.Model is not null && !string.Equals(model, f.Model, StringComparison.Ordinal)) continue;
            var agentType = rd.GetString(3);
            if (f.AgentType is not null && !string.Equals(agentType, f.AgentType, StringComparison.OrdinalIgnoreCase)) continue;
            var effort = rd.GetString(6);
            if (f.Effort is not null && !string.Equals(effort, f.Effort, StringComparison.OrdinalIgnoreCase)) continue;
            var tier = rd.GetInt32(5) == 1 ? 1 : 0;
            if (!rates.TryGetValue((model, tier), out var rate))
                rates[(model, tier)] = rate = ModelWeights.Find(model) is { } mw ? StatsMath.Rates(mw, tier) : null;
            long input = rd.GetInt64(7), w5 = rd.GetInt64(8), w1h = rd.GetInt64(9), read = rd.GetInt64(10), outp = rd.GetInt64(11);
            each(new Answer(s, (int)rd.GetInt64(1), inAgent, agentType, model, effort, input, w5, w1h, read, outp,
                rate is null ? null : StatsMath.WeightWith(rate, input, w5, w1h, read, outp)));
        }
    }

    /// <summary>Kontext der Hauptsitzung je Sitzung im Zeitraum: Anfragen, Summe, Höchstwert.</summary>
    private static Dictionary<int, Ctx> ReadContext(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r)
    {
        var map = new Dictionary<int, Ctx>();
        using var cmd = Command(c, t, $"SELECT session, requests, ctx_sum, ctx_max FROM context{DayWhere(r)};", r);
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            if (!scope.IndexOf.TryGetValue(rd.GetInt64(0), out var s) || !scope.Mask[s]) continue;
            var x = map.GetValueOrDefault(s);
            map[s] = new Ctx(x.Requests + rd.GetInt64(1), x.Sum + rd.GetInt64(2), Math.Max(x.Max, rd.GetInt64(3)));
        }
        return map;
    }

    /// <summary>je Zeile von tools gerundet; bei „all“ Tage vor <paramref name="recentFrom"/> je
    /// Sitzung, Art, Schlüssel, agent und by_user zusammengefasst und dann gerundet (wie StatsStore.OverviewToolsSql).</summary>
    private static List<Tool> ReadTools(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f, DateOnly recentFrom)
    {
        var sql = r.All
            ? """
              SELECT session, kind, key, agent, by_user, sum(calls), sum(chars), sum(images)
              FROM tools GROUP BY session, CASE WHEN day >= $recent THEN day END, kind, key, agent, by_user;
              """
            : $"SELECT session, kind, key, agent, by_user, calls, chars, images FROM tools{DayWhere(r)};";
        var list = new List<Tool>();
        using var cmd = Command(c, t, sql, r);
        if (r.All) cmd.Parameters.AddWithValue("$recent", recentFrom.DayNumber);
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            if (!scope.IndexOf.TryGetValue(rd.GetInt64(0), out var s) || !scope.Mask[s]) continue;
            var key = rd.GetString(2);
            if (key.Length == 0) continue;
            var agent = rd.GetInt64(3) != 0;
            if (f.Who == StatsWho.Main && agent) continue;
            if (f.Who == StatsWho.Agents && !agent) continue;
            list.Add(new Tool(s, rd.GetString(1), key, rd.GetInt64(4) != 0, rd.GetInt64(5), StatsMath.Estimate(rd.GetInt64(6)), rd.GetInt64(7)));
        }
        return list;
    }

    /// <summary>Läufe je Agentenart im Zeitraum.</summary>
    private static Dictionary<string, long> ReadRuns(SqliteConnection c, SqliteTransaction t, Scope scope, StatsRange r, StatsFilter f)
    {
        var map = new Dictionary<string, long>(StringComparer.Ordinal);
        using var cmd = Command(c, t, $"SELECT session, agent_type, runs FROM runs{DayWhere(r)};", r);
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            if (!scope.IndexOf.TryGetValue(rd.GetInt64(0), out var s) || !scope.Mask[s]) continue;
            var type = rd.GetString(1);
            if (f.AgentType is not null && !string.Equals(type, f.AgentType, StringComparison.OrdinalIgnoreCase)) continue;
            map[type] = map.GetValueOrDefault(type) + rd.GetInt64(2);
        }
        return map;
    }

    /// <summary>Meistgenutztes Hauptmodell einer Sitzung über die ganze Sitzung (mainModel der Seite: usage „all“/„main“ samt aller
    /// Tage, Gleichstand nach Kennung); gelesen nur für die eine Sitzung über den Primärschlüssel von usage.</summary>
    private static string? MainModel(SqliteConnection c, SqliteTransaction t, Session session)
    {
        var per = new Dictionary<string, long>(StringComparer.Ordinal);
        using (var cmd = Command(c, t, "SELECT model, sum(answers) FROM usage WHERE session = $s AND kind = 'all' AND key = 'main' GROUP BY model;"))
        {
            var p = cmd.Parameters.Add("$s", SqliteType.Integer);
            foreach (var id in session.Ids)
            {
                p.Value = id;
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    var model = rd.GetString(0);
                    if (model.Length > 0) per[model] = per.GetValueOrDefault(model) + rd.GetInt64(1);
                }
            }
        }
        string? best = null;
        long most = 0;
        foreach (var (model, n) in per)
        {
            if (best is null || n > most || (n == most && string.CompareOrdinal(model, best) < 0))
            {
                best = model;
                most = n;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ Hilfen

    private static string DayWhere(StatsRange r) => r.All ? "" : r.OpenEnd ? " WHERE day >= $from" : " WHERE day >= $from AND day <= $to";

    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction t, string sql, StatsRange? r = null)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = t;
        cmd.CommandText = sql;
        if (r is { All: false })
        {
            cmd.Parameters.AddWithValue("$from", r.From.DayNumber);
            if (!r.OpenEnd) cmd.Parameters.AddWithValue("$to", r.To.DayNumber);
        }
        return cmd;
    }

    private static string ModelName(string id) => ModelWeights.Find(id)?.Name ?? id;

    private static string Digits(long n) => n.ToString(CultureInfo.InvariantCulture);

    private static DateOnly DayOf(long dayNumber) =>
        DateOnly.FromDayNumber((int)Math.Clamp(dayNumber, DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber));

    private static void AddOnce(List<string> notes, string note)
    {
        if (!notes.Contains(note, StringComparer.Ordinal)) notes.Add(note);
    }

    private static List<string> Union(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var list = new List<string>(a);
        foreach (var n in b) AddOnce(list, n);
        return list;
    }

    private static void Require(SqliteConnection c, SqliteTransaction t, StatsRange r, StatsFilter f, IReadOnlyList<StatsModelInfo> models)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(models);
    }

    private static void RequireRanking(StatsArea area, string sort, int limit)
    {
        if (area is StatsArea.Summary or StatsArea.Context) throw new ArgumentOutOfRangeException(nameof(area), area, "Kein Bereich einer Rangliste.");
        if (!Sorts.Contains(sort, StringComparer.Ordinal)) throw new ArgumentOutOfRangeException(nameof(sort), sort, StatsTexts.SortValues);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxLimit);
    }

    // ------------------------------------------------------------------ Typen

    /// <summary>Eine gezählte Antwort: Stelle der Sitzung, Tag, Agent, Art, Modell, Effort, Token, Gewicht (null = unbekannt).</summary>
    private readonly record struct Answer(int S, int Day, bool InAgent, string AgentType, string Model, string Effort,
        long Input, long W5, long W1h, long Read, long Out, decimal? Weight)
    {
        public long Total => Input + W5 + W1h + Read + Out;
    }

    private readonly record struct Ctx(long Requests, long Sum, long Max);

    private readonly record struct Tool(int S, string Kind, string Key, bool ByUser, long Calls, long Est, long Images);

    private sealed class Acc
    {
        public long Answers, Input, Write, Read, Out;
        public decimal Weight;
        public bool HasWeight;

        public StatsTokens Tokens => new(Input, Write, Read, Out);

        public void Add(in Answer a)
        {
            Answers++;
            Input += a.Input;
            Write += a.W5 + a.W1h;
            Read += a.Read;
            Out += a.Out;
            if (a.Weight is not { } w) return;
            Weight += w;
            HasWeight = true;
        }
    }

    private sealed class EstAcc
    {
        public long Calls, Est, Images, UserCalls;
        public HashSet<string>? Tools;
    }

    private sealed class SeriesAcc
    {
        public long Answers, Tokens;
        public decimal Weight;
        public bool Unknown;
    }

    /// <summary>Eine Sitzung (die erste Schreibweise ihrer Kennung) mit allen ids, die auf sie zeigen.</summary>
    private sealed class Session(string sid, string? cwd, long? baseline)
    {
        public string Sid { get; } = sid;
        public string? Cwd { get; } = cwd;
        public string? Folder { get; } = StatsFilter.FolderKey(cwd);
        public long? Baseline { get; } = baseline;
        public List<long> Ids { get; } = [];
    }

    /// <summary>Sitzungen in der Folge ihrer id (Kennung ohne Groß/klein doppelt → die erste, wie normalizeStats), die Stelle je id
    /// und die Maske des Umfangs.</summary>
    private sealed class Scope
    {
        public List<Session> Sessions { get; } = [];
        public Dictionary<long, int> IndexOf { get; } = [];
        public bool[] Mask { get; private set; } = [];

        public static Scope Load(SqliteConnection c, SqliteTransaction t, StatsFilter f)
        {
            var scope = new Scope();
            var byLower = new Dictionary<string, int>(StringComparer.Ordinal);
            using (var cmd = Command(c, t, "SELECT id, sid, cwd, baseline FROM sessions ORDER BY id;"))
            using (var rd = cmd.ExecuteReader())
            {
                while (rd.Read())
                {
                    var sid = rd.IsDBNull(1) ? "" : rd.GetString(1);
                    if (sid.Length == 0) continue;
                    var lower = sid.ToLowerInvariant();
                    if (!byLower.TryGetValue(lower, out var index))
                    {
                        index = scope.Sessions.Count;
                        var cwd = rd.IsDBNull(2) ? null : rd.GetString(2);
                        long? baseline = rd.IsDBNull(3) ? null : rd.GetInt64(3);
                        scope.Sessions.Add(new Session(sid, string.IsNullOrEmpty(cwd) ? null : cwd, baseline is >= 0 ? baseline : null));
                        byLower[lower] = index;
                    }
                    var id = rd.GetInt64(0);
                    scope.IndexOf[id] = index;
                    scope.Sessions[index].Ids.Add(id);
                }
            }
            var session = f.SessionId?.ToLowerInvariant();
            scope.Mask = scope.Sessions
                .Select(s => (f.Folder is null || string.Equals(s.Folder, f.Folder, StringComparison.Ordinal)) &&
                             (session is null || string.Equals(s.Sid.ToLowerInvariant(), session, StringComparison.Ordinal)))
                .ToArray();
            return scope;
        }
    }
}
