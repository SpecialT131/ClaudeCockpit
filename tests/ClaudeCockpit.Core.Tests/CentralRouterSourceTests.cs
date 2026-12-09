// CentralRouterSourceTests.cs – Quelltext-Test: jede Nachricht der Tür der Zentrale hat einen Weg im Router des Fensters
// Stand: 2026-12-04
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralRouterSourceTests
{
    [GeneratedRegex(@"\bcase\s+([A-Z][A-Za-z0-9]*)\b")]
    private static partial Regex CaseType();

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    /// <summary>Typnamen der case-Zeilen zwischen <paramref name="start"/> und dem ersten „default:“ danach (ohne Kommentare).</summary>
    private static SortedSet<string> CaseTypes(string text, string start)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{start}“ nicht gefunden");
        var to = text.IndexOf("default:", from, StringComparison.Ordinal);
        Assert.True(to > from, $"kein default nach „{start}“");
        var body = LineComment().Replace(text[from..to], "");
        return new SortedSet<string>(CaseType().Matches(body).Select(m => m.Groups[1].Value), StringComparer.Ordinal);
    }

    private static string Source(params string[] parts) => File.ReadAllText(Path.Combine([Repository.Root(), "src", .. parts]));

    [Fact]
    public void Im_Gespraech_fortsetzen_gibt_in_der_Zentrale_die_Sperre_bei_jedem_Ausgang_ohne_Start_frei()
    {
        var tasks = Source("ClaudeCockpit.App", "CentralWindow.Tasks.cs");
        Assert.Contains("releaseWithoutTarget: true", tasks);
        Assert.Contains("CentralTasks.ReleasesContinueGuard(outcome)", tasks);
        Assert.Contains("ForgetContinue(taskId, runId)", tasks);

        // Das Fenster „Aufgaben“ der Cockpits behält die Sperre wie vorher: kein Freigeben ohne Ziel.
        var host = Source("ClaudeCockpit.App", "Hosting", "TasksPageHost.cs");
        Assert.Contains("bool releaseWithoutTarget = false", host);
        Assert.Contains("await ContinueTargetAsync(taskId, runId, reply) is not", host);   // der Weg des Fensters ohne Freigabe
    }

    [Fact]
    public void Jede_Nachricht_der_Tuer_hat_einen_Weg_im_Router_der_Zentrale()
    {
        var door = CaseTypes(Source("ClaudeCockpit.Core", "Bridge", "CentralMessages.cs"), "public static bool Accepts(");
        var router = CaseTypes(Source("ClaudeCockpit.App", "CentralWindow.xaml.cs"), "private void RouteCentral(");

        Assert.Contains("CentralTaskContinueMessage", door);   // die neuen Typen sind dabei
        Assert.Contains("TaskRunNowMessage", door);
        Assert.True(door.Count >= 50, $"nur {door.Count} Fälle in der Tür gelesen");
        Assert.Empty(door.Except(router));   // ohne Weg: fiele in den Rückfall „ohne Weg in der Zentrale“
        Assert.Empty(router.Except(door));   // ohne Tür: nie erreicht
    }
}
