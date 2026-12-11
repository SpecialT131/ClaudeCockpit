// SessionSwitchHostSourceTests.cs – Quelltext-Tests des Hosts der Wechsel-Automatik
// Stand: 2026-12-11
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
