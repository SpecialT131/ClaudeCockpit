// StatsAbgleichTests.cs – Abgleich der Statistik (stats.db) mit der Nutzung (UsageLedger) an echten Protokollen
// Zweck: Läuft nur mit COCKPIT_STATISTIK_ABGLEICH=<projects> (Claudes Ordner „projects“; sonst übersprungen, auch im Gate; Attribut
//        StatistikAbgleichFact). Wählt einige echte Hauptprotokolle (die fünf zuletzt geänderten mit Antworten, dazu das jüngste mit
//        Agentendateien), KOPIERT je Sitzung ihr Hauptprotokoll und ihre Agentendateien (<id>\subagents\**\*.jsonl) in einen
//        Wegwerf-Ordner ‹temp›\Cockpit Prüfung\statistik-abgleich\a-‹kennung› (so sehen beide Zähler dieselben Bytes, auch wenn Claude
//        in die Sitzung schreibt), zählt jede Sitzung mit StatsScanner.ScanProject in eine frische stats.db und vergleicht die rohen
//        Token je Art (neue Eingabe, Cache schreiben, Cache lesen, Ausgabe) und die Zahl der Antworten mit dem, was der UsageLedger
//        (Reiter „Nutzung“) für dieselben Zeilen liefert. Der Ledger meldet nur „neu“ (Eingabe + Cache schreiben + Ausgabe) und „Cache“
//        je Gruppe; die Zahlen je Art und die Antworten rechnet deshalb eine Referenz nach den Regeln des Ledgers (je Akteur und
//        message.id, die letzte Zeile gilt, künstliche Modelle „<…“ zählen nicht) – gleich der Ledger-Bericht der Referenz?
// Aufruf: $env:COCKPIT_STATISTIK_ABGLEICH = "$env:USERPROFILE\.claude\projects"
//        dotnet test tests\ClaudeCockpit.Core.Tests --filter "FullyQualifiedName~StatsAbgleich" --logger "console;verbosity=detailed"
//        Ergebnis zusätzlich in ‹temp›\Cockpit Prüfung\statistik-abgleich\abgleich-ergebnis-‹zeit›.txt
// Stand: 2026-11-24
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Usage;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsAbgleichTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_STATISTIK_ABGLEICH";

    private const int RecentCount = 5;
    private const long MaxSessionBytes = 150L * 1024 * 1024;
    private const int MaxAttempts = 300;

    [StatistikAbgleichFact]
    public void Rohe_Token_je_Art_und_Antworten_gegen_den_UsageLedger()
    {
        var projectsDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.GetEnvironmentVariable(Variable)!.Trim()));
        Assert.True(Directory.Exists(projectsDir), $"Ordner fehlt: {projectsDir}");

        var root = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "statistik-abgleich");
        var run = Path.Combine(root, "a-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(run);
        var resultFile = Path.Combine(root, $"abgleich-ergebnis-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var log = new StringBuilder();
        void Say(string line)
        {
            log.AppendLine(line);
            output.WriteLine(line);
            File.WriteAllText(resultFile, log.ToString());
        }

        try
        {
            Say($"Quelle: {projectsDir} | Beginn {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            var copiedProjects = Path.Combine(run, "projects");
            var picked = Pick(projectsDir, copiedProjects, Say);
            Say($"Ausgewählt: {picked.Count} Sitzungen (je Kopie unter dem Wegwerf-Ordner, 150 MB Obergrenze je Sitzung)");
            Assert.NotEmpty(picked);

            foreach (var s in picked) Compare(s, copiedProjects, Path.Combine(run, "db-" + s.Id[..8]), Say);
            Say($"Ende {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        finally
        {
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(run)) Directory.Delete(run, recursive: true);
                Say($"Prüf-Ordner gelöscht: {!Directory.Exists(run)} ({run})");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Say($"Prüf-Ordner NICHT gelöscht ({e.GetType().Name}): {run}");
            }
        }
    }

    private sealed record Picked(string Id, string Project, bool HasAgents, int AgentFiles, long Bytes, bool Recent);

    /// <summary>Wählt Sitzungen (Kopf), kopiert sie nach <paramref name="copyRoot"/> und gibt sie zurück; ohne Antworten verworfen.</summary>
    private static List<Picked> Pick(string projectsDir, string copyRoot, Action<string> say)
    {
        var candidates = new List<(string Main, string Project, DateTime Time)>();
        foreach (var dir in Directory.EnumerateDirectories(projectsDir))
            foreach (var file in Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.TopDirectoryOnly))
                candidates.Add((file, Path.GetFileName(dir), File.GetLastWriteTimeUtc(file)));
        candidates.Sort((a, b) => b.Time.CompareTo(a.Time));

        var result = new List<Picked>();
        var recent = 0;
        var agentPicked = false;
        var attempts = 0;
        foreach (var (main, project, _) in candidates)
        {
            if (recent >= RecentCount && agentPicked) break;
            if (++attempts > MaxAttempts) break;
            var id = Path.GetFileNameWithoutExtension(main);
            var agentDir = Path.Combine(Path.GetDirectoryName(main)!, id, "subagents");
            var agentFiles = Directory.Exists(agentDir) ? Directory.EnumerateFiles(agentDir, "*.jsonl", SearchOption.AllDirectories).ToList() : [];
            var hasAgents = agentFiles.Count > 0;
            var wantsRecent = recent < RecentCount;
            if (!wantsRecent && !(hasAgents && !agentPicked)) continue;
            long bytes = new FileInfo(main).Length + agentFiles.Sum(f => new FileInfo(f).Length);
            if (bytes > MaxSessionBytes) continue;

            var destMain = Path.Combine(copyRoot, project, id + ".jsonl");
            var copied = new List<string> { destMain };
            Directory.CreateDirectory(Path.GetDirectoryName(destMain)!);
            CopyShared(main, destMain);
            foreach (var f in agentFiles)
            {
                var dest = Path.Combine(copyRoot, project, id, "subagents", Path.GetRelativePath(agentDir, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                CopyShared(f, dest);
                copied.Add(dest);
            }
            if (Collect(copied, destMain).Messages.Count == 0)
            {
                foreach (var f in copied) File.Delete(f);
                continue;
            }
            result.Add(new Picked(id, project, hasAgents, agentFiles.Count, bytes, wantsRecent));
            if (wantsRecent) recent++;
            if (hasAgents) agentPicked = true;
        }
        if (!agentPicked) say("Hinweis: keine Sitzung mit Agentendateien und Antworten unter den Kandidaten gefunden.");
        return result;
    }

    /// <summary>Kopie zum Lesen, auch wenn Claude in die Datei schreibt (FileShare.ReadWrite | Delete).</summary>
    private static void CopyShared(string from, string to)
    {
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    // ── Referenz nach den Regeln des Ledgers ────────────────────────────────────────────────────────────────

    private sealed record Message(bool MainFile, bool Side, bool HasTime, bool HasModel, string File,
        long Input, long CacheWrite, long Read, long Out)
    {
        public long New => Input + CacheWrite + Out;
    }

    private sealed record Collected(Dictionary<string, Message> Messages, int KeysInSeveralFiles);

    /// <summary>Je Akteur (Datei) und Schlüssel die letzte Zeile mit usage, ohne künstliche Modelle (Regeln des Ledgers, Kopf).</summary>
    private static Collected Collect(IReadOnlyList<string> files, string mainFile)
    {
        var messages = new Dictionary<string, Message>(StringComparer.Ordinal);
        var filesOfKey = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var isMain = string.Equals(file, mainFile, StringComparison.OrdinalIgnoreCase);
            foreach (var line in File.ReadLines(file))
            {
                if (!line.Contains("\"usage\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    if (r.ValueKind != JsonValueKind.Object || Str(r, "type") != "assistant") continue;
                    if (!r.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object) continue;
                    var model = Str(m, "model");
                    if (ModelNames.IsSynthetic(model)) continue;
                    if (!m.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) continue;
                    var id = Str(m, "id") is { Length: > 0 } mid ? mid : "u:" + Str(r, "uuid");
                    var key = file + "|" + id;
                    messages[key] = new Message(isMain, r.TryGetProperty("isSidechain", out var sc) && sc.ValueKind == JsonValueKind.True,
                        !string.IsNullOrEmpty(Str(r, "timestamp")), !string.IsNullOrEmpty(model), file,
                        Num(u, "input_tokens"), Num(u, "cache_creation_input_tokens"), Num(u, "cache_read_input_tokens"), Num(u, "output_tokens"));
                    if (!filesOfKey.TryGetValue(id, out var set)) filesOfKey[id] = set = [];
                    set.Add(file);
                }
                catch (JsonException)
                {
                }
            }
        }
        return new Collected(messages, filesOfKey.Count(kv => kv.Value.Count > 1));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    // ── Vergleich einer Sitzung ──────────────────────────────────────────────────────────────────────────────

    private sealed record Sum(long Answers, long Input, long Write, long Read, long Out)
    {
        public long New => Input + Write + Out;
        public static Sum Of(IEnumerable<Message> ms) =>
            new(ms.LongCount(), ms.Sum(m => m.Input), ms.Sum(m => m.CacheWrite), ms.Sum(m => m.Read), ms.Sum(m => m.Out));
        public static Sum operator +(Sum a, Sum b) => new(a.Answers + b.Answers, a.Input + b.Input, a.Write + b.Write, a.Read + b.Read, a.Out + b.Out);
        public static Sum operator -(Sum a, Sum b) => new(a.Answers - b.Answers, a.Input - b.Input, a.Write - b.Write, a.Read - b.Read, a.Out - b.Out);
    }

    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Line(string name, Sum s) =>
        $"  {name,-34} Antworten {N(s.Answers),9} | neue Eingabe {N(s.Input),12} | Cache schreiben {N(s.Write),13} | Cache lesen {N(s.Read),15} | Ausgabe {N(s.Out),11} | „neu“ {N(s.New),13}";

    private static void Compare(Picked s, string copyRoot, string dbDir, Action<string> say)
    {
        var projectDir = Path.Combine(copyRoot, s.Project);
        var mainFile = Path.Combine(projectDir, s.Id + ".jsonl");
        var agentDir = Path.Combine(projectDir, s.Id, "subagents");
        var files = new List<string> { mainFile };
        if (Directory.Exists(agentDir)) files.AddRange(Directory.EnumerateFiles(agentDir, "*.jsonl", SearchOption.AllDirectories));

        // Stats: frische stats.db, Zählen wie der Dienst (ohne Drossel), Summen über alle Zeilen „all“ der Übersicht
        Sum statsMain, statsAgent;
        using (var store = StatsStore.Open(StatsPaths.ForTesting(dbDir), out _, out _))
        {
            StatsScanner.ScanProject(store, copyRoot, s.Project, [], _ => { }, CancellationToken.None);
            var o = store.Overview(DateOnly.FromDateTime(DateTime.Now).AddDays(-40));
            var index = o.Sessions.ToList().FindIndex(x => x.Id == s.Id);   // das Projekt enthält alle gewählten Sitzungen: nur diese zählen
            var rows = o.Usage.Where(u => u.Kind == "all" && u.S == index).ToList();
            Sum Add(string key) => rows.Where(u => u.Key == key)
                .Aggregate(new Sum(0, 0, 0, 0, 0), (a, u) => a + new Sum(u.Answers, u.Input, u.W5 + u.W1h, u.Read, u.Out));
            statsMain = Add("main");
            statsAgent = Add("agent");
        }
        SqliteConnection.ClearAllPools();

        // Referenz nach den Regeln des Ledgers, und der Ledger selbst (alle Zeilen, wie die Pumpe des Cockpits)
        var c = Collect(files, mainFile);
        var refMain = Sum.Of(c.Messages.Values.Where(m => m.MainFile));
        var refAgents = Sum.Of(c.Messages.Values.Where(m => !m.MainFile));
        var ledger = new UsageLedger();
        foreach (var file in files)
        {
            var actor = string.Equals(file, mainFile, StringComparison.OrdinalIgnoreCase)
                ? new UsageActor("main", ActorKind.Main, "Hauptsitzung")
                : new UsageActor(Path.GetFileNameWithoutExtension(file), ActorKind.Subagent, "Agent");
            foreach (var line in File.ReadLines(file)) ledger.ApplyLine(actor, line);
        }
        var report = ledger.Report();
        var ledgerMain = report.Agents.Where(a => a.Kind == ActorKind.Main).Aggregate((New: 0L, Cached: 0L), (a, r) => (a.New + r.New, a.Cached + r.Cached));
        var ledgerAgents = report.Agents.Where(a => a.Kind != ActorKind.Main).Aggregate((New: 0L, Cached: 0L), (a, r) => (a.New + r.New, a.Cached + r.Cached));

        say("");
        say($"Sitzung {s.Id[..8]}: {(s.Recent ? "zuletzt geändert" : "Auswahl mit Agenten")}, Agentendateien {s.AgentFiles}, {s.Bytes / 1e6:F1} MB");
        say(Line("Stats – Haupt", statsMain));
        say(Line("Stats – Agent", statsAgent));
        say(Line("Stats – zusammen", statsMain + statsAgent));
        say(Line("Referenz (Ledger-Regeln) – Hauptdatei", refMain));
        say(Line("Referenz (Ledger-Regeln) – Agentendat.", refAgents));
        say(Line("Referenz (Ledger-Regeln) – zusammen", refMain + refAgents));
        say($"  UsageLedger.Report: Hauptsitzung „neu“ {N(ledgerMain.New)}, Cache {N(ledgerMain.Cached)} | Agenten „neu“ {N(ledgerAgents.New)}, Cache {N(ledgerAgents.Cached)}"
            + $" | Referenz = Ledger: {(ledgerMain == (refMain.New, refMain.Read) && ledgerAgents == (refAgents.New, refAgents.Read) ? "ja" : "NEIN")}");

        var all = c.Messages.Values.ToList();
        var side = Sum.Of(all.Where(m => m.MainFile && m.Side));
        var noTime = all.Where(m => !m.HasTime || !m.HasModel).ToList();
        say("  Abgrenzung (Größe der Unterschiede):");
        say($"    1. isSidechain in der Hauptdatei: {N(side.Answers)} Antworten, „neu“ {N(side.New)}, Cache {N(side.Read)} (Stats: Agent, Ledger: Haupt)");
        say($"    2. ohne Zeitstempel oder Modell (Stats zählt nicht, Ledger schon): {N(noTime.Count)} Antworten, „neu“ {N(noTime.Sum(m => m.New))}, Cache {N(noTime.Sum(m => m.Read))}");
        say($"    3. Schlüssel in mehreren Dateien (Stats einmal je Projekt, Ledger je Datei): {N(c.KeysInSeveralFiles)}");
        say($"  Unterschied Stats − Ledger-Referenz (zusammen): Antworten {N((statsMain + statsAgent).Answers - (refMain + refAgents).Answers)},"
            + $" „neu“ {N((statsMain + statsAgent).New - (refMain + refAgents).New)}, Cache lesen {N((statsMain + statsAgent).Read - (refMain + refAgents).Read)},"
            + $" Cache schreiben {N((statsMain + statsAgent).Write - (refMain + refAgents).Write)}");
        var mainStatsVsRef = statsMain - (refMain - side);
        say($"  Hauptdatei ohne isSidechain: Stats − Referenz: Antworten {N(mainStatsVsRef.Answers)}, „neu“ {N(mainStatsVsRef.New)}, Cache lesen {N(mainStatsVsRef.Read)}");
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_STATISTIK_ABGLEICH</c> (Muster StatistikLeistungFactAttribute).</summary>
public sealed class StatistikAbgleichFactAttribute : FactAttribute
{
    public StatistikAbgleichFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(StatsAbgleichTests.Variable)))
            Skip = $"Abgleich nur mit {StatsAbgleichTests.Variable}=<ordner> (Plan „Zentrale 7d“, Task 13).";
    }
}
