// SessionSwitchHostSourceTests.cs – Quelltext-Tests des Hosts der Wechsel-Automatik
// Stand: 2026-12-21
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class SessionSwitchHostSourceTests
{
    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex BlockComment();

    [GeneratedRegex(@"//[^\n]*")]
    private static partial Regex LineComment();

    private static string Code(string text) => LineComment().Replace(BlockComment().Replace(text, ""), "");

    private static string AppFile(params string[] parts) =>
        Code(File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts])));

    private static IEnumerable<string> AllSources() =>
        Directory.EnumerateFiles(Path.Combine(Repository.Root(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static string Host() => AppFile("MainWindow.SessionSwitch.cs");

    [Fact]
    public void Dateizugriff_nur_im_Worker()
    {
        foreach (var needle in new[] { "HandoverFolderScan.Run(", "ClearLoaderSearch.Find(" })
        {
            var users = AllSources().Where(f => Code(File.ReadAllText(f)).Contains(needle, StringComparison.Ordinal))
                .Select(Path.GetFileName).ToList();
            Assert.Equal(["SessionSwitchScanWorker.cs"], users);
        }
    }

    [Fact]
    public void Worker_nutzt_LowPriorityThread()
    {
        var worker = AppFile("Hosting", "SessionSwitchScanWorker.cs");
        Assert.Contains("LowPriorityThread.Start(", worker);
        Assert.DoesNotContain("Task.Run(", worker);
        Assert.DoesNotContain("new Thread(", worker);
        Assert.Contains("Volatile.", worker);
    }

    [Fact]
    public void Host_ohne_File_und_Directory()
    {
        var host = Host();
        Assert.DoesNotContain("File.", host);
        Assert.DoesNotContain("Directory.", host);
    }

    [Fact]
    public void Host_protokolliert_nur_über_SessionSwitchLog()
    {
        var host = Host();
        var lines = host.Split('\n').Where(l => l.Contains("_log.", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(lines);
        foreach (var line in lines)
            Assert.True(line.Contains("SessionSwitchLog.", StringComparison.Ordinal) || line.Contains("line)", StringComparison.Ordinal)
                        || line.Contains("effects.Log", StringComparison.Ordinal) || line.Contains("Effects.Log", StringComparison.Ordinal),
                $"Protokollzeile ohne SessionSwitchLog oder Wirkung: {line.Trim()}");
    }

    [Fact]
    public void Suche_nach_dem_Lader_bei_popup_und_set()
    {
        var host = Host();
        var popup = host.IndexOf("case \"popup\"", StringComparison.Ordinal);
        var set = host.IndexOf("case \"set\"", StringComparison.Ordinal);
        Assert.True(popup >= 0 && set >= 0, "Zweige popup und set fehlen");
        var searches = Regex.Matches(host, @"RequestLoaderSearch\(").Select(m => m.Index).ToList();
        Assert.True(searches.Count >= 2, "RequestLoaderSearch( muss in popup und set stehen");
        Assert.Contains(searches, i => i > popup && (set < popup || i < set));
        Assert.Contains(searches, i => i > set && (popup < set || i < popup));
    }

    [Fact]
    public void Popup_offen_endet_beim_Handschlag_und_beim_Entladen_der_Seite()
    {
        var host = Host();
        Assert.Matches(@"_switchPopupOpen\s*=\s*false", host);
        Assert.Contains("IsPageLoaded", host);
        var main = AppFile("MainWindow.xaml.cs");
        Assert.Contains("OnSessionSwitchPageLoaded(", main);
    }

    [Fact]
    public void Zustand_wird_nach_Einstellungsaenderung_erzwungen()
    {
        var host = Host();
        var changed = host.IndexOf("void OnSessionSwitchConfigChanged()", StringComparison.Ordinal);
        Assert.True(changed >= 0);
        var changedBody = host[changed..host.IndexOf("void IRouterWindow.SessionSwitchReport", changed, StringComparison.Ordinal)];
        Assert.Contains("SendSwitchState(force: true)", changedBody);
        var set = host.IndexOf("private void SetSwitchProject(", StringComparison.Ordinal);
        Assert.True(set >= 0);
        var invalid = host.IndexOf("if (!_config.SessionSwitchProjectsValid)", set, StringComparison.Ordinal);
        Assert.True(invalid >= 0);
        var invalidBranch = host[invalid..host.IndexOf("return;", invalid, StringComparison.Ordinal)];
        Assert.Contains("SendSwitchState(force: true)", invalidBranch);
    }

    [Fact]
    public void Routine_Kette_set_Apply_Speichern_und_notes()
    {
        var host = Host();
        // set reicht routine an Apply (null = unverändert); das Speichern übergibt den Wert ausdrücklich (nie null)
        Assert.Matches(@"SessionSwitchConfigEdit\.Apply\([^;]*routine", host);
        Assert.Matches(@"SessionSwitchConfigEdit\.SetProject\([^;]*settings\.Routine\)", host);
        Assert.Contains("SessionSwitchLog.RoutineChanged(", host);
        // notes bei jedem Aufruf gerechnet und mit dem zuletzt gesendeten Wert verglichen (nicht im Schlüssel der Version)
        Assert.Contains("SessionSwitchNotes.For(", host);
        Assert.Contains("usage?.Forwarding", host);
        Assert.Contains("usage?.MainCliVersion", host);
        Assert.Contains("_switchSentNotes", host);
    }

    [Fact]
    public void Eingaben_nach_P19_und_P6()
    {
        var builder = AppFile("Hosting", "SessionSwitchInputsBuilder.cs");
        Assert.Contains("HooksActive", builder);
        Assert.Contains("SessionState().Hooks", builder);
        Assert.Contains("claudeRunning", builder);
        Assert.Contains("SessionId", builder);
        Assert.Contains("RunningMainAgentCount", builder);
        Assert.Contains("MainUsedPercent", builder);
        Assert.Contains("SwitchFacts.Snapshot()", builder);
        Assert.Matches(@"windowMinimized\s*&&\s*SessionSwitchLocks\.LockWhenMinimized", builder);
        Assert.Contains("LastBusyAt", builder);
        Assert.Contains("MainState.Idle", builder);
    }

    private static IEnumerable<string> AppSources() =>
        AllSources().Where(f => f.Contains($"{Path.DirectorySeparatorChar}ClaudeCockpit.App{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    /// <summary>Block ab der geschweiften Klammer bei <paramref name="open"/> bis zur passenden schließenden (einschließlich).</summary>
    private static string Block(string code, int open)
    {
        Assert.Equal('{', code[open]);
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0) return code[open..(i + 1)];
        }
        throw new InvalidOperationException("Block ohne Ende");   // de: Testdaten
    }

    [Fact]
    public void Host_liest_handover_state_nie()
    {
        var sources = AppSources().ToList();
        Assert.NotEmpty(sources);
        foreach (var file in sources)
        {
            var code = Code(File.ReadAllText(file));
            Assert.False(code.Contains("StateFileName", StringComparison.Ordinal), $"StateFileName in {Path.GetFileName(file)}");
            Assert.False(code.Contains("handover-state", StringComparison.OrdinalIgnoreCase), $"handover-state in {Path.GetFileName(file)}");
        }
    }

    [Fact]   // routine.json schreiben nur der Worker und das erste Mal HookSession.Start
    public void Routine_schreibt_nur_der_Worker_und_HookSession()
    {
        foreach (var needle in new[] { "WriteIfNeeded(", "WriteAtomic(" })
        {
            var users = AppSources().Where(f => Code(File.ReadAllText(f)).Contains(needle, StringComparison.Ordinal))
                .Select(Path.GetFileName).ToList();
            Assert.All(users, u => Assert.Contains(u, new[] { "SessionSwitchScanWorker.cs", "HookSession.cs" }));
        }
        var writers = AppSources().Where(f => Code(File.ReadAllText(f)).Contains("WriteIfNeeded(", StringComparison.Ordinal))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["HookSession.cs", "SessionSwitchScanWorker.cs"], writers);
    }

    [Fact]   // eigener try nur für den Auftrag, Protokoll nur mit Typname
    public void Routine_Auftrag_fängt_Ausnahmen()
    {
        var worker = AppFile("Hosting", "SessionSwitchScanWorker.cs");
        Assert.Contains("public void RequestRoutineWrite(RoutineFileWriter writer, RoutineRequest request)", worker);
        var call = worker.IndexOf("WriteIfNeeded(", StringComparison.Ordinal);
        Assert.True(call >= 0, "WriteIfNeeded( fehlt im Worker");
        Assert.Equal(call, worker.LastIndexOf("WriteIfNeeded(", StringComparison.Ordinal));
        // engster try-Block um den Aufruf
        var tries = Regex.Matches(worker, @"\btry\s*\{").Select(m => worker.IndexOf('{', m.Index)).ToList();
        var enclosing = tries.Select(open => (Open: open, Body: Block(worker, open)))
            .Where(t => t.Open < call && call < t.Open + t.Body.Length)
            .OrderBy(t => t.Body.Length).ToList();
        Assert.NotEmpty(enclosing);
        var (tryOpen, tryBody) = enclosing[0];
        Assert.DoesNotContain("HandoverFolderScan.Run(", tryBody);
        Assert.DoesNotContain("ClearLoaderSearch.Find(", tryBody);
        var after = worker[(tryOpen + tryBody.Length)..];
        var handler = Regex.Match(after, @"^\s*catch\s*\(\s*Exception\s+(\w+)\s*\)\s*\{");
        Assert.True(handler.Success, "auf den try des Auftrags folgt kein catch (Exception …)");
        var name = handler.Groups[1].Value;
        var catchBody = Block(after, handler.Index + handler.Length - 1);
        Assert.Contains($"{name}.GetType().Name", catchBody);
        Assert.DoesNotContain($"{name}.Message", catchBody);
        Assert.DoesNotContain($"{name}.StackTrace", catchBody);
        Assert.DoesNotContain($"{name}.ToString", catchBody);
        Assert.DoesNotContain($"{{{name}}}", catchBody);
        Assert.Contains("_warn", catchBody);
        Assert.DoesNotContain("throw", catchBody);
    }

    [Fact]   // eigener Schritt nach dem if/else des Takts, auch ohne geladene Seite
    public void Routine_Schritt_im_Takt_auch_ohne_Seite()
    {
        var main = AppFile("MainWindow.xaml.cs");
        var tick = main.IndexOf("private void OnTrackerTick(", StringComparison.Ordinal);
        Assert.True(tick >= 0);
        var tickBody = Block(main, main.IndexOf('{', tick));
        var step = tickBody.IndexOf("RunHandoverRoutine();", StringComparison.Ordinal);
        Assert.True(step >= 0, "RunHandoverRoutine(); fehlt im Takt");
        Assert.True(step > tickBody.LastIndexOf("RunSessionSwitch();", StringComparison.Ordinal), "der Schritt steht nicht nach dem if/else");
        Assert.Matches(@"meter\.Enter\(AgentTickPart\.SessionSwitch\);\s*RunHandoverRoutine\(\);", tickBody);
        var pageBranch = tickBody.IndexOf("if (_host.IsPageLoaded", StringComparison.Ordinal);
        Assert.True(pageBranch >= 0);
        var elseMatch = Regex.Match(tickBody[pageBranch..], @"\belse\s*\{");
        Assert.True(elseMatch.Success, "else-Zweig des Takts fehlt");
        var elseOpen = pageBranch + elseMatch.Index + elseMatch.Length - 1;
        Assert.True(step > elseOpen + Block(tickBody, elseOpen).Length, "der Schritt steht im else-Zweig");

        var host = Host();
        var method = host.IndexOf("private void RunHandoverRoutine()", StringComparison.Ordinal);
        Assert.True(method >= 0);
        var body = Block(host, host.IndexOf('{', method));
        var switchTick = host.IndexOf("private void RunSessionSwitch()", StringComparison.Ordinal);
        Assert.True(switchTick >= 0);
        Assert.DoesNotContain("RunHandoverRoutine", Block(host, host.IndexOf('{', switchTick)));
        Assert.DoesNotContain("IsPageLoaded", body);
        Assert.DoesNotContain("RunSessionSwitch(", body);
        Assert.Contains("RoutineHooksActive", body);
        Assert.Contains("RoutineIdentity", body);
        Assert.Contains("RoutineRequestBuilder.Build(", body);
        Assert.Contains("UiText.Language", body);
        Assert.Contains("ShouldSend(", body);
        Assert.Contains("RequestRoutineWrite(", body);
        Assert.Matches(@"\btry\s*\{", body);
        var settings = host.IndexOf("private SessionSwitchSettings CurrentSwitchSettings()", StringComparison.Ordinal);
        Assert.True(settings >= 0);
        Assert.Contains("routineActive:", host[settings..host.IndexOf(';', settings)]);
    }

    [Fact]
    public void Router_gibt_report_und_action_an_das_Fenster()
    {
        var router = AppFile("Hosting", "MessageRouter.cs");
        Assert.Contains("void SessionSwitchReport(SessionSwitchReportMessage m);", router);
        Assert.Contains("void SessionSwitchAction(SessionSwitchActionMessage m);", router);
        Assert.Contains("case SessionSwitchReportMessage", router);
        Assert.Contains("case SessionSwitchActionMessage", router);
        Assert.Contains("window.SessionSwitchReport(", router);
        Assert.Contains("window.SessionSwitchAction(", router);
    }
}
