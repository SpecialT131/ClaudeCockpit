// AutoTaskNoticesTests.cs – Hinweise der Läufe automatischer Aufgaben: wann ein Toast kommt, Tag des letzten
//                           Kontingent-Toasts (notices.json), Zahl der ungesehenen Läufe für den Punkt am Knopf, Texte
// Stand: 2026-11-18
using System.Text;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskNoticesTests : IDisposable
{
    private readonly TempDir _dir = new();

    private static readonly DateOnly Today = new(2026, 11, 17);
    private static readonly DateTimeOffset Start = new(2026, 11, 17, 9, 0, 0, TimeSpan.FromHours(1));

    public void Dispose() => _dir.Dispose();

    /// <summary>Beendeter Lauf im Zustand <paramref name="state"/> (Waiting/Running ohne Ende).</summary>
    private static AutoTaskRunRecord Ended(AutoTaskRunState state, string taskId = "0000000a", string runId = "20261117-080000")
    {
        var final = state is not (AutoTaskRunState.Waiting or AutoTaskRunState.Running);
        return new AutoTaskRunRecord(taskId, runId, Start, CatchUp: false, Manual: false, Start,
                                     final ? Start.AddMinutes(2) : null, state, final ? 0 : null, Pid: 4711,
                                     ProcessCreatedUtcTicks: 638_000_000_000_000_000, Detail: null);
    }

    private static readonly AutoTaskRunState[] Problems =
    [
        AutoTaskRunState.ToolDenied, AutoTaskRunState.Error, AutoTaskRunState.BudgetLimit, AutoTaskRunState.TimeLimit,
        AutoTaskRunState.Aborted,
    ];

    // -----------------------------------------------------------------------------------------------------------------
    // ShouldToast

    [Fact]
    public void Fertig_nur_mit_ToastOnDone()
    {
        var quiet = AutoTaskStoreTests.Sample();
        var loud = quiet with { ToastOnDone = true };

        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Done), quiet, Today, null));
        Assert.True(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Done), loud, Today, null));
        Assert.True(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Done), loud, Today, Today));   // Kontingent-Tag zählt nicht
        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Done), null, Today, null));   // Aufgabe unbekannt
    }

    [Fact]
    public void Probleme_immer()
    {
        var quiet = AutoTaskStoreTests.Sample();
        foreach (var state in Problems)
        {
            Assert.True(AutoTaskNotices.ShouldToast(Ended(state), quiet, Today, null), state.ToString());
            Assert.True(AutoTaskNotices.ShouldToast(Ended(state), quiet, Today, Today), state.ToString());
            Assert.True(AutoTaskNotices.ShouldToast(Ended(state), null, Today, null), state.ToString());   // auch ohne Aufgabe
        }
    }

    [Fact]
    public void Gestoppt_nie()
    {
        var loud = AutoTaskStoreTests.Sample() with { ToastOnDone = true };
        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Stopped), loud, Today, null));
        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Stopped), null, Today, null));
    }

    [Fact]
    public void Ohne_Ende_nie()
    {
        var loud = AutoTaskStoreTests.Sample() with { ToastOnDone = true };
        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Waiting), loud, Today, null));
        Assert.False(AutoTaskNotices.ShouldToast(Ended(AutoTaskRunState.Running), loud, Today, null));
        Assert.False(AutoTaskNotices.ShouldToast(Ended((AutoTaskRunState)99), loud, Today, null));
        Assert.Throws<ArgumentNullException>(() => AutoTaskNotices.ShouldToast(null!, loud, Today, null));
    }

    [Fact]
    public void Kontingent_einmal_je_Tag()
    {
        var quota = Ended(AutoTaskRunState.QuotaExhausted);
        var task = AutoTaskStoreTests.Sample();

        Assert.True(AutoTaskNotices.ShouldToast(quota, task, Today, null));                    // noch nie
        Assert.True(AutoTaskNotices.ShouldToast(quota, task, Today, Today.AddDays(-1)));       // gestern → ja
        Assert.False(AutoTaskNotices.ShouldToast(quota, task, Today, Today));                  // heute schon → nein
        Assert.False(AutoTaskNotices.ShouldToast(quota, task with { ToastOnDone = true }, Today, Today));
        Assert.False(AutoTaskNotices.ShouldToast(quota, null, Today, Today));                  // über alle Aufgaben
        Assert.True(AutoTaskNotices.ShouldToast(quota, null, Today, null));
        Assert.True(AutoTaskNotices.ShouldToast(quota, task, Today, Today.AddDays(1)));        // Uhr zurückgestellt: anderer Tag
    }

    // -----------------------------------------------------------------------------------------------------------------
    // notices.json

    [Fact]
    public void Tag_des_Kontingent_Toasts_hin_und_zurueck()
    {
        var file = _dir.Combine("task-runs", "notices.json");   // Ordner fehlt noch
        Assert.Null(AutoTaskNotices.ReadLastQuotaToast(file));

        AutoTaskNotices.WriteLastQuotaToast(file, Today.AddDays(-1));
        Assert.Equal(Today.AddDays(-1), AutoTaskNotices.ReadLastQuotaToast(file));

        AutoTaskNotices.WriteLastQuotaToast(file, Today);
        Assert.Equal(Today, AutoTaskNotices.ReadLastQuotaToast(file));
        Assert.Equal("""{"version":1,"lastQuotaToast":"2026-11-17"}""",
                     File.ReadAllText(file).Replace(" ", "").Replace("\r", "").Replace("\n", ""));
        Assert.Empty(Directory.GetFiles(_dir.Combine("task-runs"), "*.tmp"));
    }

    [Fact]
    public void Kaputte_notices_gilt_als_keiner()
    {
        var file = _dir.Combine("notices.json");
        string[] broken =
        [
            "", "{", "[]", "null", """{"version":2,"lastQuotaToast":"2026-11-17"}""", """{"lastQuotaToast":"2026-11-17"}""",
            """{"version":1}""", """{"version":1,"lastQuotaToast":null}""", """{"version":1,"lastQuotaToast":20261117}""",
            """{"version":1,"lastQuotaToast":"17.11.2026"}""", """{"version":1,"lastQuotaToast":"2026-11-17T09:00:00+01:00"}""",
            """{"version":1,"lastQuotaToast":"2026-02-30"}""", """{"version":1,"lastQuotaToast":"2026-11-17","lastQuotaToast":"2026-11-18"}""",
            """{"version":1,"lastQuotaToast":"\ud800"}""",
        ];
        foreach (var text in broken)
        {
            File.WriteAllText(file, text, new UTF8Encoding(false));
            Assert.Null(AutoTaskNotices.ReadLastQuotaToast(file));
        }

        File.WriteAllBytes(file, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{"version":1,"lastQuotaToast":"2026-11-17","x":1}""")]);
        Assert.Equal(Today, AutoTaskNotices.ReadLastQuotaToast(file));   // BOM und unbekannte Schlüssel stören nicht

        File.Delete(file);
        Directory.CreateDirectory(file);                                  // ein Ordner statt der Datei
        Assert.Null(AutoTaskNotices.ReadLastQuotaToast(file));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // UnseenCount

    /// <summary>Legt einen Laufordner mit run.json an (optional seen).</summary>
    private string Run(string taskId, string runId, AutoTaskRunState state, bool seen = false)
    {
        var folder = Path.Combine(_dir.Combine("task-runs"), taskId, runId);
        Ended(state, taskId, runId).Write(folder);
        if (seen) AutoTaskRunFolders.MarkSeen(folder);
        return folder;
    }

    [Fact]
    public void Unseen_zaehlt_nach_PA8()
    {
        var root = _dir.Combine("task-runs");
        var quiet = AutoTaskStoreTests.Sample("0000000a", "Leise");
        var loud = AutoTaskStoreTests.Sample("0000000b", "Laut") with { ToastOnDone = true };
        Assert.Equal(0, AutoTaskNotices.UnseenCount(root, [quiet, loud]));   // Ordner fehlt

        Run("0000000a", "20261117-080000", AutoTaskRunState.Done);                     // fertig ohne Toast: nein
        Run("0000000a", "20261117-090000", AutoTaskRunState.Error);                    // ja
        Run("0000000a", "20261117-100000", AutoTaskRunState.Error, seen: true);        // gesehen: nein
        Run("0000000a", "20261117-110000", AutoTaskRunState.Running);                  // läuft: nein
        Run("0000000a", "20261117-120000", AutoTaskRunState.Stopped);                  // gestoppt: nein
        Run("0000000a", "20261117-130000", AutoTaskRunState.QuotaExhausted);           // ja
        Run("0000000a", "20261117-130000-2", AutoTaskRunState.Aborted);                // ja
        var broken = Path.Combine(root, "0000000a", "20261117-140000");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, AutoTaskRunFolders.RunFile), "{");      // unlesbar: nein
        Directory.CreateDirectory(Path.Combine(root, "0000000a", "20261117-150000"));  // ohne run.json: nein
        Directory.CreateDirectory(Path.Combine(root, "0000000a", "fremd"));            // fremder Name: nein

        Run("0000000b", "20261117-080000", AutoTaskRunState.Done);                     // mit „Toast auch bei fertig“: ja
        Run("0000000b", "20261117-090000", AutoTaskRunState.Done, seen: true);         // gesehen: nein
        Run("0000000b", "20261117-100000", AutoTaskRunState.ToolDenied);               // ja

        Run("0000000c", "20261117-080000", AutoTaskRunState.Error);                    // Aufgabe nicht in der Liste: nein

        Assert.Equal(5, AutoTaskNotices.UnseenCount(root, [quiet, loud]));
        Assert.Equal(3, AutoTaskNotices.UnseenCount(root, [quiet]));
        Assert.Equal(2, AutoTaskNotices.UnseenCount(root, [loud]));
        Assert.Equal(1, AutoTaskNotices.UnseenCount(root, [loud with { ToastOnDone = false }]));
        Assert.Equal(0, AutoTaskNotices.UnseenCount(root, []));

        // ungültige Kennung, doppelte Aufgabe und null werden übergangen, nichts wirft
        var invalid = AutoTaskStoreTests.Sample("../0000000a", "Böse");
        Assert.Equal(5, AutoTaskNotices.UnseenCount(root, [quiet, loud, quiet, invalid, null!]));

        AutoTaskRunFolders.MarkSeen(Path.Combine(root, "0000000a", "20261117-090000"));
        Assert.Equal(4, AutoTaskNotices.UnseenCount(root, [quiet, loud]));
    }

    [Fact]
    public void Unseen_zaehlt_nur_die_Laeufe_die_das_Fenster_zeigt()
    {
        var root = _dir.Combine("task-runs");
        var task = AutoTaskStoreTests.Sample("0000000a", "Stündlich");
        var first = new DateTime(2026, 11, 14, 0, 0, 0);
        for (var i = 0; i < 60; i++)
            Run("0000000a", first.AddHours(i).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture), AutoTaskRunState.Error);

        Assert.Equal(AutoTaskView.MaxRunsShown, AutoTaskNotices.UnseenCount(root, [task]));

        // Alle gezeigten gesehen: kein Punkt mehr, auch wenn ältere ungesehen sind.
        foreach (var folder in AutoTaskRunFolders.ListRuns(root, "0000000a").Take(AutoTaskView.MaxRunsShown))
            AutoTaskRunFolders.MarkSeen(folder);
        Assert.Equal(0, AutoTaskNotices.UnseenCount(root, [task]));

        // Ein run.json, das eine andere Aufgabe oder einen anderen Lauf nennt, zeigt das Fenster nicht: zählt nicht.
        var foreign = Path.Combine(root, "0000000a", "20261120-080000");
        Ended(AutoTaskRunState.Error, "0000000b", "20261120-080000").Write(foreign);
        var renamed = Path.Combine(root, "0000000a", "20261120-090000");
        Ended(AutoTaskRunState.Error, "0000000a", "20261120-080000").Write(renamed);
        Assert.Equal(0, AutoTaskNotices.UnseenCount(root, [task]));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Texte

    [Fact]
    public void Texte_je_Zustand()
    {
        var task = AutoTaskStoreTests.Sample(name: "Nachrichten");
        (AutoTaskRunState State, string Word)[] cases =
        [
            (AutoTaskRunState.Done, "fertig"), (AutoTaskRunState.ToolDenied, "Werkzeug abgelehnt"),
            (AutoTaskRunState.QuotaExhausted, "Kontingent erschöpft"), (AutoTaskRunState.Error, "Fehler"),
            (AutoTaskRunState.BudgetLimit, "Kostengrenze"), (AutoTaskRunState.TimeLimit, "Zeitlimit"),
            (AutoTaskRunState.Aborted, "abgebrochen"), (AutoTaskRunState.Stopped, "gestoppt"),
        ];
        foreach (var (state, word) in cases)
        {
            var run = Ended(state) with { Detail = "Regeln ungültig: Bash(rm *)" };   // Detail kommt nie hinein
            var (title, body) = AutoTaskNotices.Texts(run, task);

            Assert.Equal($"Aufgabe Nachrichten: {word}", title);
            Assert.Equal(state == AutoTaskRunState.QuotaExhausted ? "Läufe laufen weiter" : "", body);
            Assert.DoesNotContain("Bash", title + body, StringComparison.Ordinal);
            Assert.DoesNotContain(task.Prompt, title + body, StringComparison.Ordinal);
        }

        // ohne Aufgabe (gelöscht oder tasks.json unlesbar): ohne Namen
        Assert.Equal(("Aufgabe: Fehler", ""), AutoTaskNotices.Texts(Ended(AutoTaskRunState.Error), null));

        // langer Name: gekürzt mit „…“, der Zustand bleibt lesbar, höchstens MaxToastTitle Zeichen
        var longName = task with { Name = new string('N', AutoTask.NameMax) };
        var (longTitle, _) = AutoTaskNotices.Texts(Ended(AutoTaskRunState.QuotaExhausted), longName);
        Assert.Equal(HostTexts.MaxToastTitle, longTitle.Length);
        Assert.StartsWith("Aufgabe NNN", longTitle, StringComparison.Ordinal);
        Assert.EndsWith("…: Kontingent erschöpft", longTitle, StringComparison.Ordinal);

        // Steuerzeichen (nur von Hand in tasks.json möglich) fallen weg
        Assert.Equal("Aufgabe Ab: Fehler", AutoTaskNotices.Texts(Ended(AutoTaskRunState.Error), task with { Name = "A\u0007b" }).Title);
        Assert.Throws<ArgumentNullException>(() => AutoTaskNotices.Texts(null!, task));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // „bitte prüfen“ für den Punkt am Knopf

    [Fact]
    public void ReviewCount_zaehlt_bitte_pruefen()
    {
        var review = AutoTaskStoreTests.Sample("0000000a") with { Active = false, ClaudeChangedAt = Start, NeedsReview = true };
        var second = AutoTaskStoreTests.Sample("0000000b", "Zweite") with { Active = false, ClaudeChangedAt = Start, NeedsReview = true };
        var byClaude = AutoTaskStoreTests.Sample("0000000c", "Dritte") with { ClaudeChangedAt = Start };   // nur „von Claude“
        var plain = AutoTaskStoreTests.Sample("0000000d", "Vierte");
        var badId = review with { Id = "ABCDEF12" };
        var duplicateOfPlain = plain with { ClaudeChangedAt = Start, NeedsReview = true };   // doppelt: die erste zählt

        Assert.Equal(2, AutoTaskNotices.ReviewCount([review, second, byClaude, plain, null!, badId, review, duplicateOfPlain]));
        Assert.Equal(0, AutoTaskNotices.ReviewCount([byClaude, plain]));
        Assert.Equal(0, AutoTaskNotices.ReviewCount([]));
        Assert.Throws<ArgumentNullException>(() => AutoTaskNotices.ReviewCount(null!));
    }
}
