// CentralTasksRulesTests.cs – Tests der Regeln der Zentrale für den Bereich „Aufgaben“ (CentralTasks, HostTexts)
// Stand: 2026-12-01
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralTasksRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Status(string? model, string? effort, int minutes, string state = CockpitStates.Idle,
        string kind = CockpitStatusKinds.Session) =>
        new(kind, 1, 1, 0, null, null, null, null, state, null, null, null, model, effort, null, null, 0, null, null,
            T0.AddMinutes(minutes));

    [Theory]
    [InlineData(CentralActionOutcome.Started, false)]
    [InlineData(CentralActionOutcome.BroughtToFront, false)]   // Lauf ist schon offen und vorn: ein zweiter Druck braucht keinen Start
    [InlineData(CentralActionOutcome.NotStarted, true)]
    [InlineData(CentralActionOutcome.FrontFailed, true)]
    [InlineData(CentralActionOutcome.NotFound, true)]
    [InlineData(CentralActionOutcome.Elsewhere, true)]
    [InlineData(CentralActionOutcome.InBackground, true)]
    [InlineData(CentralActionOutcome.FrameRefused, true)]
    public void ReleasesContinueGuard_gibt_jeden_Ausgang_ohne_Start_frei(CentralActionOutcome outcome, bool released)
    {
        Assert.Equal(released, CentralTasks.ReleasesContinueGuard(outcome));
    }

    [Fact]
    public void ReleasesContinueGuard_ohne_Ausgang_gibt_frei()   // Ablauf mit Ausnahme: nichts gestartet
    {
        Assert.True(CentralTasks.ReleasesContinueGuard(null));
    }

    [Fact]
    public void StageFor_minimiert_Off_tasks_Full_sonst_Events()
    {
        Assert.Equal(TasksPageStage.Off, CentralTasks.StageFor(CentralAreas.Tasks, true, true));
        Assert.Equal(TasksPageStage.Off, CentralTasks.StageFor(CentralAreas.Sessions, true, true));
        Assert.Equal(TasksPageStage.Full, CentralTasks.StageFor(CentralAreas.Tasks, false, true));
        Assert.Equal(TasksPageStage.Events, CentralTasks.StageFor(CentralAreas.Sessions, false, true));
        Assert.Equal(TasksPageStage.Events, CentralTasks.StageFor(CentralAreas.Files, false, true));
        Assert.Equal(TasksPageStage.Events, CentralTasks.StageFor("unbekannt", false, true));
        Assert.Equal("tasks", CentralAreas.Tasks);
    }

    [Fact]
    public void StageFor_ohne_aktive_Zentrale_nie_Full_PF2()
    {
        // Ein Cockpit vorn: Änderungen gehen weiter an die Seite (Events), aber kein 2-s-Takt.
        Assert.Equal(TasksPageStage.Events, CentralTasks.StageFor(CentralAreas.Tasks, false, false));
        Assert.Equal(TasksPageStage.Off, CentralTasks.StageFor(CentralAreas.Tasks, true, false));
    }

    [Fact]
    public void Suggestions_juengstes_zuerst_ohne_Doppel_hoechstens_8_nur_lebende_Sitzungen()
    {
        var list = new List<CockpitStatus>
        {
            Status("opus", null, 1),
            Status("sonnet", "high", 5),
            Status("opus", "low", 3),                                    // Doppel: das jüngere gilt
            Status("haiku", "max", 9, CockpitStates.Ended),              // beendet
            Status("fremd", "max", 9, kind: CockpitStatusKinds.Central), // keine Sitzung
            Status(null, "medium", 4),                                   // ohne Modell
            Status("  ", "medium", 4),
        };
        var (models, effort) = CentralTasks.Suggestions(list);
        Assert.Equal(["sonnet", "opus"], models);
        Assert.Equal("high", effort);

        var many = Enumerable.Range(0, 12).Select(i => Status($"m{i}", null, i)).ToList();
        var (limited, none) = CentralTasks.Suggestions(many);
        Assert.Equal(8, limited.Count);
        Assert.Equal("m11", limited[0]);
        Assert.Null(none);

        var (empty, noEffort) = CentralTasks.Suggestions([]);
        Assert.Empty(empty);
        Assert.Null(noEffort);
    }

    [Fact]
    public void Suggestions_Effort_des_juengsten_mit_Effort()
    {
        var (_, effort) = CentralTasks.Suggestions([Status("a", null, 9), Status("b", "low", 5), Status("c", "high", 2)]);
        Assert.Equal("low", effort);
    }

    [Fact]
    public void Wording_ersetzt_nur_die_zwei_Saetze()
    {
        Assert.Equal(HostTexts.CentralTaskNeedsReview, CentralTasks.Wording(HostTexts.TaskNeedsReview));
        Assert.Equal(HostTexts.CentralTaskReviewStale, CentralTasks.Wording(HostTexts.TaskReviewStale));
        Assert.Equal("Etwas anderes.", CentralTasks.Wording("Etwas anderes."));
        Assert.Equal(HostTexts.TasksNotPickedUp, CentralTasks.Wording(HostTexts.TasksNotPickedUp));
        Assert.Equal("", CentralTasks.Wording(""));
        Assert.Equal("Erst prüfen und aktivieren – Claude hat den Auftrag geändert.", HostTexts.CentralTaskNeedsReview);
        Assert.Equal(
            "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.",
            HostTexts.CentralTaskReviewStale);
        Assert.DoesNotContain("Fenster", HostTexts.CentralTaskNeedsReview);
        Assert.DoesNotContain("fortsetzen", HostTexts.CentralTaskReviewStale);
    }

    [Theory]
    [InlineData("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.")]
    [InlineData("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und aktivieren.")]
    public void Wording_erkennt_alten_und_neuen_Wortlaut_der_Pruefung(string text)
    {
        Assert.Equal(HostTexts.CentralTaskNeedsReview, CentralTasks.Wording(text));
        Assert.Equal(HostTexts.CentralTaskNeedsReview, CentralTasks.Wording(StateWith(RunWith(text))).Tasks[0].Runs[0].Detail);
    }

    [Theory]
    [InlineData("Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann fortsetzen.")]
    [InlineData("Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.")]
    public void Wording_erkennt_alten_und_neuen_Wortlaut_der_erneuten_Aenderung(string text)
    {
        Assert.Equal(HostTexts.CentralTaskReviewStale, CentralTasks.Wording(text));
        Assert.Equal(HostTexts.CentralTaskReviewStale, CentralTasks.Wording(StateWith(RunWith(text))).Tasks[0].Runs[0].Detail);
    }
    // der gespeicherte Text eines Laufs (run.json, detail)
    // erreicht die Zentrale mit dem Wortlaut der Zentrale; Zeile und Detail.
    private static AutoTaskRunView RunWith(string? detail) =>
        new("r1", null, null, null, "error", null, null, null, false, false, true, null, detail);

    private static AutoTaskStateView StateWith(params AutoTaskRunView[] runs)
    {
        var schedule = new AutoTaskScheduleView("manual", 1, null, null, null, null, null, null, null);
        var task = new AutoTaskTaskView("t1", "A", "Auftrag", "C:\\x", schedule, null, null, "default", [], null, 10, false, true,
            "nur von Hand", [], null, 0, null, runs);
        return new AutoTaskStateView("self", null, [task], []);
    }

    [Fact]
    public void Wording_Zustand_ersetzt_den_Text_im_Detail_der_Laeufe()
    {
        var state = StateWith(RunWith(HostTexts.TaskNeedsReview), RunWith(HostTexts.TaskReviewStale), RunWith("Anderes."), RunWith(null));
        var result = CentralTasks.Wording(state);
        var runs = result.Tasks[0].Runs;
        Assert.Equal(HostTexts.CentralTaskNeedsReview, runs[0].Detail);
        Assert.Equal(HostTexts.CentralTaskReviewStale, runs[1].Detail);
        Assert.Equal("Anderes.", runs[2].Detail);
        Assert.Null(runs[3].Detail);
        Assert.Equal("t1", result.Tasks[0].Id);
        Assert.DoesNotContain("Fenster", HostMessages.TasksState(result));
    }

    [Fact]
    public void Wording_Detail_ersetzt_den_Text_des_Laufs()
    {
        var detail = new AutoTaskRunDetailView("t1", "r1", "error", null, null, null, false, false, null, null, null, null,
            HostTexts.TaskNeedsReview, null, null, [], [], null, null, false);
        var result = CentralTasks.Wording(detail);
        Assert.Equal(HostTexts.CentralTaskNeedsReview, result.Detail);
        Assert.DoesNotContain("Fenster", HostMessages.TaskRunDetail(result));
        Assert.Null(CentralTasks.Wording(detail with { Detail = null }).Detail);
    }

    [Fact]
    public void CentralTaskElsewhere_woertlich_aus_dem_Nachtrag()
    {
        Assert.Equal(
            "Dieses Gespräch ist schon in einem anderen Programm offen – die Zentrale setzt es nicht ein zweites Mal fort.",
            HostTexts.CentralTaskElsewhere);
    }
}
