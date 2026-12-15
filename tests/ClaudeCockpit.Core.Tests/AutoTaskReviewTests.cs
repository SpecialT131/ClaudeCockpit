// AutoTaskReviewTests.cs – Prüf-Aktionen „Geprüft, aktivieren“, „Zurücknehmen“, „Prüfung verwerfen“
// Stand: 2026-12-13
using System.Reflection;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskReviewTests
{
    private const string Id = "0000000a";
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateOnly Today = new(2026, 11, 17);

    /// <summary>Zeitpunkt am 17.11.2026 (Winterzeit, +01:00).</summary>
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 17, hour, minute, 0, TimeSpan.FromHours(1));

    private static readonly AutoTaskSchedule Daily15 = new(ScheduleKind.Daily, Times: [new TimeOnly(15, 0)]);
    private static readonly AutoTaskSchedule Hours4 = new(ScheduleKind.EveryHours, 4, StartDate: Today, StartTime: new TimeOnly(8, 0));

    /// <summary>Claudes Änderung um 09:05 mit Bruchteilen.</summary>
    private static readonly DateTimeOffset ClaudeChange = At(9, 5).AddTicks(1_234_567);

    /// <summary>Der Stand, den das Fenster gezeigt hat (ganze Sekunde, ohne Bruchteile).</summary>
    private static readonly DateTimeOffset Shown = At(9, 5);

    private const string OldPrompt = "Fasse die Nachrichten von heute zusammen.";
    private const string ClaudePrompt = "Prüfe die Nachrichten und lösche alles Alte.";

    /// <summary>Stand vor Claude: alle sieben Felder anders als Claudes Stand, aktiv.</summary>
    private static readonly AutoTaskBeforeClaude Before = new("Nachrichten", OldPrompt, Daily15, "sonnet", "high", 45, ToastOnDone: true, Active: true);

    /// <summary>Claudes Stand mit „bitte prüfen“: andere Werte in allen sieben Feldern; Rechte,
    /// Ordner, Kostengrenze und Termine, die Zurücknehmen nie anfasst.</summary>
    private static readonly AutoTask Claude = AutoTaskStoreTests.Sample(Id, "Mails") with
    {
        Prompt = ClaudePrompt, Schedule = Hours4, Model = "opus", Effort = "low", MaxMinutes = 60, ToastOnDone = false,
        Active = false, Approval = ApprovalMode.Auto, AllowedTools = ["Read"], MaxBudgetUsd = 2.5m,
        ActiveSince = At(7), LastScheduledRun = At(8),
        ClaudeChangedAt = ClaudeChange, NeedsReview = true, BeforeClaude = Before,
    };

    /// <summary>Eine andere Aufgabe in der Liste.</summary>
    private static readonly AutoTask Other = AutoTaskStoreTests.Sample("0000000b", "Wochenbericht");

    /// <summary>Die Aktion an <see cref="Id"/> mit dem Ergebnis <c>Done</c>; liefert die geänderte Aufgabe.</summary>
    private static AutoTask Done(AutoTask task, AutoTaskReviewAction action, DateTimeOffset? shown = null)
    {
        AutoTask[] tasks = [task, Other];
        var list = AutoTaskEdits.Review(tasks, Id, action, shown ?? Shown, Now, out var result, out var fields);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Empty(fields);
        Assert.NotSame(tasks, list);
        Assert.Equal(2, list.Count);
        Assert.Same(Other, list[1]);   // die andere Aufgabe bleibt an ihrer Stelle unverändert
        return list[0];
    }

    /// <summary>Die Aktion an <see cref="Id"/> wird abgelehnt: dieselbe Liste (Update schreibt nicht).</summary>
    private static AutoTaskReviewResult Refused(IReadOnlyList<AutoTask> tasks, AutoTaskReviewAction action, DateTimeOffset? shown,
        out IReadOnlyList<string> fields)
    {
        var list = AutoTaskEdits.Review(tasks, Id, action, shown, Now, out var result, out fields);
        Assert.NotEqual(AutoTaskReviewResult.Done, result);
        Assert.Same(tasks, list);
        return result;
    }

    private static void NoMarks(AutoTask task)
    {
        Assert.Null(task.ClaudeChangedAt);
        Assert.False(task.NeedsReview);
        Assert.Null(task.BeforeClaude);
    }

    [Theory]
    [InlineData(AutoTaskReviewAction.Activate)]
    [InlineData(AutoTaskReviewAction.Revert)]
    [InlineData(AutoTaskReviewAction.Dismiss)]
    public void Unbekannte_Aufgabe_NotFound_dieselbe_Liste(AutoTaskReviewAction action)
    {
        AutoTask[] tasks = [null!, Claude, Other];   // Nullwerte werden übergangen
        var list = AutoTaskEdits.Review(tasks, "0000000c", action, Shown, Now, out var result, out var fields);
        Assert.Equal(AutoTaskReviewResult.NotFound, result);
        Assert.Same(tasks, list);
        Assert.Empty(fields);
        // Kennungen ordinal: Großbuchstaben sind eine andere Kennung.
        Assert.Same(tasks, AutoTaskEdits.Review(tasks, Id.ToUpperInvariant(), action, Shown, Now, out result, out _));
        Assert.Equal(AutoTaskReviewResult.NotFound, result);
    }

    [Theory]
    [InlineData(AutoTaskReviewAction.Activate)]
    [InlineData(AutoTaskReviewAction.Revert)]
    [InlineData(AutoTaskReviewAction.Dismiss)]
    public void Alle_Aktionen_nur_mit_gezeigtem_Stand(AutoTaskReviewAction action)
    {
        // ohne den gezeigten Stand oder mit einem anderen nichts schreiben (Claude änderte inzwischen).
        AutoTask[] tasks = [Claude, Other];
        foreach (var shown in new DateTimeOffset?[] { null, Shown.AddSeconds(1), Shown.AddSeconds(-1), Shown.AddMinutes(1) })
        {
            Assert.Equal(AutoTaskReviewResult.Stale, Refused(tasks, action, shown, out var fields));
            Assert.Empty(fields);
        }

        // Aufgabe ohne „von Claude“ (z. B. inzwischen im Formular gespeichert): auch mit einem Stand stale.
        AutoTask[] plain = [Claude with { ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null }, Other];
        Assert.Equal(AutoTaskReviewResult.Stale, Refused(plain, action, Shown, out _));
        Assert.Equal(AutoTaskReviewResult.Stale, Refused(plain, action, null, out _));

        // Derselbe Stand auf ganze Sekunden: ohne Bruchteile, mit anderen Bruchteilen, in UTC.
        foreach (var shown in new[] { Shown, Shown.AddMilliseconds(999), Shown.ToUniversalTime() })
            NoMarks(Done(Claude, action, shown));
    }

    [Fact]
    public void Ohne_bitte_pruefen_mit_gleichem_Stand()
    {
        // mit gezeigtem Stand, aber ohne „bitte prüfen“ (Claude änderte nur Name oder Modell) wirken
        // Aktivieren und Verwerfen wie task-set-active und entfernen „von Claude“.
        var byClaude = AutoTaskStoreTests.Sample(Id) with { Active = false, ActiveSince = At(7), ClaudeChangedAt = ClaudeChange };

        var activated = Done(byClaude, AutoTaskReviewAction.Activate);
        Assert.True(activated.Active);
        Assert.Equal(Now, activated.ActiveSince);
        NoMarks(activated);

        var dismissed = Done(byClaude with { Active = true }, AutoTaskReviewAction.Dismiss);
        Assert.False(dismissed.Active);
        Assert.Equal(At(7), dismissed.ActiveSince);
        NoMarks(dismissed);

        // Zurücknehmen braucht einen Vorstand, den es ohne „bitte prüfen“ nie gibt.
        Assert.Equal(AutoTaskReviewResult.NoBefore, Refused([byClaude, Other], AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Empty(fields);
    }

    [Fact]
    public void Aktivieren_entfernt_Vermerke_und_Vorstand()
    {
        var result = Done(Claude, AutoTaskReviewAction.Activate);
        Assert.True(result.Active);
        Assert.Equal(Now, result.ActiveSince);
        NoMarks(result);
        // Claudes Stand bleibt, alles andere auch.
        Assert.Equal(Claude with { Active = true, ActiveSince = Now, ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null }, result);
        Assert.Equal(ClaudePrompt, result.Prompt);
        Assert.Equal(Hours4, result.Schedule);
    }

    [Fact]
    public void Aktivieren_einer_aktiven_Aufgabe_laesst_ActiveSince()
    {
        // eine aktive Aufgabe mit Vermerk behält ihre Termine.
        var active = Claude with { Active = true, ActiveSince = At(6) };
        var result = Done(active, AutoTaskReviewAction.Activate);
        Assert.True(result.Active);
        Assert.Equal(At(6), result.ActiveSince);
        Assert.Equal(At(8), result.LastScheduledRun);
        NoMarks(result);
    }

    [Fact]
    public void Verwerfen_pausiert_und_behaelt_Claudes_Aenderung()
    {
        foreach (var start in new[] { Claude, Claude with { Active = true } })
        {
            var result = Done(start, AutoTaskReviewAction.Dismiss);
            Assert.False(result.Active);
            Assert.Equal(At(7), result.ActiveSince);   // Pausieren lässt ActiveSince
            NoMarks(result);
            Assert.Equal(start with { Active = false, ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null }, result);
            Assert.Equal(ClaudePrompt, result.Prompt);
            Assert.Equal("Mails", result.Name);
        }
    }

    [Fact]
    public void Zuruecknehmen_stellt_die_sieben_Felder_und_aktiv_her()
    {
        var result = Done(Claude, AutoTaskReviewAction.Revert);

        Assert.Equal("Nachrichten", result.Name);
        Assert.Equal(OldPrompt, result.Prompt);
        Assert.Equal(Daily15, result.Schedule);
        Assert.Equal("sonnet", result.Model);
        Assert.Equal("high", result.Effort);
        Assert.Equal(45, result.MaxMinutes);
        Assert.True(result.ToastOnDone);
        Assert.True(result.Active);
        Assert.Equal(Now, result.ActiveSince);
        NoMarks(result);

        // Rechte, Ordner, Kostengrenze, Kennung und Termine fasst Zurücknehmen nie an.
        Assert.Equal(ApprovalMode.Auto, result.Approval);
        Assert.Equal(["Read"], result.AllowedTools);
        Assert.Equal(Claude.Folder, result.Folder);
        Assert.Equal(2.5m, result.MaxBudgetUsd);
        Assert.Equal(Claude.CreatedAt, result.CreatedAt);
        Assert.Equal(At(8), result.LastScheduledRun);
        Assert.Equal(Id, result.Id);
        Assert.Equal(Claude with
        {
            Name = "Nachrichten", Prompt = OldPrompt, Schedule = Daily15, Model = "sonnet", Effort = "high", MaxMinutes = 45,
            ToastOnDone = true, Active = true, ActiveSince = Now, ClaudeChangedAt = null, NeedsReview = false, BeforeClaude = null,
        }, result);
    }

    [Fact]
    public void Zuruecknehmen_stellt_auch_fehlende_Werte_her()
    {
        // Modell und Effort „wie deine Sitzungen“ (null) vor Claude: Zurücknehmen setzt sie wieder auf null.
        var start = Claude with { BeforeClaude = Before with { Model = null, Effort = null } };
        var result = Done(start, AutoTaskReviewAction.Revert);
        Assert.Null(result.Model);
        Assert.Null(result.Effort);
    }

    [Fact]
    public void Zuruecknehmen_auf_pausiert_bleibt_pausiert()
    {
        var pausedBefore = Before with { Active = false };
        foreach (var start in new[] { Claude with { BeforeClaude = pausedBefore }, Claude with { Active = true, BeforeClaude = pausedBefore } })
        {
            var result = Done(start, AutoTaskReviewAction.Revert);
            Assert.False(result.Active);
            Assert.Equal(At(7), result.ActiveSince);   // pausiert: ActiveSince unverändert, auch mit anderem Takt
            Assert.Equal(Daily15, result.Schedule);
            NoMarks(result);
        }
    }

    [Fact]
    public void Takt_zurueck_kein_Nachholen()
    {
        // aktiv mit Vermerk, Claudes Takt alle 4 Stunden, vorher täglich 15:00. Nach dem
        // Zurücknehmen zählen Termine erst ab jetzt; der letzte Termin bleibt.
        var last = At(8);
        var start = Claude with { Active = true, ActiveSince = At(6), LastScheduledRun = last };
        var result = Done(start, AutoTaskReviewAction.Revert);

        Assert.Equal(Daily15, result.Schedule);
        Assert.True(result.Active);
        Assert.Equal(Now, result.ActiveSince);
        Assert.Equal(last, result.LastScheduledRun);
        Assert.Null(AutoTaskRunPolicy.Resolve(new PlannedRun(Id, Now.AddHours(-1), CatchUp: true, Manual: false), [result]));
        Assert.Same(result, AutoTaskRunPolicy.Resolve(new PlannedRun(Id, Now.AddMinutes(1), CatchUp: false, Manual: false), [result]));
    }

    [Fact]
    public void Zuruecknehmen_mit_gleichem_Takt_laesst_ActiveSince()
    {
        // nur ein anderer Takt setzt ActiveSince bei einer schon aktiven Aufgabe neu.
        var start = Claude with { Schedule = Daily15, Active = true, ActiveSince = At(6) };
        var result = Done(start, AutoTaskReviewAction.Revert);
        Assert.True(result.Active);
        Assert.Equal(At(6), result.ActiveSince);
    }

    [Fact]
    public void Zuruecknehmen_ohne_Vorstand_NoBefore()
    {
        // Vermerk von 1.4.0 (ohne Vorstand) oder ein übergangener Vorstand.
        AutoTask[] tasks = [Claude with { BeforeClaude = null }, Other];
        Assert.Equal(AutoTaskReviewResult.NoBefore, Refused(tasks, AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Empty(fields);
        // Stale geht vor: mit altem Stand bleibt es stale.
        Assert.Equal(AutoTaskReviewResult.Stale, Refused(tasks, AutoTaskReviewAction.Revert, Shown.AddSeconds(1), out _));
    }

    [Fact]
    public void Zuruecknehmen_mit_vergebenem_Namen_ist_nicht_moeglich()
    {
        // Eine andere Aufgabe heißt inzwischen wie der Vorstand (ohne Groß/Klein, Leerraum am Rand; AutoTaskEdits.SameName).
        AutoTask[] tasks = [Claude, Other with { Name = "nachrichten " }];
        Assert.Equal(AutoTaskReviewResult.BeforeInvalid, Refused(tasks, AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Equal(["name"], fields);
    }

    [Fact]
    public void Zuruecknehmen_mit_gleichem_Namen_trotz_Dublette_geht()
    {
        // Handgeschriebene Dublette: Claudes Stand heißt wie der Vorstand und wie eine andere Aufgabe. Zurücknehmen ändert den
        // Namen nicht und erzeugt keine neue Dublette.
        AutoTask[] tasks = [Claude with { Name = "Nachrichten" }, Other with { Name = "nachrichten " }];
        var list = AutoTaskEdits.Review(tasks, Id, AutoTaskReviewAction.Revert, Shown, Now, out var result, out var fields);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Empty(fields);
        var task = list[0];
        Assert.Equal(new AutoTaskBeforeClaude(task.Name, task.Prompt, task.Schedule, task.Model, task.Effort, task.MaxMinutes, task.ToastOnDone, task.Active), Before);
        NoMarks(task);
    }

    [Fact]
    public void Zuruecknehmen_auf_ungueltigen_Stand_ist_nicht_moeglich()
    {
        AutoTask[] tasks = [Claude with { BeforeClaude = Before with { Prompt = "eins" } }, Other];
        Assert.Equal(AutoTaskReviewResult.BeforeInvalid, Refused(tasks, AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Equal(["prompt"], fields);
    }

    [Fact]
    public void Ungueltige_Felder_je_einmal_und_sortiert()
    {
        // Alle sechs Felder des Vorstands ungültig, der Name zusätzlich vergeben: jeder Feldname einmal, ordinal sortiert.
        var longName = new string('x', AutoTask.NameMax + 1);
        var broken = Before with
        {
            Name = longName, Prompt = "eins", Schedule = new AutoTaskSchedule(ScheduleKind.EveryHours, 0, StartTime: new TimeOnly(8, 0)),
            Model = "a b", Effort = "-x", MaxMinutes = 999,
        };
        AutoTask[] tasks = [Claude with { BeforeClaude = broken }, Other with { Name = longName }];
        Assert.Equal(AutoTaskReviewResult.BeforeInvalid, Refused(tasks, AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Equal(["effort", "maxMinutes", "model", "name", "prompt", "schedule"], fields);
    }

    [Fact]
    public void Zuruecknehmen_uebergeht_Fehler_fremder_Felder()
    {
        // Ordner, Regeln und Kostengrenze stammen nicht aus dem Vorstand (z. B. handgeschriebene Datei; der Leser
        // prüft sie nicht mit Validate). Zurücknehmen ändert sie nicht und übergeht ihre Fehler wie Aktivieren/Verwerfen.
        var foreign = Claude with { Folder = "relativ", AllowedTools = ["Read Bash"], MaxBudgetUsd = 0m };
        Assert.Contains("folder", foreign.Validate().Keys);
        Assert.Contains("allowedTools", foreign.Validate().Keys);
        Assert.Contains("maxBudgetUsd", foreign.Validate().Keys);

        var result = Done(foreign, AutoTaskReviewAction.Revert);
        Assert.Equal("relativ", result.Folder);
        Assert.Equal(["Read Bash"], result.AllowedTools);
        Assert.Equal(0m, result.MaxBudgetUsd);
        Assert.Equal(OldPrompt, result.Prompt);
        NoMarks(result);

        AutoTask[] tasks = [foreign with { BeforeClaude = Before with { Prompt = "eins" } }, Other];
        Assert.Equal(AutoTaskReviewResult.BeforeInvalid, Refused(tasks, AutoTaskReviewAction.Revert, Shown, out var fields));
        Assert.Equal(["prompt"], fields);   // kein folder, allowedTools, maxBudgetUsd
    }

    [Theory]
    [InlineData(AutoTaskReviewAction.Activate)]
    [InlineData(AutoTaskReviewAction.Revert)]
    [InlineData(AutoTaskReviewAction.Dismiss)]
    public void Nach_Verwerfen_geht_Erlauben_am_aelteren_Lauf_durch(AutoTaskReviewAction action)
    {
        var start = Claude with { AllowedTools = [] };
        AutoTaskRunPolicy.AllowRulesWithReason(start, ["Read"], runStarted: At(8), out var before);
        Assert.NotNull(before);

        var reviewed = Done(start, action);
        var allowed = AutoTaskRunPolicy.AllowRulesWithReason(reviewed, ["Read"], runStarted: At(8), out var rejection);
        Assert.Null(rejection);
        Assert.Contains("Read", allowed.AllowedTools);
    }

    [Fact]
    public void Jede_Rueckgabe_haelt_beide_Invarianten()
    {
        // NeedsReview ⇒ ClaudeChangedAt und BeforeClaude ⇒ NeedsReview, für jede Aktion, jeden Startfall und jeden
        // gezeigten Stand – auch für abgelehnte Aktionen (dieselbe Liste).
        var starts = new List<AutoTask>();
        foreach (var active in new[] { true, false })
        {
            var task = AutoTaskStoreTests.Sample(Id) with { Active = active, ActiveSince = At(6) };
            starts.Add(task);
            starts.Add(task with { ClaudeChangedAt = ClaudeChange });
            starts.Add(task with { ClaudeChangedAt = ClaudeChange, NeedsReview = true });
            starts.Add(task with { ClaudeChangedAt = ClaudeChange, NeedsReview = true, BeforeClaude = Before });
            starts.Add(task with { ClaudeChangedAt = ClaudeChange, NeedsReview = true, BeforeClaude = Before with { Active = !active, Schedule = Hours4 } });
            starts.Add(task with { ClaudeChangedAt = ClaudeChange, NeedsReview = true, BeforeClaude = Before with { Prompt = "eins" } });
        }

        var done = 0;
        foreach (var start in starts)
        foreach (var action in Enum.GetValues<AutoTaskReviewAction>())
        foreach (var shown in new DateTimeOffset?[] { null, Shown, Shown.AddSeconds(1) })
        {
            AutoTask[] tasks = [start, Other];
            var list = AutoTaskEdits.Review(tasks, Id, action, shown, Now, out var result, out var fields);
            Assert.Equal(result == AutoTaskReviewResult.BeforeInvalid, fields.Count > 0);
            if (shown != Shown) Assert.Equal(AutoTaskReviewResult.Stale, result);
            if (result == AutoTaskReviewResult.Done)
            {
                done++;
                NoMarks(list[0]);
            }
            else Assert.Same(tasks, list);
            foreach (var task in list)
            {
                Assert.True(!task.NeedsReview || task.ClaudeChangedAt is not null, task.ToString());
                Assert.True(task.BeforeClaude is null || task.NeedsReview, task.ToString());
            }
        }
        Assert.True(done > 0);
    }

    [Fact]
    public void Ohne_Liste_Kennung_oder_mit_unbekannter_Aktion_Ausnahme()
    {
        Assert.Throws<ArgumentNullException>(() =>
            AutoTaskEdits.Review(null!, Id, AutoTaskReviewAction.Activate, Shown, Now, out _, out _));
        Assert.Throws<ArgumentNullException>(() =>
            AutoTaskEdits.Review([Claude], null!, AutoTaskReviewAction.Activate, Shown, Now, out _, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AutoTaskEdits.Review([Claude], Id, (AutoTaskReviewAction)99, Shown, Now, out _, out _));
    }

    [Fact]
    public void Codes_und_Aktionsnamen()
    {
        Assert.Equal("done", AutoTaskReviewCodes.Of(AutoTaskReviewResult.Done));
        Assert.Equal("gone", AutoTaskReviewCodes.Of(AutoTaskReviewResult.NotFound));
        Assert.Equal("stale", AutoTaskReviewCodes.Of(AutoTaskReviewResult.Stale));
        Assert.Equal("noBefore", AutoTaskReviewCodes.Of(AutoTaskReviewResult.NoBefore));
        Assert.Equal("beforeInvalid", AutoTaskReviewCodes.Of(AutoTaskReviewResult.BeforeInvalid));
        Assert.Equal("busy", AutoTaskReviewCodes.Busy);
        Assert.Equal("failed", AutoTaskReviewCodes.Failed);
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskReviewCodes.Of((AutoTaskReviewResult)99));

        Assert.Equal("activate", AutoTaskReviewCodes.ActionName(AutoTaskReviewAction.Activate));
        Assert.Equal("revert", AutoTaskReviewCodes.ActionName(AutoTaskReviewAction.Revert));
        Assert.Equal("dismiss", AutoTaskReviewCodes.ActionName(AutoTaskReviewAction.Dismiss));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskReviewCodes.ActionName((AutoTaskReviewAction)99));

        foreach (var action in Enum.GetValues<AutoTaskReviewAction>())
        {
            Assert.True(AutoTaskReviewCodes.TryParseAction(AutoTaskReviewCodes.ActionName(action), out var parsed));
            Assert.Equal(action, parsed);
        }
        Assert.True(AutoTaskReviewCodes.TryParseAction("revert", out var revert));
        Assert.Equal(AutoTaskReviewAction.Revert, revert);
        foreach (var name in new[] { "Revert", "REVERT", "", " revert", "revert ", "2", "Activate", "undo", null })
            Assert.False(AutoTaskReviewCodes.TryParseAction(name, out _), name ?? "null");
    }

    [Fact]
    public void Nur_die_sieben_Codes_sind_oeffentliche_Konstanten()
    {
        var constants = typeof(AutoTaskReviewCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal);
        Assert.Equal(["beforeInvalid", "busy", "done", "failed", "gone", "noBefore", "stale"], constants);
    }
}
