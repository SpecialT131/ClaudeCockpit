// StatsMcpSourceTests.cs – Quelltext-Wächter: Statistik-Server an die Sitzungen hängen (HookSession, StartupState), nie an Läufe
// Stand: 2026-12-05
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class StatsMcpSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text.Replace("\r\n", "\n"), "");

    private static string Session() => Code(Source("ClaudeCockpit.App", "Hosting", "HookSession.cs"));

    /// <summary>Rumpf der Methode, deren Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort beginnt.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    private static string Start() => Body(Session(), "public static HookSession Start(");

    private static void Has(string text, string pattern, string what) =>
        Assert.True(Regex.IsMatch(text, pattern), what);

    [Fact]
    public void Vierte_Hook_Gruppe_nur_am_Grund_der_Aufgaben()
    {
        var start = Start();
        var from = start.IndexOf("new HookSettingsOptions", StringComparison.Ordinal);
        Assert.True(from >= 0, "HookSettingsOptions nicht gefunden");
        var options = start[from..start.IndexOf("};", from, StringComparison.Ordinal)];

        Has(options, @"TasksTools\s*=\s*tasksReason\s+is\s+null\s*,", "TasksTools = tasksReason is null");
        Assert.DoesNotContain("statsReason", options, StringComparison.Ordinal);
        Assert.DoesNotContain("StatsMcp", options, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(start, @"\bTasksTools\s*="));   // nirgends sonst gesetzt
    }

    [Fact]
    public void Gruende_je_Server_aus_config_und_Pruef_Optionen()
    {
        var start = Start();
        Has(start, @"var\s+tasksReason\s*=\s*McpAttach\.Check\(\s*config\.TasksMcp\s*,\s*taskPaths\s+is\s+not\s+null\s*,",
            "tasksReason aus McpAttach.Check(config.TasksMcp, taskPaths is not null, …)");
        Has(start, @"var\s+statsReason\s*=\s*McpAttach\.CheckStats\(\s*config\.StatsMcp\s*,\s*McpAttach\.HasStatsPath\(\s*statsData\s*,\s*localAppData\s*\)\s*,",
            "statsReason aus McpAttach.CheckStats(config.StatsMcp, McpAttach.HasStatsPath(statsData, localAppData), …)");
        // Beide fragen dieselbe exe und dieselben Nutzer-Argumente (--strict-mcp-config).
        Assert.Equal(2, Regex.Matches(start, @"McpAttach\.Check(Stats)?\([^;]*mcpExeExists\s*,\s*claudeArgs\s*\)").Count);
        // Mutex der Prüf-Zentrale nur aus --cockpit-cockpits-dir (und nur mit --cockpit-stats-data, sonst lehnte der Server ab).
        Has(start, @"statsData\s+is\s+not\s+null\s*&&\s*cockpitsDir\s+is\s+not\s+null\s*\?\s*CockpitStatusPaths\.CentralMutexName\(\s*cockpitsDir\s*\)\s*:\s*null",
            "centralMutex = statsData is not null && cockpitsDir is not null ? CockpitStatusPaths.CentralMutexName(cockpitsDir) : null");
        Assert.DoesNotContain("CentralMutexName(null)", Session(), StringComparison.Ordinal);
        Assert.Single(Regex.Matches(Session(), @"CentralMutexName\("));
    }

    [Fact]
    public void McpJson_bei_mindestens_einem_Server_und_nur_mit_Sitzungsdatei()
    {
        var start = Start();
        Has(start, @"if\s*\(\s*\(\s*tasksReason\s+is\s+null\s*\|\|\s*statsReason\s+is\s+null\s*\)\s*&&\s*writtenPath\s+is\s+not\s+null\s*\)",
            "if ((tasksReason is null || statsReason is null) && writtenPath is not null)");
        Has(start, @"if\s*\(\s*tasksReason\s+is\s+null\s*\)\s*servers\.Add\(\s*McpConfigFile\.TasksEntry\(\s*workingDirectory\s*,\s*tasksData\s*,\s*UiText\.Language\s*\)\s*\)",
            "if (tasksReason is null) servers.Add(McpConfigFile.TasksEntry(workingDirectory, tasksData, UiText.Language))");
        Has(start, @"if\s*\(\s*statsReason\s+is\s+null\s*\)\s*servers\.Add\(\s*McpConfigFile\.StatsEntry\(\s*workingDirectory\s*,\s*statsData\s*,\s*centralMutex\s*,\s*UiText\.Language\s*\)\s*\)",
            "if (statsReason is null) servers.Add(McpConfigFile.StatsEntry(workingDirectory, statsData, centralMutex, UiText.Language))");
        Has(start, @"var\s+text\s*=\s*McpConfigFile\.BuildServers\(\s*mcpExe\s*,\s*servers\s*\)", "text = McpConfigFile.BuildServers(mcpExe, servers)");
        Assert.Single(Regex.Matches(Session(), @"McpConfigFile\.(Build|BuildServers)\("));   // genau ein Text je Sitzung
        Assert.Single(Regex.Matches(Session(), @"McpConfigFile\.TasksEntry\("));
        Assert.Single(Regex.Matches(Session(), @"McpConfigFile\.StatsEntry\("));
    }

    [Fact]
    public void Protokollzeile_je_Server_aus_eigenem_Grund()
    {
        var start = Start();
        Has(start, @"var\s+tasksOutcome\s*=\s*McpAttach\.Outcome\(\s*tasksReason\s*,\s*result\.McpAttached\s*,\s*mcpFailure\s*\)",
            "tasksOutcome = McpAttach.Outcome(tasksReason, result.McpAttached, mcpFailure)");
        Has(start, @"var\s+statsOutcome\s*=\s*McpAttach\.Outcome\(\s*statsReason\s*,\s*result\.McpAttached\s*,\s*mcpFailure\s*\)",
            "statsOutcome = McpAttach.Outcome(statsReason, result.McpAttached, mcpFailure)");
        Has(start, @"McpAttach\.LogLine\(\s*tasksOutcome\.Attached\s*,\s*tasksOutcome\.Reason\s*\)\s*,\s*tasksOutcome\.Warning",
            "LogLine(tasksOutcome.Attached, tasksOutcome.Reason), tasksOutcome.Warning");
        Has(start, @"McpAttach\.LogLineStats\(\s*statsOutcome\.Attached\s*,\s*statsOutcome\.Reason\s*\)\s*,\s*statsOutcome\.Warning",
            "LogLineStats(statsOutcome.Attached, statsOutcome.Reason), statsOutcome.Warning");
        // LogLine(result.McpAttached, …) – mit zwei Servern hieße das „Aufgaben … angehängt“, wenn nur die Statistik hängt.
        Assert.DoesNotMatch(@"LogLine(Stats)?\(\s*result\.", start);
        Assert.Single(Regex.Matches(Session(), @"McpAttach\.LogLine\("));
        Assert.Single(Regex.Matches(Session(), @"McpAttach\.LogLineStats\("));
    }

    [Fact]
    public void WriteMcpConfig_schreibt_denselben_Text()
    {
        var start = Start();
        Has(start, @"WriteMcpFile\(\s*path\s*,\s*text\s*\)", "WriteMcpFile(path, text)");
        Has(start, @"mcpText\s*=\s*text\s*;", "mcpText = text");
        Has(start, @"session\._mcpConfigText\s*=\s*mcpText\s*;", "session._mcpConfigText = mcpText");
        Assert.Single(Regex.Matches(Session(), @"_mcpConfigText\s*=[^=]"));   // nur in Start gesetzt

        var write = Body(Session(), "public void WriteMcpConfig(");
        Has(write, @"_mcpConfigText\s+is\s+not\s+\{\s*\}\s+text", "WriteMcpConfig nimmt den gemerkten Text");
        Has(write, @"SessionSettingsFile\.Replace\(\s*path\s*,\s*text\s*,", "atomar ersetzt (SessionSettingsFile.Replace)");
        Assert.DoesNotContain("McpConfigFile.", write, StringComparison.Ordinal);   // baut keinen neuen Text
        Assert.DoesNotContain("config.", write, StringComparison.Ordinal);         // liest keinen Schalter neu
    }

    [Fact]
    public void StartupState_einziger_Aufrufer_mit_Pruef_Optionen()
    {
        var app = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        var callers = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(app, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Where(f => Code(File.ReadAllText(f)).Contains("HookSession.Start(", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f))
            .ToList();
        Assert.Equal(["StartupState.cs"], callers);

        var startup = Code(Source("ClaudeCockpit.App", "Hosting", "StartupState.cs"));
        Has(startup, @"HookSession\.Start\(\s*config\s*,\s*workingDirectory\s*,\s*options\.ClaudeArgs\s*,\s*log\s*,\s*taskPaths\s*,\s*options\.TasksData\s*,\s*options\.StatsData\s*,\s*options\.CockpitsDir\s*\)",
            "HookSession.Start(…, options.TasksData, options.StatsData, options.CockpitsDir)");
        Has(Start(), @"string\?\s+statsData\s*=\s*null\s*,\s*string\?\s+cockpitsDir\s*=\s*null\s*\)", "Parameter statsData, cockpitsDir");
    }

    [Fact]   // Regel (3): nie an Läufe automatischer Aufgaben – der Lauf-Start benutzt HookSession nicht
    public void Laeufe_automatischer_Aufgaben_ohne_mcp_json_und_Statistik()
    {
        string[] files = [Path.Combine("ClaudeCockpit.Core", "AutoTasks", "AutoTaskLaunch.cs"),
                          Path.Combine("ClaudeCockpit.App", "Hosting", "AutoTaskRunner.cs")];
        foreach (var file in files)
        {
            var text = File.ReadAllText(Path.Combine(Repository.Root(), "src", file));   // ganze Datei, Kommentare eingeschlossen
            foreach (var forbidden in (string[])["McpConfigFile", "McpAttach", "HookSession", "mcp-config", "mcp.json", "stats"])
                Assert.False(text.Contains(forbidden, StringComparison.OrdinalIgnoreCase), $"{file} nennt „{forbidden}“");
        }
    }
}
