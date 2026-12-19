// TaskRunLegacyTests.cs – alte gespeicherte Sätze der Läufe in der Sprache des Lesers
// Zweck: TaskRunLegacy.Reword erkennt die fünf gepinnten deutschen Sätze und ihre englischen Gegenstücke nur bei Gleichheit eines
//        ganzen Teils von „detail“ (getrennt an „ · “) und formuliert sie beim Anzeigen um; Fenster: nur Sätze der anderen Sprache,
//        Zentrale: immer der Satz der Zentrale. Die Anzeige schreibt run.json nie um, und die Zentrale läuft zweistufig
//        (Fenster-Ansicht, dann CentralTasks.Wording). Läufe ohne notes laufen über jeden Rückfall von Display.
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskRunLegacyTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    private static IDisposable English() => UiText.Use(UiLanguage.En, new CultureInfo("en-US"));

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    public static TheoryData<string> GermanSentences => new()
    {
        TaskRunLegacy.NeedsReview, TaskRunLegacy.NeedsReviewBefore, TaskRunLegacy.ReviewStale,
        TaskRunLegacy.ReviewStaleBefore, TaskRunLegacy.AllowStale,
    };

    private static string EnglishOf(string german) => german switch
    {
        TaskRunLegacy.NeedsReview or TaskRunLegacy.NeedsReviewBefore => TaskRunTexts.English.NeedsReview,
        TaskRunLegacy.ReviewStale or TaskRunLegacy.ReviewStaleBefore => TaskRunTexts.English.ReviewStale,
        _ => TaskRunTexts.English.AllowStale,
    };

    [Theory]
    [MemberData(nameof(GermanSentences))]
    public void Alte_Saetze_im_Fenster_in_Sprache_des_Lesers(string german)
    {
        using (English())
            Assert.Equal(EnglishOf(german), TaskRunLegacy.Reword(german, NoteSurface.Window));
        Assert.Equal(german, TaskRunLegacy.Reword(german, NoteSurface.Window));   // Deutsch: wie gespeichert, auch „…fortsetzen.“
    }

    [Fact]
    public void Deutsches_Fenster_zeigt_wie_gespeichert()
    {
        Assert.Equal("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.",
            TaskRunLegacy.Reword("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.", NoteSurface.Window));
        Assert.Equal(TaskRunLegacy.NeedsReview, TaskRunLegacy.Reword(TaskRunTexts.English.NeedsReview, NoteSurface.Window));
        Assert.Equal(TaskRunLegacy.ReviewStale, TaskRunLegacy.Reword(TaskRunTexts.English.ReviewStale, NoteSurface.Window));
        Assert.Equal(TaskRunLegacy.AllowStale, TaskRunLegacy.Reword(TaskRunTexts.English.AllowStale, NoteSurface.Window));
    }

    [Fact]
    public void Englisches_Fenster_laesst_englische_Saetze_und_Fremdes()
    {
        using var _ = English();
        Assert.Equal(TaskRunTexts.English.NeedsReview, TaskRunLegacy.Reword(TaskRunTexts.English.NeedsReview, NoteSurface.Window));
        Assert.Equal("Etwas anderes.", TaskRunLegacy.Reword("Etwas anderes.", NoteSurface.Window));
        Assert.Null(TaskRunLegacy.Reword(null, NoteSurface.Window));
        Assert.Equal("", TaskRunLegacy.Reword("", NoteSurface.Central));
    }

    [Fact]
    public void Verbundenes_detail_ersetzt_nur_ganze_Saetze()
    {
        const string missed = "1 älterer Termin verpasst";
        Assert.Equal($"{missed} · {HostTextsCentralDe}",
            TaskRunLegacy.Reword($"{missed} · {TaskRunLegacy.NeedsReviewBefore}", NoteSurface.Central));
        Assert.Equal($"{TaskRunLegacy.NeedsReview} x", TaskRunLegacy.Reword($"{TaskRunLegacy.NeedsReview} x", NoteSurface.Central));
        Assert.Equal($"x {TaskRunLegacy.NeedsReview}", TaskRunLegacy.Reword($"x {TaskRunLegacy.NeedsReview}", NoteSurface.Central));
        using (English())
        {
            // Zentrale englisch: auch ein deutscher Teil wird der Satz der Zentrale in Englisch; ein Zusatz verhindert es.
            Assert.Equal($"{missed} · {TaskRunTexts.English.CentralNeedsReview}",
                TaskRunLegacy.Reword($"{missed} · {TaskRunLegacy.NeedsReviewBefore}", NoteSurface.Central));
            Assert.Equal($"{TaskRunLegacy.NeedsReview} x", TaskRunLegacy.Reword($"{TaskRunLegacy.NeedsReview} x", NoteSurface.Central));
        }
    }

    private const string HostTextsCentralDe = "Erst prüfen und aktivieren – Claude hat den Auftrag geändert.";

    [Fact]
    public void Englischer_Satz_in_deutscher_Zentrale()
    {
        Assert.Equal(HostTextsCentralDe, CentralTasks.Wording(TaskRunTexts.English.NeedsReview));
        Assert.Equal(TaskRunLegacy.ReviewStale, CentralTasks.Wording(TaskRunTexts.English.ReviewStale));
    }

    [Fact]
    public void Deutscher_Satz_in_englischer_Zentrale()
    {
        using var _ = English();
        Assert.Equal(TaskRunTexts.English.CentralNeedsReview, CentralTasks.Wording(TaskRunLegacy.NeedsReviewBefore));
        Assert.Equal(TaskRunTexts.English.CentralReviewStale, CentralTasks.Wording(TaskRunLegacy.ReviewStale));
    }

    // ── Display: jeder Rückfall auf detail ──

    [Fact]
    public void Display_formuliert_den_Rueckfall_detail_um_ohne_notes_leer_unlesbar_unverbunden()
    {
        using var _ = English();
        var expected = TaskRunTexts.English.NeedsReview;
        Assert.Equal(expected, AutoTaskRunNotes.Display(null, TaskRunLegacy.NeedsReview, NoteSurface.Window));
        Assert.Equal(expected, AutoTaskRunNotes.Display([], TaskRunLegacy.NeedsReview, NoteSurface.Window));
        var unknown = new AutoTaskRunNote("von-einer-neueren-Version", null);
        Assert.Equal(expected, AutoTaskRunNotes.Display([unknown], TaskRunLegacy.NeedsReviewBefore, NoteSurface.Window));
        Assert.Equal(TaskRunTexts.English.CentralNeedsReview,
            AutoTaskRunNotes.Display(null, TaskRunLegacy.NeedsReview, NoteSurface.Central));
        Assert.Null(AutoTaskRunNotes.Display(null, null, NoteSurface.Window));
    }

    // ── Zustand und Detail aus run.json ohne notes ──

    private (AutoTaskPaths Paths, string Folder) RunWithDetail(string detail, string sub = "z")
    {
        var root = Path.Combine(_dir.Root, sub);
        Directory.CreateDirectory(root);
        var paths = AutoTaskPaths.ForTesting(root);
        Assert.NotNull(AutoTaskStore.Update(paths.TasksFile, _ => [AutoTaskStoreTests.Sample()], TimeSpan.FromSeconds(30),
            @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N")));
        var start = Now.AddHours(-2);
        var folder = AutoTaskRunFolders.NewRunFolder(paths.RunsRoot, "0000000a", start);
        new AutoTaskRunRecord("0000000a", Path.GetFileName(folder), Scheduled: null, CatchUp: false, Manual: true, start,
            start.AddMinutes(1), AutoTaskRunState.Error, 1, Pid: null, ProcessCreatedUtcTicks: null, Detail: detail).Write(folder);
        return (paths, folder);
    }

    private static AutoTaskStateReader Reader(AutoTaskPaths paths) => new(paths, _ => null, (_, _, _) => 0);

    [Fact]
    public void AutoTaskView_formuliert_Zustand_und_Detail_alter_Laeufe_in_Sprache_des_Lesers()
    {
        var (paths, folder) = RunWithDetail(TaskRunLegacy.NeedsReviewBefore);
        var runId = Path.GetFileName(folder);
        using var _ = English();
        var state = Reader(paths).Read(AutoTaskRunnerState.Self, Now, Zone).View;
        Assert.Equal(TaskRunTexts.English.NeedsReview, state.Tasks.Single().Runs.Single().Detail);
        Assert.Equal(TaskRunTexts.English.NeedsReview, AutoTaskStateReader.Detail(paths, "0000000a", runId, Zone)!.Detail);
    }

    [Fact]
    public void Zentrale_in_zwei_Stufen_endet_beim_Satz_der_Zentrale()
    {
        var n = 0;
        foreach (var stored in new[] { TaskRunLegacy.NeedsReview, TaskRunLegacy.NeedsReviewBefore, TaskRunTexts.English.NeedsReview })
        {
            var (paths, folder) = RunWithDetail(stored, $"z{n++}");
            var runId = Path.GetFileName(folder);
            using var _ = English();
            var window = Reader(paths).Read(AutoTaskRunnerState.Self, Now, Zone).View;
            var central = CentralTasks.Wording(window).Tasks.Single().Runs.Single().Detail;
            Assert.Equal(TaskRunTexts.English.CentralNeedsReview, central);
            var detail = CentralTasks.Wording(AutoTaskStateReader.Detail(paths, "0000000a", runId, Zone)!).Detail;
            Assert.Equal(TaskRunTexts.English.CentralNeedsReview, detail);
        }
    }

    [Fact]
    public void Anzeige_schreibt_run_json_nicht_um()
    {
        var (paths, folder) = RunWithDetail(TaskRunLegacy.ReviewStaleBefore);
        var file = Path.Combine(folder, AutoTaskRunFolders.RunFile);
        var before = File.ReadAllBytes(file);
        using (English())
        {
            var runs = Reader(paths).Read(AutoTaskRunnerState.Self, Now, Zone).View.Tasks.Single().Runs;
            Assert.Equal(TaskRunTexts.English.ReviewStale, runs.Single().Detail);
            Assert.NotNull(AutoTaskStateReader.Detail(paths, "0000000a", Path.GetFileName(folder), Zone));
        }
        Assert.Equal(before, File.ReadAllBytes(file));
    }
}
