// TasksSurfaceSourceTests.cs – Quelltext-Test: Banner des Fensters „Aufgaben“ und der Zentrale folgen der Fläche, nicht dem Wortlaut
// Stand: 2026-12-18
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TasksSurfaceSourceTests
{
    /// <summary>Quelltext ohne Kommentarzeilen (Köpfe und Verlauf nennen die alten Namen weiter).</summary>
    private static string Source(params string[] parts) => string.Join("\n",
        File.ReadAllLines(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts])).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    [Fact]
    public void Banner_nach_Flaeche_nicht_nach_Wortlaut()
    {
        var host = Source("Hosting", "TasksPageHost.cs");
        Assert.DoesNotContain("Wording", host);
        Assert.Contains("NoteSurface Surface", host);
        Assert.Contains("notice.For(_context.Surface)", host);

        Assert.Contains("NoteSurface.Central", Source("CentralWindow.Tasks.cs"));
        Assert.DoesNotContain("CentralTasks.Wording,", Source("CentralWindow.Tasks.cs"));
        Assert.Contains("NoteSurface.Window", Source("TasksWindow.xaml.cs"));
        Assert.DoesNotContain("Wording:", Source("TasksWindow.xaml.cs"));
        Assert.Contains("NoteSurface.Central", Source("CentralWindow.Runner.cs"));
        Assert.DoesNotContain("centralWording", Source("CentralWindow.Runner.cs"));
    }

    [Fact]
    public void Dienst_liefert_TaskNotice_und_kennt_keine_Wortlaut_Schalter()
    {
        var service = Source("Hosting", "TasksWindowService.cs");
        Assert.DoesNotContain("centralWording", service, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("NoteSurface surface = NoteSurface.Window", service);
        Assert.Contains("Task<TaskNotice?> RunNowCheckAsync", service);
        Assert.Contains("Task<TaskNotice?> AllowCheckAsync", service);
        Assert.Contains("Task<TaskNotice?> SetActiveAsync", service);
        Assert.Contains("Task<TaskNotice?> DeleteAsync", service);
        Assert.Contains("TaskNotice.ReviewStaleNotice", service);
        Assert.DoesNotContain("HostTexts.TaskNeedsReview", service);
        Assert.DoesNotContain("HostTexts.TaskReviewStale", service);
    }
}
