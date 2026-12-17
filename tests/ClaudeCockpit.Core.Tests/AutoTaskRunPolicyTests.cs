// AutoTaskRunPolicyTests.cs – Entscheidungen des Ausführers: Waisen, Höchstdauer, Start, Folgen eines Starts, Regeln
// Stand: 2026-12-17
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunPolicyTests
{
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);

    /// <summary>Zeitpunkt am 17.11.2026 (Winterzeit, +01:00).</summary>
    private static DateTimeOffset At(int hour, int minute = 0, int second = 0) => new(2026, 11, 17, hour, minute, second, Winter);

    private const string Id = "0000000a";

    /// <summary>Lauf mit Start <paramref name="started"/>, ohne Ende, Prozess 4711 mit fester Startzeit.</summary>
    private static AutoTaskRunRecord Run(DateTimeOffset? started, DateTimeOffset? ended = null, int? pid = 4711, long? ticks = 638_000_000_000_000_000) =>
        new(Id, "20261117-140000", Scheduled: At(15), CatchUp: false, Manual: false, Started: started, Ended: ended,
            State: ended is null ? AutoTaskRunState.Running : AutoTaskRunState.Done, ExitCode: null, Pid: pid,
            ProcessCreatedUtcTicks: ticks, Detail: null);

    private static AutoTask Task(string id = Id) => AutoTaskStoreTests.Sample(id);

    private static PlannedRun Timed(DateTimeOffset at, string id = Id) => new(id, at, CatchUp: false, Manual: false);

    private static PlannedRun CatchUp(DateTimeOffset at, string id = Id) => new(id, at, CatchUp: true, Manual: false);

    private static PlannedRun Now(string id = Id) => new(id, null, CatchUp: false, Manual: true);

    /// <summary>Start des Laufs, zu dem erlaubt wird: nach jedem Vermerk der Tests (die setzen ihn um 9 Uhr).</summary>
    private static readonly DateTimeOffset Later = At(12);

    private static readonly AutoTaskSchedule Once20th = new(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0));

    // -----------------------------------------------------------------------------------------------------------------
    // Waisen

    [Fact]
    public void Waise_lebt_wird_uebernommen()
        => Assert.Equal(OrphanAction.Adopt, AutoTaskRunPolicy.Orphan(Run(At(14)), alive: true));

    [Fact]
    public void Waise_tot_wird_abgeschlossen()
        => Assert.Equal(OrphanAction.Finish, AutoTaskRunPolicy.Orphan(Run(At(14)), alive: false));

    [Fact]
    public void Waise_ohne_Prozessangaben_wird_abgeschlossen()
    {
        // Ohne Nummer oder Startzeit kann der Ausführer den Prozess weder überwachen noch beenden – auch wenn der
        // Aufrufer „lebt“ meldet.
        Assert.Equal(OrphanAction.Finish, AutoTaskRunPolicy.Orphan(Run(At(14), pid: null), alive: true));
        Assert.Equal(OrphanAction.Finish, AutoTaskRunPolicy.Orphan(Run(At(14), ticks: null), alive: true));
        Assert.Equal(OrphanAction.Finish, AutoTaskRunPolicy.Orphan(Run(At(14), pid: 0), alive: true));
        Assert.Equal(OrphanAction.Finish, AutoTaskRunPolicy.Orphan(Run(null, pid: null, ticks: null) with { State = AutoTaskRunState.Waiting }, alive: false));
    }

    [Fact]
    public void Lauf_mit_Ende_ist_keine_Waise()
    {
        // Ein beendeter Lauf darf nie „abgeschlossen“ werden (das überschriebe sein Ergebnis mit „abgebrochen“).
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.Orphan(Run(At(14), ended: At(14, 5)), alive: false));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.Orphan(null!, alive: false));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Höchstdauer

    [Fact]
    public void Zeitlimit_in_Minuten_und_in_Pruef_Sekunden()
    {
        var run = Run(At(10));
        Assert.False(AutoTaskRunPolicy.IsOverTime(run, 30, testing: false, At(10, 29, 59)));
        Assert.True(AutoTaskRunPolicy.IsOverTime(run, 30, testing: false, At(10, 30)));
        Assert.True(AutoTaskRunPolicy.IsOverTime(run, 30, testing: false, At(12)));
        // Prüf-Option: dieselbe Zahl als Sekunden.
        Assert.False(AutoTaskRunPolicy.IsOverTime(run, 30, testing: true, At(10, 0, 29)));
        Assert.True(AutoTaskRunPolicy.IsOverTime(run, 30, testing: true, At(10, 0, 30)));
        // Gerechnet wird mit dem Zeitpunkt, nicht mit dem Offset.
        Assert.True(AutoTaskRunPolicy.IsOverTime(run, 30, testing: false, new DateTimeOffset(2026, 11, 17, 9, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Zeitlimit_ohne_Start_oder_bei_zurueckgestellter_Uhr_nie()
    {
        Assert.False(AutoTaskRunPolicy.IsOverTime(Run(null), 5, testing: false, At(23)));
        Assert.False(AutoTaskRunPolicy.IsOverTime(Run(At(10)), 5, testing: false, At(9)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.IsOverTime(Run(At(10)), 0, testing: false, At(11)));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.IsOverTime(null!, 5, testing: false, At(11)));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Start

    [Fact]
    public void Kein_zweiter_Start_waehrend_eines_Laufs()
    {
        Assert.False(AutoTaskRunPolicy.CanStart(runRunning: true, Timed(At(15))));
        Assert.False(AutoTaskRunPolicy.CanStart(runRunning: true, Now()));
        Assert.True(AutoTaskRunPolicy.CanStart(runRunning: false, Timed(At(15))));
        Assert.False(AutoTaskRunPolicy.CanStart(runRunning: false, null));
    }

    [Fact]
    public void Geloeschte_Aufgabe_startet_nie_pausierte_nur_mit_Jetzt_starten()
    {
        var active = Task("0000000a");
        var paused = Task("0000000b") with { Active = false };
        AutoTask[] tasks = [active, paused];

        Assert.Same(active, AutoTaskRunPolicy.Resolve(Timed(At(15), "0000000a"), tasks));
        Assert.Same(active, AutoTaskRunPolicy.Resolve(Now("0000000a"), tasks));
        // Gelöscht: nie, auch nicht „Jetzt starten“.
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15), "0000000c"), tasks));
        Assert.Null(AutoTaskRunPolicy.Resolve(Now("0000000c"), tasks));
        // Pausiert: zeitlich und als Nachlauf nicht, „Jetzt starten“ schon.
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15), "0000000b"), tasks));
        Assert.Null(AutoTaskRunPolicy.Resolve(CatchUp(At(15), "0000000b"), tasks));
        Assert.Same(paused, AutoTaskRunPolicy.Resolve(Now("0000000b"), tasks));
        // Leere Liste und Nullwerte in der Liste.
        Assert.Null(AutoTaskRunPolicy.Resolve(Now(), []));
        Assert.Same(active, AutoTaskRunPolicy.Resolve(Now("0000000a"), [null!, active]));
    }

    [Fact]
    public void Ueberholter_Termin_startet_nicht()
    {
        var resumed = Task() with { ActiveSince = At(15, 30) };
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15)), [resumed]));
        Assert.Null(AutoTaskRunPolicy.Resolve(CatchUp(At(15)), [resumed]));
        Assert.Same(resumed, AutoTaskRunPolicy.Resolve(Now(), [resumed]));
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15, 30)), [resumed]));      // genau auf der Untergrenze: unten ausgeschlossen
        Assert.Same(resumed, AutoTaskRunPolicy.Resolve(Timed(At(16)), [resumed]));

        var ran = Task() with { LastScheduledRun = At(15) };
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15)), [ran]));
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(14)), [ran]));
        Assert.Same(ran, AutoTaskRunPolicy.Resolve(Timed(At(16)), [ran]));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Nach dem Start

    [Fact]
    public void Zeitlicher_Lauf_setzt_LastScheduledRun()
    {
        var task = Task();
        var after = AutoTaskRunPolicy.AfterStart(task, Timed(At(15)));
        Assert.Equal(At(15), after.LastScheduledRun);
        Assert.Equal(task with { LastScheduledRun = At(15) }, after);   // sonst nichts geändert
        Assert.True(after.Active);
    }

    [Fact]
    public void Nachlauf_setzt_LastScheduledRun()
    {
        var task = Task() with { LastScheduledRun = At(9) };
        var after = AutoTaskRunPolicy.AfterStart(task, CatchUp(At(15)));
        Assert.Equal(task with { LastScheduledRun = At(15) }, after);
    }

    [Fact]
    public void Jetzt_starten_aendert_LastScheduledRun_nicht()
    {
        var task = Task() with { LastScheduledRun = At(9) };
        Assert.Same(task, AutoTaskRunPolicy.AfterStart(task, Now()));
        var never = Task();
        Assert.Null(AutoTaskRunPolicy.AfterStart(never, Now()).LastScheduledRun);
    }

    [Fact]
    public void LastScheduledRun_geht_nie_zurueck()
    {
        var task = Task() with { LastScheduledRun = At(16) };
        Assert.Equal(At(16), AutoTaskRunPolicy.AfterStart(task, Timed(At(15))).LastScheduledRun);
    }

    [Fact]
    public void Einmalig_wird_nach_seinem_Lauf_pausiert()
    {
        var once = Task() with { Schedule = Once20th };
        var termin = new DateTimeOffset(2026, 11, 20, 15, 0, 0, Winter);
        var after = AutoTaskRunPolicy.AfterStart(once, Timed(termin));
        Assert.False(after.Active);
        Assert.Equal(termin, after.LastScheduledRun);
        Assert.Equal(once.ActiveSince, after.ActiveSince);
        // Als Nachlauf ebenso.
        Assert.False(AutoTaskRunPolicy.AfterStart(once, CatchUp(termin)).Active);
        // Andere Takte bleiben aktiv.
        Assert.True(AutoTaskRunPolicy.AfterStart(Task(), Timed(At(15))).Active);
    }

    [Fact]
    public void Jetzt_starten_aendert_Active_nie()
    {
        var once = Task() with { Schedule = Once20th };
        Assert.Same(once, AutoTaskRunPolicy.AfterStart(once, Now()));                    // bleibt aktiv
        var paused = Task() with { Active = false };
        Assert.Same(paused, AutoTaskRunPolicy.AfterStart(paused, Now()));                // bleibt pausiert
        var pausedOnce = once with { Active = false };
        Assert.Same(pausedOnce, AutoTaskRunPolicy.AfterStart(pausedOnce, Now()));
    }

    [Fact]
    public void Nach_dem_Start_nur_fuer_die_eigene_Aufgabe()
    {
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.AfterStart(Task("0000000a"), Timed(At(15), "0000000b")));
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.AfterStart(Task(), new PlannedRun(Id, null, false, false)));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AfterStart(null!, Now()));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AfterStart(Task(), null!));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Erlauben und erneut starten

    [Fact]
    public void Erlaubte_Regeln_ohne_Doppel()
    {
        var task = Task() with { AllowedTools = ["Read", "WebFetch(domain:example.com)"] };
        var after = AutoTaskRunPolicy.AllowRules(task, ["WebFetch(domain:example.com)", "Bash(git *)", "Read", "Bash(git *)", "read"], Later, out var error);
        Assert.Null(error);
        // Vorhandene zuerst, neue in ihrer Reihenfolge, jede nur einmal; Vergleich nach genauer Schreibweise.
        Assert.Equal(["Read", "WebFetch(domain:example.com)", "Bash(git *)", "read"], after.AllowedTools);
        Assert.Equal(task with { AllowedTools = after.AllowedTools }, after);

        // Nichts Neues: dieselbe Aufgabe.
        Assert.Same(task, AutoTaskRunPolicy.AllowRules(task, ["Read"], Later, out error));
        Assert.Null(error);
        Assert.Same(task, AutoTaskRunPolicy.AllowRules(task, [], Later, out error));
        Assert.Null(error);
    }

    [Fact]
    public void Ungueltige_Regeln_lassen_die_Aufgabe_unveraendert()
    {
        var task = Task() with { AllowedTools = ["Read"] };
        var after = AutoTaskRunPolicy.AllowRules(task, ["Bash(git *)", "a,b"], Later, out var error);
        Assert.Same(task, after);
        Assert.NotNull(error);
        Assert.Contains("Komma", error, StringComparison.Ordinal);

        Assert.Same(task, AutoTaskRunPolicy.AllowRules(task, ["-x"], Later, out error));
        Assert.NotNull(error);
        Assert.Same(task, AutoTaskRunPolicy.AllowRules(task, ["Read Bash"], Later, out error));
        Assert.NotNull(error);

        // Auch ein anderer Fehler der Aufgabe (z. B. von Hand bearbeitet) verhindert das Speichern.
        var broken = Task() with { Prompt = "-p alles" };
        Assert.Same(broken, AutoTaskRunPolicy.AllowRules(broken, ["Read"], Later, out error));
        Assert.NotNull(error);
        Assert.StartsWith("Aufgabe ungültig: prompt: ", error, StringComparison.Ordinal);

        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AllowRules(task, null!, Later, out _));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AllowRules(null!, ["Read"], Later, out _));
    }

    [Fact]
    public void Erlauben_haeuft_hoechstens_100_Regeln_an()
    {
        // Nach mehreren „Erlauben und erneut starten“ hätte eine Aufgabe sonst mehr Regeln, als das
        // Formular danach speichern lässt (Sackgasse beim „Ändern“). Die Grenze kommt aus AutoTask.Validate.
        var task = Task() with { AllowedTools = [.. Enumerable.Range(0, 99).Select(i => $"Bash(git log {i} *)")] };
        var full = AutoTaskRunPolicy.AllowRules(task, ["Read"], Later, out var error);
        Assert.Null(error);
        Assert.Equal(AutoTask.MaxRules, full.AllowedTools.Count);

        Assert.Same(full, AutoTaskRunPolicy.AllowRules(full, ["WebSearch"], Later, out error));
        Assert.Equal("Höchstens 100 Regeln.", error);
        Assert.Same(full, AutoTaskRunPolicy.AllowRules(full, ["Bash(" + new string('a', AutoTask.MaxRuleChars) + ")"], Later, out error));
        Assert.NotNull(error);
        Assert.Same(full, AutoTaskRunPolicy.AllowRules(full, ["Read"], Later, out error));   // nichts Neues: kein Fehler
        Assert.Null(error);
    }

    [Fact]
    public void Ohne_Modus_wie_bisher()
    {
        // Die Fälle der drei Tests oben liefern mit approval = null dasselbe wie die Form ohne
        // Modus (Ergebnis, dieselbe Instanz, Fehler), und der Freigabemodus der Aufgabe bleibt.
        var withTools = Task() with { AllowedTools = ["Read", "WebFetch(domain:example.com)"] };
        var withRead = Task() with { AllowedTools = ["Read"] };
        var ninetyNine = Task() with { AllowedTools = [.. Enumerable.Range(0, 99).Select(i => $"Bash(git log {i} *)")] };
        var full = ninetyNine with { AllowedTools = [.. ninetyNine.AllowedTools, "Read"] };
        (AutoTask Task, string[] Rules)[] cases =
        [
            (withTools, ["WebFetch(domain:example.com)", "Bash(git *)", "Read", "Bash(git *)", "read"]),
            (withTools, ["Read"]),
            (withTools, []),
            (withRead, ["Bash(git *)", "a,b"]),
            (withRead, ["-x"]),
            (withRead, ["Read Bash"]),
            (Task() with { Prompt = "-p alles" }, ["Read"]),
            (ninetyNine, ["Read"]),
            (full, ["WebSearch"]),
            (full, ["Bash(" + new string('a', AutoTask.MaxRuleChars) + ")"]),
            (full, ["Read"]),
            (Task() with { Approval = ApprovalMode.AcceptEdits }, ["Read"]),
        ];
        foreach (var (task, rules) in cases)
        {
            var old = AutoTaskRunPolicy.AllowRules(task, rules, Later, out var oldError);
            var withNull = AutoTaskRunPolicy.AllowRules(task, rules, null, Later, out var error);
            Assert.Equal(old, withNull);
            Assert.Equal(oldError, error);
            Assert.Equal(ReferenceEquals(old, task), ReferenceEquals(withNull, task));
            Assert.Equal(task.Approval, withNull.Approval);
        }

        // Die Erwartungen von oben ausdrücklich mit null.
        Assert.Equal(["Read", "WebFetch(domain:example.com)", "Bash(git *)", "read"],
            AutoTaskRunPolicy.AllowRules(withTools, ["WebFetch(domain:example.com)", "Bash(git *)", "Read", "Bash(git *)", "read"], null, Later, out var e).AllowedTools);
        Assert.Null(e);
        Assert.Same(withTools, AutoTaskRunPolicy.AllowRules(withTools, [], null, Later, out e));
        Assert.Null(e);
        Assert.Same(withRead, AutoTaskRunPolicy.AllowRules(withRead, ["Bash(git *)", "a,b"], null, Later, out e));
        Assert.Contains("Komma", e, StringComparison.Ordinal);
        var broken = Task() with { Prompt = "-p alles" };
        Assert.Same(broken, AutoTaskRunPolicy.AllowRules(broken, ["Read"], null, Later, out e));
        Assert.StartsWith("Aufgabe ungültig: prompt: ", e, StringComparison.Ordinal);
        Assert.Same(full, AutoTaskRunPolicy.AllowRules(full, ["WebSearch"], null, Later, out e));
        Assert.Equal("Höchstens 100 Regeln.", e);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Vermerke „von Claude“ und „bitte prüfen“

    [Fact]
    public void Bitte_pruefen_startet_nie_auch_nicht_von_Hand()
    {
        // auch nicht „Jetzt starten“ (das startet sonst pausierte Aufgaben) und auch nicht, wenn die
        // Aufgabe (von Hand) aktiv ist.
        var review = Task() with { Active = false, ClaudeChangedAt = At(9), NeedsReview = true };
        Assert.Null(AutoTaskRunPolicy.Resolve(Now(), [review]));
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15)), [review]));
        var activeReview = review with { Active = true };
        Assert.Null(AutoTaskRunPolicy.Resolve(Now(), [activeReview]));
        Assert.Null(AutoTaskRunPolicy.Resolve(Timed(At(15)), [activeReview]));
        Assert.Null(AutoTaskRunPolicy.Resolve(CatchUp(At(15)), [activeReview]));

        // Nur „von Claude“ startet wie jede Aufgabe.
        var byClaude = Task() with { ClaudeChangedAt = At(9) };
        Assert.Same(byClaude, AutoTaskRunPolicy.Resolve(Timed(At(15)), [byClaude]));
        Assert.Same(byClaude, AutoTaskRunPolicy.Resolve(Now(), [byClaude]));
    }

    [Fact]
    public void Erlauben_bei_bitte_pruefen_abgelehnt()
    {
        var review = Task() with { Active = false, AllowedTools = ["Read"], ClaudeChangedAt = At(9), NeedsReview = true };
        Assert.Same(review, AutoTaskRunPolicy.AllowRules(review, ["WebSearch"], Later, out var error));
        Assert.Equal(HostTexts.TaskNeedsReview, error);
        Assert.Same(review, AutoTaskRunPolicy.AllowRules(review, ["Read"], Later, out error));   // auch ohne neue Regel
        Assert.Equal(HostTexts.TaskNeedsReview, error);
        Assert.Equal("Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und aktivieren.", HostTexts.TaskNeedsReview);
        Assert.Equal(
            "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.",
            HostTexts.TaskReviewStale);
    }

    [Fact]
    public void Erlauben_entfernt_von_Claude()
    {
        var byClaude = Task() with { AllowedTools = ["Read"], ClaudeChangedAt = At(9) };
        var after = AutoTaskRunPolicy.AllowRules(byClaude, ["WebSearch"], Later, out var error);
        Assert.Null(error);
        Assert.Equal(Task() with { AllowedTools = ["Read", "WebSearch"] }, after);

        // auch ohne neue Regel – eine neue Instanz ohne Vermerk (der Ausführer schreibt sie).
        var same = AutoTaskRunPolicy.AllowRules(byClaude, ["Read"], Later, out error);
        Assert.Null(error);
        Assert.NotSame(byClaude, same);
        Assert.Equal(Task() with { AllowedTools = ["Read"] }, same);

        // Ohne Vermerk und ohne neue Regel bleibt es dieselbe Instanz (wie bisher).
        var plain = Task() with { AllowedTools = ["Read"] };
        Assert.Same(plain, AutoTaskRunPolicy.AllowRules(plain, ["Read"], Later, out error));
        Assert.Null(error);

        // Ungültige Regeln: nichts gespeichert, die Aufgabe bleibt samt Vermerk dieselbe Instanz.
        Assert.Same(byClaude, AutoTaskRunPolicy.AllowRules(byClaude, ["a,b"], Later, out error));
        Assert.NotNull(error);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Erlauben nur für den gezeigten Auftrag

    [Fact]
    public void Erlauben_nach_spaeterer_Aenderung_durch_Claude_abgelehnt()
    {
        var runStarted = At(10, 0, 5);
        var changed = Task() with { Approval = ApprovalMode.Default, Prompt = "Neuer Auftrag von Claude.", ClaudeChangedAt = At(10, 0, 7) };
        Assert.False(changed.HasRights);
        Assert.Same(changed, AutoTaskRunPolicy.AllowRules(changed, ["WebSearch"], runStarted, out var error));
        Assert.Equal(HostTexts.TaskAllowStale, error);
        Assert.Same(changed, AutoTaskRunPolicy.AllowRules(changed, [], runStarted, out error));   // auch ohne neue Regel
        Assert.Equal(HostTexts.TaskAllowStale, error);

        // Änderung vor dem Start des Laufs: Der Lauf lief schon mit diesem Auftrag – erlaubt, „von Claude“ fällt.
        var before = Task() with { Approval = ApprovalMode.Default, ClaudeChangedAt = At(10, 0, 4) };
        var after = AutoTaskRunPolicy.AllowRules(before, ["WebSearch"], runStarted, out error);
        Assert.Null(error);
        Assert.Equal(Task() with { Approval = ApprovalMode.Default, AllowedTools = ["WebSearch"] }, after);

        // Ohne Vermerk zählt der Start nicht.
        var plain = Task();
        Assert.Equal(["WebSearch"], AutoTaskRunPolicy.AllowRules(plain, ["WebSearch"], runStarted, out error).AllowedTools);
        Assert.Null(error);

        // „bitte prüfen“ geht vor: dieser Satz, auch wenn die Änderung vor dem Lauf lag.
        var review = before with { NeedsReview = true };
        Assert.Same(review, AutoTaskRunPolicy.AllowRules(review, ["WebSearch"], runStarted, out error));
        Assert.Equal(HostTexts.TaskNeedsReview, error);
    }

    [Fact]
    public void Erlauben_bei_Aenderung_in_derselben_Sekunde_abgelehnt()
    {
        // Laufkennung und Vermerk tragen nur ganze Sekunden – dieselbe Sekunde gilt als später (≥).
        // Lauf 10:00:05.3, Claude ändert 10:00:05.7 (gespeichert 10:00:05): abgelehnt, auch wenn der Start Bruchteile trägt.
        var byClaude = Task() with { ClaudeChangedAt = At(10, 0, 5) };
        Assert.Same(byClaude, AutoTaskRunPolicy.AllowRules(byClaude, ["WebSearch"], At(10, 0, 5).AddMilliseconds(300), out var error));
        Assert.Equal(HostTexts.TaskAllowStale, error);
        // Vermerk mit Bruchteilen (von Hand) und Start aus der Laufkennung (UTC, ganze Sekunden): ebenso.
        var fraction = Task() with { ClaudeChangedAt = At(10, 0, 5).AddTicks(9_999_999) };
        Assert.Same(fraction, AutoTaskRunPolicy.AllowRules(fraction, ["WebSearch"], AutoTaskRunFolders.StartOf("20261117-090005"), out error));
        Assert.Equal(HostTexts.TaskAllowStale, error);
        // Eine Sekunde früher: erlaubt.
        var earlier = Task() with { ClaudeChangedAt = At(10, 0, 4).AddTicks(9_999_999) };
        Assert.Equal(["WebSearch"], AutoTaskRunPolicy.AllowRules(earlier, ["WebSearch"], AutoTaskRunFolders.StartOf("20261117-090005"), out error).AllowedTools);
        Assert.Null(error);
    }

    [Fact]
    public void Erlauben_ohne_Start_des_Laufs_nur_ohne_Vermerk()
    {
        var byClaude = Task() with { ClaudeChangedAt = At(9) };
        Assert.Same(byClaude, AutoTaskRunPolicy.AllowRules(byClaude, ["WebSearch"], null, out var error));
        Assert.Equal(HostTexts.TaskAllowStale, error);
        var plain = Task();
        Assert.Equal(["WebSearch"], AutoTaskRunPolicy.AllowRules(plain, ["WebSearch"], null, out error).AllowedTools);
        Assert.Null(error);
    }

    [Fact]
    public void Jetzt_starten_bei_bitte_pruefen_vorab_abgelehnt()
    {
        var review = Task("0000000a") with { Active = false, ClaudeChangedAt = At(9), NeedsReview = true };
        var byClaude = Task("0000000b") with { ClaudeChangedAt = At(9) };
        var paused = Task("0000000c") with { Active = false };
        IReadOnlyList<AutoTask> tasks = [review, byClaude, paused];
        Assert.Equal(HostTexts.TaskNeedsReview, AutoTaskRunPolicy.RunNowCheck(tasks, "0000000a"));
        Assert.Null(AutoTaskRunPolicy.RunNowCheck(tasks, "0000000b"));
        Assert.Null(AutoTaskRunPolicy.RunNowCheck(tasks, "0000000c"));   // pausiert darf „Jetzt starten“
        Assert.Null(AutoTaskRunPolicy.RunNowCheck(tasks, "0000000d"));   // unbekannt: der Ausführer übergeht sie wie bisher
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.RunNowCheck(null!, "0000000a"));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.RunNowCheck(tasks, null!));
    }

    [Fact]
    public void Ablehnung_wegen_Vermerk_ohne_Praefix_Regeln_ungueltig()
    {
        // Die Regeln sind dann nicht ungültig: der Satz steht allein im Detail des Laufs.
        Assert.Equal(HostTexts.TaskNeedsReview, AutoTaskRunPolicy.AllowRejectedDetail(HostTexts.TaskNeedsReview));
        Assert.Equal(HostTexts.TaskAllowStale, AutoTaskRunPolicy.AllowRejectedDetail(HostTexts.TaskAllowStale));
        Assert.Equal(AutoTaskRunPolicy.RulesRejectedDetail("Höchstens 100 Regeln."), AutoTaskRunPolicy.AllowRejectedDetail("Höchstens 100 Regeln."));
        Assert.StartsWith("Regeln ungültig: ", AutoTaskRunPolicy.AllowRejectedDetail("Höchstens 100 Regeln."), StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Verpasste Termine am Nachlauf

    [Fact]
    public void Verpasste_Termine_als_Text_fuer_den_Nachlauf()
    {
        Assert.Null(AutoTaskRunPolicy.MissedNote(0));
        Assert.Null(AutoTaskRunPolicy.MissedNote(-1));
        Assert.Equal("1 älterer Termin verpasst", AutoTaskRunPolicy.MissedNote(1));
        Assert.Equal("3 ältere Termine verpasst", AutoTaskRunPolicy.MissedNote(3));
        Assert.Equal("1.234 ältere Termine verpasst", AutoTaskRunPolicy.MissedNote(1234));
        // Die Zählung des Planners endet bei MissedMax: dann „mindestens“.
        Assert.Equal("mindestens 10.000 ältere Termine verpasst", AutoTaskRunPolicy.MissedNote(AutoTaskPlanner.MissedMax));
        Assert.Equal("mindestens 10.000 ältere Termine verpasst", AutoTaskRunPolicy.MissedNote(AutoTaskPlanner.MissedMax + 5));
    }

    // =================================================================================================================
    // Teil B (Ausführer in der App): Datensätze eines Laufs, Detail, Beenden, Abgeben,
    // Höchstdauer eines übernommenen Laufs, Zustandswörter fürs Protokoll

    private const string RunId = "20261117-140000";

    [Fact]
    public void Gestarteter_Lauf_traegt_Termin_Prozess_und_Hinweis()
    {
        var run = AutoTaskRunPolicy.Started(CatchUp(At(9)), RunId, At(14), pid: 4711, createdUtcTicks: 1234, detail: "3 ältere Termine verpasst");
        Assert.Equal(new AutoTaskRunRecord(Id, RunId, Scheduled: At(9), CatchUp: true, Manual: false, Started: At(14), Ended: null,
                                           State: AutoTaskRunState.Running, ExitCode: null, Pid: 4711, ProcessCreatedUtcTicks: 1234,
                                           Detail: "3 ältere Termine verpasst"), run);

        var manual = AutoTaskRunPolicy.Started(Now(), RunId, At(14), pid: 7, createdUtcTicks: 1, detail: null);
        Assert.True(manual.Manual);
        Assert.Null(manual.Scheduled);
        Assert.Null(manual.Detail);

        // Kennungen nur in der Form der Ablage (sie werden zu Ordnernamen bzw. kommen aus ihnen).
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.Started(Now("..\\x"), RunId, At(14), 7, 1, null));
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.Started(Now(), "..", At(14), 7, 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.Started(Now(), RunId, At(14), 0, 1, null));
    }

    [Fact]
    public void Lauf_ohne_Prozess_ist_ein_Fehler_mit_Text()
    {
        // Startfehler (AutoTaskLaunch.Create, DetachedProcess.Start) und abgelehnte Regeln: sichtbarer Lauf ohne Prozess.
        var run = AutoTaskRunPolicy.NotStarted(Timed(At(15)), RunId, At(15, 0, 3), detail: null, error: "claude.exe nicht gefunden");
        Assert.Equal(new AutoTaskRunRecord(Id, RunId, Scheduled: At(15), CatchUp: false, Manual: false, Started: At(15, 0, 3),
                                           Ended: At(15, 0, 3), State: AutoTaskRunState.Error, ExitCode: null, Pid: null,
                                           ProcessCreatedUtcTicks: null, Detail: "claude.exe nicht gefunden"), run);

        // der Hinweis „verpasst“ eines Nachlaufs bleibt vorn.
        var catchUp = AutoTaskRunPolicy.NotStarted(CatchUp(At(9)), RunId, At(14), "1 älterer Termin verpasst", "Ordner fehlt: C:\\x");
        Assert.Equal("1 älterer Termin verpasst · Ordner fehlt: C:\\x", catchUp.Detail);
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.NotStarted(Now(), "kein-lauf", At(14), null, "x"));
    }

    [Fact]
    public void Ende_setzt_Zustand_und_behaelt_den_Hinweis()
    {
        var running = AutoTaskRunPolicy.Started(CatchUp(At(9)), RunId, At(14), 4711, 1234, "2 ältere Termine verpasst");
        var ended = AutoTaskRunPolicy.Finished(running, AutoTaskRunState.Done, exitCode: 0, At(14, 3));
        Assert.Equal(running with { Ended = At(14, 3), State = AutoTaskRunState.Done, ExitCode = 0 }, ended);
        Assert.Equal("2 ältere Termine verpasst", ended.Detail);

        // Übernommener Lauf: kein Exit-Code bekannt.
        Assert.Null(AutoTaskRunPolicy.Finished(running, AutoTaskRunState.Aborted, exitCode: null, At(15)).ExitCode);

        // Ein beendeter Lauf wird nie noch einmal beendet (sein Ergebnis bleibt).
        Assert.Throws<ArgumentException>(() => AutoTaskRunPolicy.Finished(ended, AutoTaskRunState.Aborted, null, At(16)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.Finished(running, AutoTaskRunState.Running, null, At(16)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.Finished(running, AutoTaskRunState.Waiting, null, At(16)));
    }

    [Fact]
    public void Detail_vorhandenes_bleibt_neues_wird_angehaengt()
    {
        Assert.Null(AutoTaskRunPolicy.JoinDetail(null, null));
        Assert.Null(AutoTaskRunPolicy.JoinDetail("", "  "));
        Assert.Equal("a", AutoTaskRunPolicy.JoinDetail("a", null));
        Assert.Equal("b", AutoTaskRunPolicy.JoinDetail(null, "b"));
        Assert.Equal("b", AutoTaskRunPolicy.JoinDetail(" ", "b"));
        Assert.Equal("a · b", AutoTaskRunPolicy.JoinDetail("a", "b"));
    }

    [Fact]
    public void Gestoppt_oder_Zeitlimit_nur_wenn_Beenden_den_laufenden_Prozess_traf()
    {
        Assert.Equal(AutoTaskRunState.Stopped, AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.Stopped, wasRunning: true, killed: true));
        Assert.Equal(AutoTaskRunState.TimeLimit, AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.TimeLimit, wasRunning: true, killed: true));
        // Schon vorher beendet oder nicht beendet: das gelesene Ergebnis gilt (null).
        Assert.Null(AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.Stopped, wasRunning: false, killed: true));
        Assert.Null(AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.TimeLimit, wasRunning: true, killed: false));
        Assert.Null(AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.TimeLimit, wasRunning: false, killed: false));
        // Nur diese zwei Zustände setzt der Ausführer selbst.
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.Done, true, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.StateAfterKill(AutoTaskRunState.Aborted, true, true));
    }

    [Fact]
    public void Ausgeschaltet_gibt_die_Ausfuehrung_erst_nach_dem_laufenden_Lauf_ab()
    {
        Assert.True(AutoTaskRunPolicy.ShouldRelease(enabled: false, runRunning: false, writesPending: false));
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: false, runRunning: true, writesPending: false));
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: true, runRunning: false, writesPending: false));
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: true, runRunning: true, writesPending: false));
    }

    [Fact]
    public void Ausgeschaltet_gibt_erst_ab_wenn_nichts_mehr_zu_schreiben_ist()
    {
        // ein ausstehendes run.json oder ein nicht vermerkter Termin (AfterStart) hält die Ausführung – sonst schlösse
        // der nächste Ausführer den Lauf als „abgebrochen“ ab oder startete denselben Termin noch einmal.
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: false, runRunning: false, writesPending: true));
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: false, runRunning: true, writesPending: true));
        Assert.False(AutoTaskRunPolicy.ShouldRelease(enabled: true, runRunning: false, writesPending: true));
    }

    /// <summary>Ergebnis des Lesers mit Zustand <paramref name="state"/>; <paramref name="hasResult"/> = Ergebnisnachricht.</summary>
    private static AutoTaskOutcome Outcome(AutoTaskRunState state, bool hasResult) =>
        new(state, null, null, null, null, null, null, null, null, null, [], [], null) { HasResult = hasResult };

    [Fact]
    public void Nach_dem_Ergebnis_beendet_steht_im_Detail()
    {
        Assert.Equal("nach dem Ergebnis gestoppt",
            AutoTaskRunPolicy.ForcedNote(AutoTaskRunState.Stopped, Outcome(AutoTaskRunState.Done, hasResult: true)));
        Assert.Equal("nach dem Ergebnis wegen Zeitlimit beendet",
            AutoTaskRunPolicy.ForcedNote(AutoTaskRunState.TimeLimit, Outcome(AutoTaskRunState.Done, hasResult: true)));
        // Ohne Ergebnis sagt der Zustand es schon; ohne Beenden gibt es nichts zu sagen.
        Assert.Null(AutoTaskRunPolicy.ForcedNote(AutoTaskRunState.Stopped, Outcome(AutoTaskRunState.Error, hasResult: false)));
        Assert.Null(AutoTaskRunPolicy.ForcedNote(null, Outcome(AutoTaskRunState.Done, hasResult: true)));
    }

    [Fact]
    public void Ergebnis_in_der_Ausgabe_geht_vor_gestoppt_und_Zeitlimit()
    {
        // Endet Claude mit seinem Ergebnis, während der Ausführer beendet, gilt das gelesene Ergebnis.
        Assert.Equal(AutoTaskRunState.Done, AutoTaskRunPolicy.FinalState(AutoTaskRunState.Stopped, Outcome(AutoTaskRunState.Done, hasResult: true)));
        Assert.Equal(AutoTaskRunState.Error, AutoTaskRunPolicy.FinalState(AutoTaskRunState.TimeLimit, Outcome(AutoTaskRunState.Error, hasResult: true)));
        Assert.Equal(AutoTaskRunState.ToolDenied, AutoTaskRunPolicy.FinalState(AutoTaskRunState.TimeLimit, Outcome(AutoTaskRunState.ToolDenied, hasResult: true)));
        // Ohne Ergebnisnachricht: der Zustand, den der Ausführer ausgelöst hat.
        Assert.Equal(AutoTaskRunState.Stopped, AutoTaskRunPolicy.FinalState(AutoTaskRunState.Stopped, Outcome(AutoTaskRunState.Error, hasResult: false)));
        Assert.Equal(AutoTaskRunState.TimeLimit, AutoTaskRunPolicy.FinalState(AutoTaskRunState.TimeLimit, Outcome(AutoTaskRunState.Aborted, hasResult: false)));
        // Nicht beendet (StateAfterKill null) oder von selbst geendet: das gelesene Ergebnis.
        Assert.Equal(AutoTaskRunState.Error, AutoTaskRunPolicy.FinalState(null, Outcome(AutoTaskRunState.Error, hasResult: false)));
        Assert.Equal(AutoTaskRunState.Done, AutoTaskRunPolicy.FinalState(null, Outcome(AutoTaskRunState.Done, hasResult: true)));
        // Nur „gestoppt“ und „Zeitlimit“ setzt der Ausführer selbst.
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.FinalState(AutoTaskRunState.Done, Outcome(AutoTaskRunState.Done, false)));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.FinalState(AutoTaskRunState.Stopped, null!));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Laufzeit je Takt: Ruhezustand und Uhrsprünge zählen nicht zur Höchstdauer

    [Fact]
    public void Laufzeit_zaehlt_je_Takt_und_laesst_Luecken_ueber_30_s_aus()
    {
        var zero = TimeSpan.Zero;
        Assert.Equal(TimeSpan.FromSeconds(2), AutoTaskRunPolicy.AddRunTime(zero, At(10), At(10, 0, 2)));
        Assert.Equal(TimeSpan.FromSeconds(32), AutoTaskRunPolicy.AddRunTime(TimeSpan.FromSeconds(2), At(10), At(10, 0, 30)));   // genau 30 s zählen
        Assert.Equal(zero, AutoTaskRunPolicy.AddRunTime(zero, At(10), At(10, 0, 31)));                                          // Lücke: Ruhezustand, Uhr vor
        Assert.Equal(zero, AutoTaskRunPolicy.AddRunTime(zero, At(10), At(9)));                                                  // Uhr zurückgestellt
        Assert.Equal(zero, AutoTaskRunPolicy.AddRunTime(zero, At(10), At(10)));
        Assert.Equal(TimeSpan.FromSeconds(30), AutoTaskRunPolicy.MaxTickGap);
        // Gerechnet wird mit dem Zeitpunkt, nicht mit dem Offset.
        Assert.Equal(TimeSpan.FromSeconds(2), AutoTaskRunPolicy.AddRunTime(zero, At(10), new DateTimeOffset(2026, 11, 17, 9, 0, 2, TimeSpan.Zero)));
    }

    [Fact]
    public void Ruhezustand_beendet_einen_Lauf_nicht_am_Zeitlimit()
    {
        // Start 23:50 mit 30 min, der PC schläft von 00:00 bis 07:00. Nach dem Aufwachen läuft der Lauf
        // weiter, bis er 30 min Laufzeit hat (07:20), nicht sofort „Zeitlimit“.
        var start = new DateTimeOffset(2026, 11, 17, 23, 50, 0, Winter);
        var runTime = TimeSpan.Zero;
        var previous = start;
        DateTimeOffset now;
        for (now = start.AddSeconds(2); now <= start.AddMinutes(10); now = now.AddSeconds(2))
        {
            runTime = AutoTaskRunPolicy.AddRunTime(runTime, previous, now);
            previous = now;
        }
        Assert.Equal(TimeSpan.FromMinutes(10), runTime);
        var wake = new DateTimeOffset(2026, 11, 18, 7, 0, 0, Winter);
        runTime = AutoTaskRunPolicy.AddRunTime(runTime, previous, wake);
        previous = wake;
        Assert.Equal(TimeSpan.FromMinutes(10), runTime);
        Assert.False(AutoTaskRunPolicy.IsOverTime(runTime, 30, testing: false));
        // Uhr eine Stunde zurück: der Lauf läuft deshalb nicht länger.
        var back = wake.AddHours(-1);
        runTime = AutoTaskRunPolicy.AddRunTime(runTime, previous, back);
        previous = back;
        for (now = back.AddSeconds(2); now <= back.AddMinutes(20); now = now.AddSeconds(2))
        {
            runTime = AutoTaskRunPolicy.AddRunTime(runTime, previous, now);
            previous = now;
        }
        Assert.True(AutoTaskRunPolicy.IsOverTime(runTime, 30, testing: false));
    }

    [Fact]
    public void Zeitlimit_nach_Laufzeit_in_Minuten_und_in_Pruef_Sekunden()
    {
        Assert.False(AutoTaskRunPolicy.IsOverTime(TimeSpan.FromSeconds(1799), 30, testing: false));
        Assert.True(AutoTaskRunPolicy.IsOverTime(TimeSpan.FromMinutes(30), 30, testing: false));
        Assert.False(AutoTaskRunPolicy.IsOverTime(TimeSpan.FromSeconds(29), 30, testing: true));
        Assert.True(AutoTaskRunPolicy.IsOverTime(TimeSpan.FromSeconds(30), 30, testing: true));
        Assert.False(AutoTaskRunPolicy.IsOverTime(TimeSpan.Zero, 5, testing: true));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.IsOverTime(TimeSpan.FromHours(1), 0, testing: false));
    }

    [Fact]
    public void Uebernommene_Waise_beginnt_mit_der_Zeit_seit_ihrem_Start()
    {
        // Beim Übernehmen kennt der neue Ausführer nur Started (Wanduhr); danach zählt er je Takt.
        Assert.Equal(TimeSpan.FromMinutes(20), AutoTaskRunPolicy.RunTimeAtAdoption(Run(At(10)), At(10, 20)));
        Assert.Equal(TimeSpan.Zero, AutoTaskRunPolicy.RunTimeAtAdoption(Run(null), At(10, 20)));
        Assert.Equal(TimeSpan.Zero, AutoTaskRunPolicy.RunTimeAtAdoption(Run(At(10)), At(9)));   // Uhr zurückgestellt
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.RunTimeAtAdoption(null!, At(9)));
    }

    [Fact]
    public void Texte_fuer_abgelehnte_Regeln_und_Startfehler()
    {
        Assert.Equal("Regeln ungültig: Eine Regel darf kein Komma enthalten.",
                     AutoTaskRunPolicy.RulesRejectedDetail("Eine Regel darf kein Komma enthalten."));
        Assert.Equal("Claude ließ sich nicht starten (Windows-Fehler 267)", AutoTaskRunPolicy.StartFailedDetail(267));
        Assert.Equal("Claude ließ sich nicht starten", AutoTaskRunPolicy.StartFailedDetail(null));
        Assert.Equal(@"Claude ließ sich nicht starten: Programmdatei nicht gefunden (C:\npm\claude.exe)",
                     AutoTaskRunPolicy.StartFailedDetail(2, @"C:\npm\claude.exe"));
        Assert.Equal("Claude ließ sich nicht starten: Programmdatei nicht gefunden", AutoTaskRunPolicy.StartFailedDetail(3, null));
        Assert.Equal("Claude ließ sich nicht starten (Windows-Fehler 5)", AutoTaskRunPolicy.StartFailedDetail(5, @"C:\x.exe"));
        Assert.True(AutoTaskRunPolicy.IsProgramNotFound(2));
        Assert.True(AutoTaskRunPolicy.IsProgramNotFound(3));
        Assert.False(AutoTaskRunPolicy.IsProgramNotFound(5));
        Assert.False(AutoTaskRunPolicy.IsProgramNotFound(null));
        Assert.Equal("Regeln nicht gespeichert: Aufgaben-Datei belegt oder unlesbar", AutoTaskRunPolicy.RulesNotSavedDetail);
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.RulesRejectedDetail(null!));
    }

    [Fact]
    public void Hoechstdauer_eines_uebernommenen_Laufs()
    {
        // Aus der Aufgabe, wenn es sie noch gibt und der Wert gültig ist; sonst der Standard (30 min).
        Assert.Equal(AutoTask.DefaultMaxMinutes, AutoTaskRunPolicy.MaxMinutesOf(null));
        Assert.Equal(45, AutoTaskRunPolicy.MaxMinutesOf(Task() with { MaxMinutes = 45 }));
        Assert.Equal(AutoTask.MinMaxMinutes, AutoTaskRunPolicy.MaxMinutesOf(Task() with { MaxMinutes = AutoTask.MinMaxMinutes }));
        Assert.Equal(AutoTask.MaxMaxMinutes, AutoTaskRunPolicy.MaxMinutesOf(Task() with { MaxMinutes = AutoTask.MaxMaxMinutes }));
        // Von Hand bearbeitet: außerhalb 5–240 gilt der Standard (IsOverTime verlangt mindestens 1).
        Assert.Equal(AutoTask.DefaultMaxMinutes, AutoTaskRunPolicy.MaxMinutesOf(Task() with { MaxMinutes = 0 }));
        Assert.Equal(AutoTask.DefaultMaxMinutes, AutoTaskRunPolicy.MaxMinutesOf(Task() with { MaxMinutes = 241 }));
    }

    [Fact]
    public void Zustandswoerter_wie_im_Entwurf()
    {
        Assert.Equal("wartet", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Waiting));
        Assert.Equal("läuft", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Running));
        Assert.Equal("fertig", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Done));
        Assert.Equal("Werkzeug abgelehnt", AutoTaskRunPolicy.StateWord(AutoTaskRunState.ToolDenied));
        Assert.Equal("Kontingent erschöpft", AutoTaskRunPolicy.StateWord(AutoTaskRunState.QuotaExhausted));
        Assert.Equal("Fehler", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Error));
        Assert.Equal("Kostengrenze", AutoTaskRunPolicy.StateWord(AutoTaskRunState.BudgetLimit));
        Assert.Equal("Zeitlimit", AutoTaskRunPolicy.StateWord(AutoTaskRunState.TimeLimit));
        Assert.Equal("gestoppt", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Stopped));
        Assert.Equal("abgebrochen", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Aborted));
        // Ein unbekannter Wert wirft nicht (Protokoll).
        Assert.Equal("99", AutoTaskRunPolicy.StateWord((AutoTaskRunState)99));
    }

    [Fact]
    public void Ausgeschalteter_Ausfuehrer_holt_nur_Stoppen_ab()
    {
        // run-now und allow-and-run bleiben liegen (das Fenster nimmt sie nach 10 s zurück und zeigt den Hinweis).
        Assert.True(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.Stop, enabled: false));
        Assert.False(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.RunNow, enabled: false));
        Assert.False(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.AllowAndRun, enabled: false));
        Assert.True(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.RunNow, enabled: true));
        Assert.True(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.AllowAndRun, enabled: true));
        Assert.True(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.Stop, enabled: true));
    }

    [Fact]
    public void Ausgeschaltet_bleibt_die_neue_Art_liegen()
    {
        // Schutztest, vorher grün: „allow-auto-and-run“ wie „allow-and-run“ –
        // ausgeschaltet bleibt sie liegen, eingeschaltet holt er sie ab.
        Assert.Equal("allow-auto-and-run", AutoTaskRequest.AllowAutoAndRun);
        Assert.False(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.AllowAutoAndRun, enabled: false));
        Assert.True(AutoTaskRunPolicy.TakesRequest(AutoTaskRequest.AllowAutoAndRun, enabled: true));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Aufgabe genau während des Starts ihres Laufs gelöscht (CheckRunTask)

    private static AutoTaskFile Tasks(params AutoTask[] tasks) => new(tasks, [], Unreadable: false);

    private static readonly AutoTaskFile UnreadableTasks = new([], ["Die Aufgaben-Datei ist kein gültiges UTF-8; sie wird nicht verändert."], Unreadable: true);

    [Fact]
    public void Lauf_mit_Aufgabe_und_geschriebenem_run_json_laeuft_weiter()
        => Assert.Equal(RunTaskCheck.Keep, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task("0000000b"), Task()), folderExists: true, recordWritten: true));

    [Fact]
    public void Aufgabe_fehlt_in_lesbarer_Datei_Lauf_wird_beendet()
    {
        // Das Löschen kam vor dem Nachlesen: sein Unfinished sah run.json womöglich noch nicht (kein „stop“).
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task("0000000b")), folderExists: true, recordWritten: true));
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(), folderExists: true, recordWritten: true));
        // Auch solange run.json noch aussteht: beenden ist immer richtig, wenn die Aufgabe fehlt.
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task("0000000b")), folderExists: true, recordWritten: false));
    }

    [Fact]
    public void Unlesbarer_Eintrag_zaehlt_wie_beim_Abholen_als_fehlend()
    {
        // Wie Resolve: eine Aufgabe, deren Eintrag unlesbar ist, steht nicht in Tasks (nur eine Warnung ohne Kennung).
        var file = new AutoTaskFile([Task("0000000b")], ["Eintrag 2 der Aufgaben-Datei ist unlesbar und bleibt unverändert: x"], Unreadable: false);
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, file, folderExists: true, recordWritten: true));
    }

    [Fact]
    public void Laufordner_fehlt_Lauf_wird_beendet()
    {
        // Das Löschen nahm den Ordner samt Läufen weg, bevor run.json stand: niemand sähe den Lauf.
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task()), folderExists: false, recordWritten: true));
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task()), folderExists: false, recordWritten: false));
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, UnreadableTasks, folderExists: false, recordWritten: true));
    }

    [Fact]
    public void Unlesbare_Datei_beendet_nie_und_prueft_spaeter()
    {
        // nie wegen einer unlesbaren Datei beenden; die Prüfung bleibt offen, bis sie lesbar ist.
        Assert.Equal(RunTaskCheck.Recheck, AutoTaskRunPolicy.CheckRunTask(Id, UnreadableTasks, folderExists: true, recordWritten: true));
        Assert.Equal(RunTaskCheck.Recheck, AutoTaskRunPolicy.CheckRunTask(Id, UnreadableTasks, folderExists: true, recordWritten: false));
    }

    [Fact]
    public void Ohne_geschriebenes_run_json_bleibt_die_Pruefung_offen()
    {
        // Solange run.json aussteht, sieht Unfinished des Löschens den Lauf nicht: „weiterlaufen“ gilt erst, wenn die
        // Aufgabe nach dem Schreiben noch dasteht.
        Assert.Equal(RunTaskCheck.Recheck, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task()), folderExists: true, recordWritten: false));
    }

    [Fact]
    public void Pruefung_der_Aufgabe_vergleicht_genau_und_prueft_Argumente()
    {
        // Nur dieselbe Kennung zählt (ordinal), eine ähnliche nicht.
        Assert.Equal(RunTaskCheck.Stop, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(Task("000000a0")), folderExists: true, recordWritten: true));
        Assert.Equal(RunTaskCheck.Keep, AutoTaskRunPolicy.CheckRunTask(Id, Tasks(null!, Task()), folderExists: true, recordWritten: true));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.CheckRunTask(null!, Tasks(), folderExists: true, recordWritten: true));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.CheckRunTask(Id, null!, folderExists: true, recordWritten: true));
    }

    [Fact]
    public void Fortsetzen_derselben_Sitzung_wird_fuenf_Sekunden_ignoriert()
    {
        // ein Doppelklick auf „Im Gespräch fortsetzen“ startet nur ein Cockpit.
        var guard = new AutoTaskContinueGuard();
        var t0 = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);
        Assert.True(guard.TryEnter("0000000a/20261117-080000", t0));
        Assert.False(guard.TryEnter("0000000a/20261117-080000", t0.AddMilliseconds(300)));
        Assert.False(guard.TryEnter("0000000a/20261117-080000", t0.AddSeconds(4.9)));
        Assert.True(guard.TryEnter("0000000b/20261117-080000", t0.AddSeconds(1)));   // andere Sitzung
        Assert.True(guard.TryEnter("0000000a/20261117-080000", t0.AddSeconds(5)));
        Assert.True(guard.TryEnter("0000000a/20261117-080000", t0.AddSeconds(-1)));   // Uhr zurück: nicht sperren
    }

    [Fact]
    public void Fortsetzen_nach_abgelehnter_Startsperre_wieder_frei()
    {
        // Lehnt die Startsperre der Zentrale den Druck nach dem Ziel ab, gibt der
        // Host den Lauf frei – ein zweiter Druck binnen 5 s gilt dann nicht als „eben erst angenommen“.
        var guard = new AutoTaskContinueGuard();
        var t0 = new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.Zero);
        Assert.True(guard.TryEnter("0000000a/20261122-080000", t0));
        Assert.True(guard.TryEnter("0000000b/20261122-080000", t0));
        guard.Forget("0000000a/20261122-080000");
        Assert.True(guard.TryEnter("0000000a/20261122-080000", t0.AddSeconds(1)));    // freigegeben
        Assert.False(guard.TryEnter("0000000b/20261122-080000", t0.AddSeconds(1)));   // der andere Lauf bleibt gesperrt
        guard.Forget("0000000c/20261122-080000");                                    // unbekannt: nichts
        Assert.Throws<ArgumentNullException>(() => guard.Forget(null!));
    }

    [Fact]
    public void Erlauben_bei_offenem_Vorschlag_wird_abgelehnt()
    {
        var task = Task() with { Active = false, ClaudeChangedAt = At(9), NeedsReview = true, ProposedTools = ["Bash(git log *)"] };

        var after = AutoTaskRunPolicy.AllowRules(task, ["Read"], At(8), out var error);

        Assert.Equal(HostTexts.TaskNeedsReview, error);   // die „bitte prüfen“-Sperre, nicht irgendein Fehler
        Assert.Same(task, after);
        Assert.Equal(["Bash(git log *)"], after.ProposedTools);
        Assert.Empty(after.AllowedTools);
        Assert.Same(task, AutoTaskRunPolicy.AllowRules(task, ["Read"], ApprovalMode.Auto, At(8), out error));
        Assert.Equal(HostTexts.TaskNeedsReview, error);
        Assert.Same(task, AutoTaskRunPolicy.AllowRulesWithReason(task, ["Read"], At(8), out var rejection));
        Assert.Equal(AutoTaskRunNote.NeedsReview(), rejection);
    }
}
