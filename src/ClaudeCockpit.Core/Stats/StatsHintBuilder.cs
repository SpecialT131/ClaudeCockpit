// StatsHintBuilder.cs – baut die Meldungen der Statistik-Hinweise
// Stand: 2026-12-01
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Stats;

public static class StatsHintBuilder
{
    private const char Separator = '\u001f';
    private const int MaxNames = 10;

    private const long WindowOneMillion = 1_000_000;
    private const long WindowTwoHundred = 200_000;

    private static readonly string[] BigPrefixes = ["claude-opus-4-6", "claude-sonnet-4-6"];   // 200 000 Zeichen bei 1 Million
    // Modelle vor 4.6: Claude rechnet bei 1 Million auch mit 200 000 (Recherche 2.1), die Doku nennt sie nicht → unknown
    private static readonly string[] OlderPrefixes =
        ["claude-opus-4-5", "claude-opus-4-1", "claude-opus-4", "claude-sonnet-4-5", "claude-sonnet-4", "claude-haiku-4-5"];
    private static readonly string[] OlderStarts = ["claude-3", "claude-opus-4-0", "claude-sonnet-4-0"];
    private static readonly string[] PathTopics = ["memory", "nested", "instr", "skill-file", "read"];
    private static readonly string[] InstructionTypes = ["User", "Project", "Local", "Managed"];
    private const string UserType = "User";
    private const string AutoMemType = "AutoMem";

    /// <summary>Schlüssel einer Meldung: Projekt gefaltet, Thema, Gegenstand; gefaltet (<c>/</c> → <c>\</c>, Großbuchstaben) wird der
    /// Gegenstand nur, wenn er ein Pfad ist.</summary>
    public static string KeyOf(string dir, string topic, string subject) =>
        Fold(dir) + Separator + topic + Separator + (Array.IndexOf(PathTopics, topic) >= 0 ? Fold(subject) : subject);

    /// <summary>Alle Meldungen; null, wenn die Platte angehalten ist (ein Teilergebnis gibt es nicht). Vorher ruft der Aufrufer
    /// <see cref="StatsHintDisk.Begin"/>.</summary>
    public static HintReport? Build(HintFacts facts, StatsHintDisk disk, IReadOnlyList<CatalogModel> catalog, string? claudeRoot, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(zone);
        return new Run(facts, disk, catalog, claudeRoot, zone).Execute();
    }

    private static string Fold(string s) => s.Replace('/', '\\').ToUpperInvariant();

    // ---- Fenster --------------------------------------------------------------------------------------------------

    private sealed record WindowLimit(string Window, long Chars, string? Model);

    private static WindowLimit? LimitOf(string? model, long contextMax, IReadOnlyList<CatalogModel> catalog)
    {
        var limits = StatsHintRules.Of("H4").Limits;
        var unknown = new WindowLimit("unknown", limits["max"], null);
        if (string.IsNullOrEmpty(model)) return unknown;
        var own = catalog.Where(e => SameModel(e.Id, model)).ToList();
        if (own.Count == 0) return unknown;
        // dazu ‹Kennung›[…]: das größte Fenster gilt; ohne Fenster auch nur eines Eintrags ist es nicht bekannt
        var windows = own.Concat(catalog.Where(e => e.Id.IndexOf('[') is > 0 and var i && SameModel(e.Id[..i], model))).Select(e => e.Window).ToList();
        if (windows.Contains(null) || windows.Max() is not { } window) return unknown;
        if (window > WindowOneMillion) return null;
        if (contextMax > window) return unknown;
        if (window == WindowTwoHundred) return new WindowLimit("200k", limits["min"], null);
        if (window < WindowOneMillion || IsOlder(model)) return unknown;
        return ModelWeights.Find(model) is { } weight && Array.IndexOf(BigPrefixes, weight.Prefix) >= 0
            ? new WindowLimit("big", limits["max"], (own.Find(e => string.Equals(e.Id, model, StringComparison.Ordinal)) ?? own[0]).Name)
            : new WindowLimit("1m", limits["mid"], null);
    }

    /// <summary>Modell vor 4.6, oder eine Kennung von 4.6 mit einem Zusatz, den die Preisliste nicht kennt.</summary>
    private static bool IsOlder(string model)
    {
        if (OlderStarts.Any(p => model.StartsWith(p, StringComparison.Ordinal))) return true;
        if (ModelWeights.Find(model) is { } weight) return Array.IndexOf(OlderPrefixes, weight.Prefix) >= 0;
        return BigPrefixes.Any(p => model.StartsWith(p, StringComparison.Ordinal));
    }

    /// <summary>Dieselbe Kennung, oder genau eine Seite trägt am Ende <c>-JJJJMMTT</c>; nie über <c>[</c>, <c>@</c> oder <c>:</c>.</summary>
    private static bool SameModel(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal)
        || string.Equals(WithoutDate(a), b, StringComparison.Ordinal)
        || string.Equals(a, WithoutDate(b), StringComparison.Ordinal);

    private static string? WithoutDate(string id)
    {
        var cut = id.Length - 9;
        if (cut <= 0 || id[cut] != '-') return null;
        for (var i = cut + 1; i < id.Length; i++) if (!char.IsAsciiDigit(id[i])) return null;
        return id.IndexOfAny(['[', '@', ':']) >= 0 ? null : id[..cut];
    }

    // ---- Ein Lauf ------------------------------------------------------------------------------------------------------------

    /// <summary>Die Sitzung, aus der ein Wert stammt.</summary>
    private sealed record Observation(DateTimeOffset At, string? Version, string? Model, long ContextMax);

    private sealed class Run(HintFacts facts, StatsHintDisk disk, IReadOnlyList<CatalogModel> catalog, string? claudeRoot, TimeZoneInfo zone)
    {
        private readonly List<HintItem> _items = [];
        private readonly Dictionary<(string Dir, string Kind), (Observation Seen, HintStand Stand)> _stands = [];

        public HintReport? Execute()
        {
            if (disk.Stopped) return null;
            ReadStands();
            var counts = facts.Counts.ToLookup(c => c.Dir, StringComparer.Ordinal);
            var userSkills = Full(claudeRoot) is { } root ? Path.Combine(root, "skills") : null;
            foreach (var p in facts.Projects)
            {
                if (disk.Stopped) return null;
                if (Full(p.Cwd) is not { } cwd || !disk.FolderExists(cwd)) continue;
                foreach (var c in counts[p.Dir]) Count(c, cwd);
                foreach (var kind in new[] { "instructions", "skills", "agents" })
                    if (_stands.TryGetValue((p.Dir, kind), out var s)) Stand(p.Dir, cwd, s.Seen, s.Stand);
                var skills = Path.Combine(cwd, ".claude", "skills");
                if (!string.Equals(skills, userSkills, StringComparison.OrdinalIgnoreCase)) SkillFiles(p.Dir, cwd, skills);   // einmal
            }
            UserFiles();
            if (userSkills is not null) SkillFiles("", null, userSkills);
            return disk.Stopped ? null : new HintReport(facts.RecentFrom, facts.Projects, Merge());
        }

        /// <summary>Je Projekt und Art der jüngste Stand; ist er nicht lesbar, gilt keiner (auch kein älterer).</summary>
        private void ReadStands()
        {
            foreach (var group in facts.Stands.GroupBy(s => (s.Dir, s.Kind)))
            {
                var f = group.MaxBy(s => s.At)!;
                if (HintStandData.FromJson(f.Data) is { } data && string.Equals(data.Stand.Kind, f.Kind, StringComparison.Ordinal))
                    _stands[group.Key] = (new Observation(f.At, data.Version, f.FirstModel, f.ContextMax), data.Stand);
            }
        }

        // ---- Zeitraum ----

        private void Count(HintCount c, string cwd)
        {
            if (c.Days.Count == 0) return;
            switch (c.Rule)
            {
                case "H2" or "H10":
                    Add(Item(c.Rule, c.Dir, c.Subject, c.LastDay) with { Days = c.Days });
                    break;
                case "H3" or "H9":
                    if (c.LastAt is not { } at || disk.ChangedUtc(c.Subject) is not { } changed || changed > at.UtcDateTime) break;
                    var read = c.Rule == "H9" ? c.Numbers : null;
                    Add(Item(c.Rule, c.Dir, c.Subject, c.LastDay) with
                    {
                        Folder = FolderOf(c.Subject, cwd), Days = c.Days, N = read?.Value, G = read?.Limit, Unit = read?.Unit,
                    });
                    break;
                case "H15":
                    if (ModelWeights.All.FirstOrDefault(w => string.Equals(w.Prefix, c.Subject, StringComparison.Ordinal)) is { Long: not null } weight)
                        Add(Item(c.Rule, c.Dir, c.Subject, c.LastDay) with { Name = weight.Name, Days = c.Days });
                    break;
            }
        }

        // ---- Stand ----

        private void Stand(string dir, string cwd, Observation seen, HintStand stand)
        {
            switch (stand.Kind)
            {
                case "instructions":
                    foreach (var f in stand.Files)
                        if (!IsUser(f)) Instruction(dir, cwd, seen, f);
                    break;
                case "agents" when stand.Tokens > StatsHintRules.Of("H5").Limits["tokens"]:
                    Add(Item("H5", dir, "", Day(seen.At)) with { N = stand.Tokens, M = stand.Count });
                    break;
                case "skills" when stand.Count > 0:
                    var names = stand.Names.Take(MaxNames).ToList();
                    Add(Item("H6", dir, "", Day(seen.At)) with { N = stand.Count, M = stand.Total, Names = names, More = Math.Max(0, stand.Count - names.Count) });
                    break;
            }
        }

        private static bool IsUser(HintFile f) => string.Equals(f.Type, UserType, StringComparison.Ordinal);

        /// <summary>Dateien vom Typ User aus dem einen jüngsten Stand der Anweisungen über alle Projekte: Was er nicht
        /// mehr nennt, lädt Claude nicht mehr; bei gleicher Zeit gilt der kleinere Ordner.</summary>
        private void UserFiles()
        {
            var latest = _stands.Where(s => s.Key.Kind == "instructions")
                .OrderByDescending(s => s.Value.Seen.At).ThenBy(s => s.Key.Dir, StringComparer.Ordinal).Take(1);
            foreach (var (_, (seen, stand)) in latest)
                foreach (var f in stand.Files.Where(IsUser).DistinctBy(f => Fold(f.Path))) Instruction("", null, seen, f);
        }

        private void Instruction(string dir, string? cwd, Observation seen, HintFile f)
        {
            var autoMem = string.Equals(f.Type, AutoMemType, StringComparison.Ordinal);
            var h1 = autoMem && f.MemoryCut;
            var h4 = StatsHintRules.VersionAtLeast(seen.Version, StatsHintRules.Of("H4").MinVersion) && Array.IndexOf(InstructionTypes, f.Type) >= 0
                ? LimitOf(seen.Model, seen.ContextMax, catalog) : null;
            if (f.Chars <= h4?.Chars) h4 = null;
            var maxLines = StatsHintRules.Of("H7").Limits["lines"];
            var h7 = !autoMem && IsClaudeMd(f.Path) && f.Lines > maxLines;
            if (!h1 && h4 is null && !h7) return;

            if (disk.ChangedUtc(f.Path) is not { } changed) return;
            HintMeasure? now = null;   // null = unverändert: Claudes Wert
            if (changed > seen.At.UtcDateTime && (now = disk.Measure(f.Path)) is null) return;
            var day = Day(seen.At);
            HintItem Of(string rule) => Item(rule, dir, f.Path, day) with { Folder = FolderOf(f.Path, cwd), Disk = now is not null };

            if (h1 && now is null) Add(Of("H1") with { N = f.MemoryNumbers?.Value, Unit = f.MemoryNumbers?.Unit });
            else if (h1 && Over("H1", "lines", now!.Lines)) Add(Of("H1") with { N = now.Lines, Unit = "lines" });
            else if (h1 && Over("H1", "chars", now!.Chars)) Add(Of("H1") with { N = now.Chars, Unit = "chars" });

            if (h4 is not null && (now?.Chars ?? f.Chars) is var chars && chars > h4.Chars)
                Add(Of("H4") with { N = chars, G = h4.Chars, Window = h4.Window, Model = h4.Model });
            if (h7 && (now?.Lines ?? f.Lines) is var lines && lines > maxLines) Add(Of("H7") with { N = lines });
        }

        private static bool Over(string rule, string limit, long value) => value > StatsHintRules.Of(rule).Limits[limit];

        private static bool IsClaudeMd(string path)
        {
            var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
            return name.Equals("CLAUDE.md", StringComparison.OrdinalIgnoreCase) || name.Equals("CLAUDE.local.md", StringComparison.OrdinalIgnoreCase);
        }

        // ---- Platte ----

        private void SkillFiles(string dir, string? cwd, string folder)
        {
            foreach (var s in disk.Skills(folder))
                if (Over("H8", "lines", s.Lines) && disk.ChangedUtc(s.Path) is { } changed)
                    Add(Item("H8", dir, s.Path, Day(new DateTimeOffset(changed, TimeSpan.Zero))) with { Name = s.Name, Folder = FolderOf(s.Path, cwd), N = s.Lines });
        }

        // ---- Zusammenführen und Reihenfolge ----

        private List<HintItem> Merge()
        {
            var merged = new List<(int Rule, HintItem Item)>();
            foreach (var group in _items.GroupBy(i => i.Key, StringComparer.Ordinal))
            {
                // je Regel die jüngste Beobachtung (bei Gleichstand die erste), dann die höchste Stufe
                var rules = group.GroupBy(i => i.Rule, StringComparer.Ordinal).Select(r => r.MaxBy(i => i.At)!)
                    .OrderBy(i => i.Level == "warn" ? 0 : 1).ThenBy(i => RuleIndex(i.Rule)).ToList();
                var head = rules[0];
                if (rules.Count > 1 && rules[1].N is { } n) head = head with { Also = new HintAlso(rules[1].Rule, n, rules[1].Disk) };
                merged.Add((RuleIndex(head.Rule), head));
            }
            return merged.OrderBy(m => Fold(m.Item.Dir), StringComparer.Ordinal).ThenBy(m => m.Rule)
                .ThenBy(m => m.Item.Key, StringComparer.Ordinal).Select(m => m.Item).ToList();
        }

        private static int RuleIndex(string id)
        {
            for (var i = 0; i < StatsHintRules.All.Count; i++)
                if (string.Equals(StatsHintRules.All[i].Id, id, StringComparison.Ordinal)) return i;
            return int.MaxValue;
        }

        // ---- Helfer ----

        private void Add(HintItem item) => _items.Add(item);

        private static HintItem Item(string id, string dir, string subject, DateOnly at)
        {
            var rule = StatsHintRules.Of(id);
            return new HintItem(KeyOf(dir, rule.Topic, subject), dir, rule.Id, rule.Level, rule.Topic, subject, Name: null, Folder: null, at,
                Days: null, N: null, M: null, G: null, Unit: null, Window: null, Model: null, Disk: false, Names: [], More: 0, Also: null);
        }

        /// <summary>Ordner der Datei: relativ zum Projekt, außerhalb (und ohne Projekt) absolut, direkt im Projektordner null.</summary>
        private static string? FolderOf(string path, string? cwd)
        {
            if (Full(path) is not { } full || Path.GetDirectoryName(full) is not { } folder) return null;
            if (cwd is null) return folder;
            if (string.Equals(folder, cwd, StringComparison.OrdinalIgnoreCase)) return null;
            var prefix = cwd.EndsWith('\\') ? cwd : cwd + "\\";
            return folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? folder[prefix.Length..] : folder;
        }

        /// <summary>Erlaubter, normalisierter Pfad ohne Trennzeichen am Ende (außer der Wurzel), sonst null.</summary>
        private static string? Full(string? path) => UrlPolicy.CheckLocalPath(path) is { } p ? Path.TrimEndingDirectorySeparator(p) : null;

        /// <summary>Tag in Ortszeit; an den Rändern des Wertebereichs der UTC-Tag.</summary>
        private DateOnly Day(DateTimeOffset at)
        {
            try { return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime); }
            catch (ArgumentException) { return DateOnly.FromDateTime(at.UtcDateTime); }
        }
    }
}
