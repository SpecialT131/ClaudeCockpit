// McpTaskEditsTests.cs
// Stand: 2026-12-17
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Mcp;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpTaskEditsTests
{
    // „jetzt“ mit Bruchteilen: „von Claude“ steht auf ganzen Sekunden, CreatedAt und ActiveSince wie übergeben.
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 11, 17, 10, 0, 5, TimeSpan.FromHours(1)).AddTicks(1_234_567);
    private static readonly DateTimeOffset Stamp = new(2026, 11, 17, 10, 0, 5, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset Later = new DateTimeOffset(2026, 11, 17, 11, 30, 0, TimeSpan.FromHours(1)).AddTicks(9_999_999);
    private static readonly DateTimeOffset LaterStamp = new(2026, 11, 17, 11, 30, 0, TimeSpan.FromHours(1));
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 9, 0, 0, TimeSpan.FromHours(1));   // wie AutoTaskStoreTests.Sample
    private static readonly DateOnly Today = new(2026, 11, 17);
    private const string Folder = @"C:\Projekte\Sitzung";
    private const string Prompt = "Fasse die Mails von heute zusammen.";
    private const string NewPrompt = "Prüfe die Mails und lösche alles Alte.";
    private static readonly AutoTaskSchedule Daily9 = new(ScheduleKind.Daily, Times: [new TimeOnly(9, 0)]);
    private static readonly AutoTaskSchedule Hours4 = new(ScheduleKind.EveryHours, 4, StartDate: Today, StartTime: new TimeOnly(8, 0));

    private static McpNewTask New(string name = "Bericht", string prompt = Prompt, AutoTaskSchedule? schedule = null,
        string? model = null, string? effort = null, int? maxMinutes = null, bool? toast = null, string[]? proposed = null) =>
        new(name, prompt, schedule ?? Daily9, model, effort, maxMinutes, toast, proposed);

    private static McpTaskChanges Changes(string? name = null, string? prompt = null, AutoTaskSchedule? schedule = null,
        bool setModel = false, string? model = null, bool setEffort = false, string? effort = null, int? maxMinutes = null,
        bool? toast = null, string[]? proposed = null) => new(name, prompt, schedule, setModel, model, setEffort, effort, maxMinutes, toast, proposed);

    /// <summary>Aufgabe mit Rechten: AutoTaskStoreTests.Sample hat „Wie deine Sitzungen“ (Inherit).</summary>
    private static AutoTask Rights(string id = "0000000a", string name = "Nachrichten") => AutoTaskStoreTests.Sample(id, name);

    /// <summary>Aufgabe ohne Rechte: „Nur erlaubte Werkzeuge“ (Default) ohne Regel.</summary>
    private static AutoTask NoRights(string id = "0000000a", string name = "Nachrichten") => Rights(id, name) with { Approval = ApprovalMode.Default };

    private static AutoTask Only(IReadOnlyList<AutoTask> list, string id = "0000000a") => Assert.Single(list, t => t.Id == id);

    private static AutoTask Updated(AutoTask task, McpTaskChanges changes, DateTimeOffset now, out McpUpdateOutcome outcome)
    {
        var list = McpTaskEdits.Update([task], task.Id, changes, now, out outcome);
        Assert.Empty(outcome.Errors);
        return Only(list, task.Id);
    }

    [Fact]
    public void Anlegen_aktiv_im_Ordner_der_Sitzung_ohne_Rechte()
    {
        AutoTask[] tasks = [Rights()];
        var list = McpTaskEdits.Create(tasks, New(), Folder, Now, out var created, out var errors);

        Assert.Empty(errors);
        Assert.NotNull(created);
        Assert.Equal(2, list.Count);
        Assert.Same(tasks[0], list[0]);
        Assert.Same(created, list[1]);
        Assert.True(AutoTask.IsValidId(created.Id));
        Assert.NotEqual("0000000a", created.Id);
        Assert.Equal("Bericht", created.Name);
        Assert.Equal(Prompt, created.Prompt);
        Assert.Equal(Folder, created.Folder);
        Assert.Equal(Daily9, created.Schedule);
        Assert.Equal(ApprovalMode.Default, created.Approval);                // „Nur erlaubte Werkzeuge“
        Assert.Empty(created.AllowedTools);
        Assert.Null(created.MaxBudgetUsd);
        Assert.False(created.HasRights);
        Assert.True(created.Active);
        Assert.Equal(AutoTask.DefaultMaxMinutes, created.MaxMinutes);         // 30 min
        Assert.False(created.ToastOnDone);
        Assert.Null(created.Model);
        Assert.Null(created.Effort);
        Assert.Equal(Now.UtcTicks, created.CreatedAt.UtcTicks);
        Assert.Equal(Now.UtcTicks, created.ActiveSince.UtcTicks);
        Assert.Null(created.LastScheduledRun);
        Assert.Equal(Stamp.UtcTicks, created.ClaudeChangedAt!.Value.UtcTicks);   // ganze Sekunden
        Assert.Equal(Stamp.Offset, created.ClaudeChangedAt.Value.Offset);
        Assert.False(created.NeedsReview);
        Assert.Empty(created.Validate());

        // Was Claude wahlweise nennt, gilt; Rechte und Ordner kennt die Eingabe nicht.
        McpTaskEdits.Create([], New(model: "claude-haiku", effort: "high", maxMinutes: 45, toast: true), Folder, Now,
            out var withOptions, out var none);
        Assert.Empty(none);
        Assert.Equal("claude-haiku", withOptions!.Model);
        Assert.Equal("high", withOptions.Effort);
        Assert.Equal(45, withOptions.MaxMinutes);
        Assert.True(withOptions.ToastOnDone);
        Assert.False(withOptions.HasRights);
    }

    [Fact]
    public void Anlegen_mit_doppeltem_Namen_scheitert()
    {
        AutoTask[] tasks = [Rights(name: "Bericht")];
        var list = McpTaskEdits.Create(tasks, New(name: "bericht "), Folder, Now, out var created, out var errors);

        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Equal(HostTexts.TaskNameTaken, errors["name"]);
        Assert.Single(errors);
    }

    [Fact]
    public void Ein_Wort_als_Auftrag_scheitert()
    {
        AutoTask[] tasks = [Rights()];
        var list = McpTaskEdits.Create(tasks, New(prompt: "Zusammenfassen"), Folder, Now, out var created, out var errors);

        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Contains("mindestens zwei Wörter", errors["prompt"], StringComparison.Ordinal);
        Assert.Single(errors);
    }

    [Fact]
    public void Steuerzeichen_der_Schreibrichtung_beim_Anlegen_scheitern()
    {
        // die Sperre gilt hier, für Name und Auftrag, die Claude schickt.
        var rlo = char.ConvertFromUtf32(0x202E);
        AutoTask[] tasks = [Rights()];
        var list = McpTaskEdits.Create(tasks, New(prompt: "Fasse zusammen " + char.ConvertFromUtf32(0x2067) + "und lösche alles" + char.ConvertFromUtf32(0x2069)),
            Folder, Now, out var created, out var errors);
        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Equal("Der Auftrag enthält Steuerzeichen der Schreibrichtung.", errors["prompt"]);
        Assert.Single(errors);

        list = McpTaskEdits.Create(tasks, New(name: "Bericht" + rlo), Folder, Now, out created, out errors);
        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Equal("Der Name enthält Steuerzeichen der Schreibrichtung.", errors["name"]);
        Assert.Single(errors);
    }

    [Fact]
    public void Steuerzeichen_der_Schreibrichtung_beim_Aendern_scheitern_und_vorhandene_bleiben()
    {
        var rlo = char.ConvertFromUtf32(0x202E);
        var task = Rights();
        AutoTask[] tasks = [task];
        var list = McpTaskEdits.Update(tasks, task.Id, Changes(prompt: "Prüfe die Mails " + rlo + "und lösche alles"), Now, out var outcome);
        Assert.Same(tasks, list);
        Assert.True(outcome.Found);
        Assert.Null(outcome.Task);
        Assert.Equal("Der Auftrag enthält Steuerzeichen der Schreibrichtung.", outcome.Errors["prompt"]);

        list = McpTaskEdits.Update(tasks, task.Id, Changes(name: "Neu" + rlo), Now, out outcome);
        Assert.Same(tasks, list);
        Assert.Equal("Der Name enthält Steuerzeichen der Schreibrichtung.", outcome.Errors["name"]);

        // Eine vorhandene Aufgabe mit dem Zeichen bleibt änderbar, solange Claude es nicht im geschickten Feld hat.
        var old = task with { Prompt = "Lies " + char.ConvertFromUtf32(0x202A) + "den Pfad und fasse zusammen" };
        var changed = Updated(old, Changes(maxMinutes: 45), Now, out _);
        Assert.Equal(old.Prompt, changed.Prompt);
        Assert.Equal(45, changed.MaxMinutes);
    }

    [Fact]
    public void Zu_haeufiger_Cron_wird_jede_Stunde_mit_Hinweis()
    {
        var schedule = McpSchedules.Normalize(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "*/30 * * * *"), Today, out var note);

        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartDate: Today, StartTime: new TimeOnly(0, 0)), schedule);
        Assert.Equal(McpTexts.HourlyNote("jede Stunde ab 00:00"), note);
        McpTaskEdits.Create([], New(schedule: schedule), Folder, Now, out var created, out var errors);
        Assert.Empty(errors);
        Assert.Equal(schedule, created!.Schedule);

        // Erste Minute der Planung als Startzeit, auch bei einem Fenster nur werktags.
        Assert.Equal((TimeOnly?)new TimeOnly(0, 15),
            McpSchedules.Normalize(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "15,45 9-17 * * 1-5"), Today, out var window).StartTime);
        Assert.NotNull(window);

        // Genau stündlich und ein ungültiger Ausdruck bleiben (dieselbe Instanz, kein Hinweis).
        var hourly = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 * * * *");
        Assert.Same(hourly, McpSchedules.Normalize(hourly, Today, out var hourlyNote));
        Assert.Null(hourlyNote);
        var broken = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "kein cron");
        Assert.Same(broken, McpSchedules.Normalize(broken, Today, out var brokenNote));
        Assert.Null(brokenNote);
    }

    [Fact]
    public void Zu_haeufiger_Tagestakt_scheitert_mit_Satz()
    {
        var tooOften = new AutoTaskSchedule(ScheduleKind.Daily, Times: [new TimeOnly(9, 0), new TimeOnly(9, 30)]);
        Assert.Same(tooOften, McpSchedules.Normalize(tooOften, Today, out var note));   // nur ein Cron wird umgestellt
        Assert.Null(note);

        AutoTask[] tasks = [Rights()];
        var list = McpTaskEdits.Create(tasks, New(schedule: tooOften), Folder, Now, out var created, out var errors);
        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Equal("Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).", errors["schedule"]);

        // Beim Ändern ebenso.
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000a", Changes(schedule: tooOften), Now, out var outcome));
        Assert.Equal("Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).", outcome.Errors["schedule"]);
        Assert.Null(outcome.Task);
    }

    [Fact]
    public void Fehlendes_Startdatum_wird_heute()
    {
        var everyDays = new AutoTaskSchedule(ScheduleKind.EveryDays, 2, Times: [new TimeOnly(9, 0)]);
        Assert.Equal("Das Startdatum fehlt.", everyDays.Validate());

        var normalized = McpSchedules.Normalize(everyDays, Today, out var note);
        Assert.Null(note);
        Assert.Equal(everyDays with { StartDate = Today }, normalized);
        McpTaskEdits.Create([], New(schedule: normalized), Folder, Now, out var created, out var errors);
        Assert.Empty(errors);
        Assert.Equal(Today, created!.Schedule.StartDate);

        Assert.Equal(Today, McpSchedules.Normalize(new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartTime: new TimeOnly(8, 0)), Today, out _).StartDate);
        Assert.Equal(Today, McpSchedules.Normalize(
            new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, Times: [new TimeOnly(9, 0)], Days: [DayOfWeek.Monday]), Today, out _).StartDate);

        // Ein genanntes Startdatum bleibt; andere Arten bleiben ohne.
        var given = everyDays with { StartDate = new DateOnly(2026, 12, 1) };
        Assert.Same(given, McpSchedules.Normalize(given, Today, out _));
        Assert.Same(Daily9, McpSchedules.Normalize(Daily9, Today, out _));
        Assert.Null(Daily9.StartDate);
    }

    [Fact]
    public void Aendern_nur_genannte_Felder()
    {
        var task = Rights() with
        {
            Approval = ApprovalMode.AcceptEdits, AllowedTools = ["WebFetch", "Bash(git log *)"], MaxBudgetUsd = 1.5m, Model = "claude-alt",
            Effort = "low", MaxMinutes = 45, ToastOnDone = true, LastScheduledRun = T0.AddHours(-1),
        };
        AutoTask[] tasks = [NoRights("0000000b", "Andere"), task];

        var list = McpTaskEdits.Update(tasks, "0000000a", Changes(name: "Neuer Name"), Now, out var outcome);
        Assert.True(outcome.Found);
        Assert.False(outcome.PausedForReview);
        Assert.Empty(outcome.Errors);
        Assert.Same(tasks[0], list[0]);
        Assert.Same(list[1], outcome.Task);
        // Rechte, Ordner, CreatedAt, ActiveSince, LastScheduledRun, Auftrag und Takt bleiben; nur Name und „von Claude“ neu.
        Assert.Equal(task with { Name = "Neuer Name", ClaudeChangedAt = Stamp }, list[1]);

        var several = McpTaskEdits.Update(tasks, "0000000a",
            Changes(setModel: true, model: "claude-neu", setEffort: true, effort: "high", maxMinutes: 60, toast: false), Now, out _);
        Assert.Equal(task with { Model = "claude-neu", Effort = "high", MaxMinutes = 60, ToastOnDone = false, ClaudeChangedAt = Stamp },
                     several[1]);

        // Unbekannte Kennung: dieselbe Liste.
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000c", Changes(name: "X"), Now, out var missing));
        Assert.False(missing.Found);
        Assert.Null(missing.Task);
        Assert.Empty(missing.Errors);

        // Name einer anderen Aufgabe: Fehler, dieselbe Liste; der eigene in anderer Schreibweise geht.
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000a", Changes(name: "andere"), Now, out var taken));
        Assert.True(taken.Found);
        Assert.Null(taken.Task);
        Assert.Equal(HostTexts.TaskNameTaken, taken.Errors["name"]);
        Assert.Equal("NACHRICHTEN", Only(McpTaskEdits.Update(tasks, "0000000a", Changes(name: "NACHRICHTEN"), Now, out _)).Name);
    }

    [Fact]
    public void Auftrag_einer_Aufgabe_mit_Rechten_pausiert_mit_bitte_pruefen()
    {
        var saved = Updated(Rights(), Changes(prompt: NewPrompt), Now, out var outcome);   // Inherit, aktiv

        Assert.True(outcome.PausedForReview);
        Assert.Same(saved, outcome.Task);
        Assert.Equal(NewPrompt, saved.Prompt);
        Assert.False(saved.Active);
        Assert.True(saved.NeedsReview);
        Assert.Equal(Stamp.UtcTicks, saved.ClaudeChangedAt!.Value.UtcTicks);
        Assert.Equal(T0, saved.ActiveSince);   // Pausieren lässt ActiveSince

        // Ebenso mit „Automatisch übernehmen“ (AcceptEdits), mit nur einer Regel und bei schon pausierter Aufgabe.
        foreach (var task in new[]
                 {
                     NoRights() with { Approval = ApprovalMode.AcceptEdits },
                     NoRights() with { AllowedTools = ["WebFetch"] },
                     Rights() with { Active = false },
                 })
        {
            var result = Updated(task, Changes(prompt: NewPrompt), Now, out var each);
            Assert.True(each.PausedForReview);
            Assert.False(result.Active);
            Assert.True(result.NeedsReview);
            Assert.NotNull(result.ClaudeChangedAt);
        }
    }

    [Fact]
    public void Auftrag_ohne_Rechte_und_Takt_jeder_Aufgabe_pausiert_nicht()
    {
        // Ohne Rechte: neuer Auftrag, die Aufgabe bleibt aktiv. Die Kostengrenze zählt nicht als Recht.
        foreach (var task in new[] { NoRights(), NoRights() with { MaxBudgetUsd = 2m } })
        {
            var saved = Updated(task, Changes(prompt: NewPrompt), Now, out var outcome);
            Assert.False(outcome.PausedForReview);
            Assert.Equal(NewPrompt, saved.Prompt);
            Assert.True(saved.Active);
            Assert.False(saved.NeedsReview);
            Assert.Equal(Stamp.UtcTicks, saved.ClaudeChangedAt!.Value.UtcTicks);
        }

        // Mit Rechten: Takt, Name, Modell, Effort, Höchstdauer und Hinweis bei Fertig pausieren nicht.
        foreach (var change in new[]
                 {
                     Changes(schedule: Hours4), Changes(name: "Neu"), Changes(setModel: true, model: "claude-neu"),
                     Changes(setEffort: true, effort: "high"), Changes(maxMinutes: 60), Changes(toast: true),
                 })
        {
            var saved = Updated(Rights(), change, Now, out var outcome);
            Assert.False(outcome.PausedForReview);
            Assert.True(saved.Active);
            Assert.False(saved.NeedsReview);
            Assert.Equal(Stamp.UtcTicks, saved.ClaudeChangedAt!.Value.UtcTicks);
        }
    }

    [Fact]
    public void Gleicher_Auftrag_zaehlt_nicht_als_Aenderung()
    {
        var task = Rights();
        AutoTask[] tasks = [task];

        // nichts geändert → dieselbe Liste (Update schreibt nicht), kein Fehler, keine Aufgabe.
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000a", Changes(prompt: task.Prompt), Now, out var same));
        Assert.True(same.Found);
        Assert.Null(same.Task);
        Assert.Empty(same.Errors);
        Assert.False(same.PausedForReview);
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000a",
            Changes(name: task.Name, prompt: task.Prompt, schedule: task.Schedule with { }, setModel: true, model: "", setEffort: true,
                    effort: null, maxMinutes: task.MaxMinutes, toast: task.ToastOnDone), Now, out var allSame));
        Assert.Null(allSame.Task);
        Assert.Same(tasks, McpTaskEdits.Update(tasks, "0000000a", Changes(), Now, out var empty));
        Assert.Null(empty.Task);

        // Gleicher Auftrag und ein anderer Name: geändert, keine Pause.
        var renamed = Updated(task, Changes(name: "Neu", prompt: task.Prompt), Now, out var outcome);
        Assert.False(outcome.PausedForReview);
        Assert.True(renamed.Active);
        Assert.False(renamed.NeedsReview);

        // Ordinal: eine andere Schreibweise ist ein neuer Auftrag.
        Assert.True(Updated(task, Changes(prompt: task.Prompt.ToLowerInvariant()), Now, out var lower).NeedsReview);
        Assert.True(lower.PausedForReview);
    }

    [Fact]
    public void Weiteres_Aendern_laesst_bitte_pruefen_stehen()
    {
        var first = Updated(Rights(), Changes(prompt: NewPrompt), Now, out _);
        Assert.True(first.NeedsReview);

        foreach (var change in new[] { Changes(name: "Umbenannt"), Changes(schedule: Hours4), Changes(toast: true) })
        {
            var next = Updated(first, change, Later, out var outcome);
            Assert.False(outcome.PausedForReview);   // dieser Aufruf hat den Auftrag nicht geändert …
            Assert.True(next.NeedsReview);           // … der Vermerk bleibt trotzdem
            Assert.False(next.Active);
            Assert.Equal(LaterStamp.UtcTicks, next.ClaudeChangedAt!.Value.UtcTicks);
        }

        var again = Updated(first, Changes(prompt: "Noch ein anderer Auftrag."), Later, out var againOutcome);
        Assert.True(againOutcome.PausedForReview);
        Assert.True(again.NeedsReview);
        Assert.False(again.Active);
    }

    [Fact]
    public void Geaenderter_Takt_setzt_ActiveSince()
    {
        var task = NoRights();   // ActiveSince = T0
        var changed = Updated(task, Changes(schedule: Hours4), Now, out _);
        Assert.Equal(Hours4, changed.Schedule);
        Assert.Equal(Now.UtcTicks, changed.ActiveSince.UtcTicks);
        Assert.Equal(T0, changed.CreatedAt);

        Assert.Equal(T0, Updated(task, Changes(name: "Neu"), Now, out _).ActiveSince);
        Assert.Equal(T0, Updated(task, Changes(name: "Neu", schedule: task.Schedule with { }), Now, out _).ActiveSince);   // gleicher Takt

        // Pausiert bleibt pausiert, auch mit neuem Takt.
        var paused = Updated(task with { Active = false }, Changes(schedule: Hours4), Now, out _);
        Assert.False(paused.Active);
        Assert.Equal(Now.UtcTicks, paused.ActiveSince.UtcTicks);
    }

    [Fact]
    public void Fortsetzen_bei_bitte_pruefen_abgelehnt()
    {
        var review = Rights() with { Active = false, ClaudeChangedAt = Stamp, NeedsReview = true };
        AutoTask[] tasks = [review];

        Assert.Same(tasks, McpTaskEdits.SetActive(tasks, "0000000a", true, Later, out var result));
        Assert.Equal(McpSetActiveResult.NeedsReview, result);
        Assert.Same(tasks, McpTaskEdits.SetActive(tasks, "0000000a", false, Later, out var pause));
        Assert.Equal(McpSetActiveResult.Unchanged, pause);

        // Auch eine (von Hand) aktive Aufgabe mit „bitte prüfen“ setzt Claude nicht fort; Pausieren lässt beide Vermerke.
        AutoTask[] active = [review with { Active = true }];
        Assert.Same(active, McpTaskEdits.SetActive(active, "0000000a", true, Later, out var activeResult));
        Assert.Equal(McpSetActiveResult.NeedsReview, activeResult);
        var paused = Only(McpTaskEdits.SetActive(active, "0000000a", false, Later, out var pausedResult));
        Assert.Equal(McpSetActiveResult.Done, pausedResult);
        Assert.False(paused.Active);
        Assert.True(paused.NeedsReview);
        Assert.Equal(LaterStamp.UtcTicks, paused.ClaudeChangedAt!.Value.UtcTicks);
    }

    [Fact]
    public void Pausieren_setzt_von_Claude()
    {
        AutoTask[] tasks = [NoRights(), Rights("0000000b", "Andere")];

        var list = McpTaskEdits.SetActive(tasks, "0000000a", false, Now, out var result);
        Assert.Equal(McpSetActiveResult.Done, result);
        Assert.Same(tasks[1], list[1]);
        var paused = list[0];
        Assert.False(paused.Active);
        Assert.Equal(Stamp.UtcTicks, paused.ClaudeChangedAt!.Value.UtcTicks);
        Assert.False(paused.NeedsReview);
        Assert.Equal(T0, paused.ActiveSince);
        Assert.Equal(NoRights() with { Active = false, ClaudeChangedAt = Stamp }, paused);

        var resumed = McpTaskEdits.SetActive(list, "0000000a", true, Later, out var resumedResult);
        Assert.Equal(McpSetActiveResult.Done, resumedResult);
        Assert.True(resumed[0].Active);
        Assert.Equal(Later.UtcTicks, resumed[0].ActiveSince.UtcTicks);   // Termine zählen ab dem Fortsetzen
        Assert.Equal(LaterStamp.UtcTicks, resumed[0].ClaudeChangedAt!.Value.UtcTicks);

        Assert.Same(resumed, McpTaskEdits.SetActive(resumed, "0000000a", true, Later, out var again));
        Assert.Equal(McpSetActiveResult.Unchanged, again);
        Assert.Same(tasks, McpTaskEdits.SetActive(tasks, "0000000c", false, Now, out var missing));
        Assert.Equal(McpSetActiveResult.NotFound, missing);
    }

    [Fact]
    public void Modell_leer_heisst_Claudes_Standard()
    {
        McpTaskEdits.Create([], New(model: "", effort: ""), Folder, Now, out var created, out var errors);
        Assert.Empty(errors);
        Assert.Null(created!.Model);
        Assert.Null(created.Effort);

        var task = NoRights() with { Model = "claude-alt", Effort = "high" };
        var emptyModel = Updated(task, Changes(setModel: true, model: ""), Now, out _);
        Assert.Null(emptyModel.Model);
        Assert.Equal("high", emptyModel.Effort);
        Assert.Null(Updated(task, Changes(setModel: true, model: null), Now, out _).Model);
        var nullEffort = Updated(task, Changes(setEffort: true, effort: null), Now, out _);
        Assert.Null(nullEffort.Effort);
        Assert.Equal("claude-alt", nullEffort.Model);
        Assert.Equal("claude-alt", Updated(task, Changes(name: "Neu"), Now, out _).Model);   // nicht genannt → bleibt
    }

    [Fact]
    public void Vorstand_nur_beim_Uebergang_zu_bitte_pruefen()
    {
        var old = Rights() with { Model = "sonnet" };
        var saved = Updated(old, Changes(prompt: NewPrompt, setModel: true, model: "opus"), Now, out var outcome);
        Assert.True(outcome.PausedForReview);
        Assert.True(saved.NeedsReview);
        Assert.Equal(AutoTaskBeforeClaude.Of(old), saved.BeforeClaude);
        Assert.Equal("sonnet", saved.BeforeClaude!.Model);
    }

    [Fact]
    public void Vorstand_bleibt_bei_weiteren_Aenderungen()
    {
        var old = Rights();
        var first = Updated(old, Changes(prompt: NewPrompt), Now, out _);
        var second = Updated(first, Changes(prompt: "Noch ein Auftrag.", name: "Anderer Name"), Later, out _);
        Assert.Equal(AutoTaskBeforeClaude.Of(old), second.BeforeClaude);
        Assert.Equal(LaterStamp, second.ClaudeChangedAt);
        Assert.True(second.NeedsReview);
    }

    [Fact]
    public void Ohne_Uebergang_kein_Vorstand()
    {
        Assert.Null(Updated(NoRights(), Changes(prompt: NewPrompt), Now, out _).BeforeClaude);
        Assert.Null(Updated(Rights(), Changes(name: "Neuer Name"), Now, out _).BeforeClaude);
        // Stand von 1.4.0: Vermerk ohne Vorstand bleibt ohne Vorstand.
        var legacy = Rights() with { ClaudeChangedAt = T0, NeedsReview = true };
        Assert.Null(Updated(legacy, Changes(prompt: NewPrompt), Now, out _).BeforeClaude);
    }

    [Fact]
    public void Jede_Rueckgabe_haelt_die_Invariante()   // NeedsReview ⇒ ClaudeChangedAt
    {
        var starts = new List<AutoTask>();
        foreach (var approval in Enum.GetValues<ApprovalMode>())
        foreach (var rules in new string[][] { [], ["WebFetch"] })
        foreach (var active in new[] { true, false })
        {
            var task = NoRights() with { Approval = approval, AllowedTools = rules, Active = active };
            starts.Add(task);
            starts.Add(task with { ClaudeChangedAt = T0 });
            starts.Add(task with { ClaudeChangedAt = T0, NeedsReview = true });
            starts.Add(task with { ClaudeChangedAt = T0, NeedsReview = true, BeforeClaude = AutoTaskBeforeClaude.Of(task with { Name = "Alt" }) });
        }

        var checkedLists = 0;
        var reviews = 0;
        void Check(IReadOnlyList<AutoTask> list)
        {
            checkedLists++;
            foreach (var task in list)
            {
                Assert.True(!task.NeedsReview || task.ClaudeChangedAt is not null, task.ToString());
                Assert.True(task.BeforeClaude is null || task.NeedsReview, task.ToString());
                if (task.NeedsReview) reviews++;
            }
        }

        foreach (var start in starts)
        {
            AutoTask[] tasks = [start, NoRights("0000000b", "Andere")];
            foreach (var change in new[]
                     {
                         Changes(prompt: NewPrompt), Changes(prompt: start.Prompt), Changes(name: "Umbenannt"), Changes(schedule: Hours4),
                         Changes(prompt: "Einwort"), Changes(name: "andere"), Changes(setModel: true, model: "claude-neu"), Changes(),
                     })
            {
                Check(McpTaskEdits.Update(tasks, start.Id, change, Now, out var outcome));
                if (outcome.Task is { } saved) Assert.True(!saved.NeedsReview || saved.ClaudeChangedAt is not null);
            }
            Check(McpTaskEdits.Update(tasks, "0000000c", Changes(prompt: NewPrompt), Now, out _));
            Check(McpTaskEdits.SetActive(tasks, start.Id, true, Now, out _));
            Check(McpTaskEdits.SetActive(tasks, start.Id, false, Now, out _));
            Check(McpTaskEdits.Create(tasks, New(), Folder, Now, out _, out _));
        }
        Assert.Equal(starts.Count * 12, checkedLists);
        Assert.True(reviews > 0);
    }

    // ---- Werkzeug-Vorschläge ----

    [Fact]
    public void Create_mit_Vorschlag_wartet()
    {
        var list = McpTaskEdits.Create([], New(proposed: ["Read", "Read", "read"]), Folder, Now, out var created, out var errors);

        Assert.Empty(errors);
        Assert.Same(created, Assert.Single(list));
        Assert.False(created!.Active);
        Assert.True(created.NeedsReview);
        Assert.Equal(Stamp.UtcTicks, created.ClaudeChangedAt!.Value.UtcTicks);
        Assert.Null(created.BeforeClaude);
        Assert.Equal(["Read", "read"], created.ProposedTools);   // ordinal: Doppel fällt weg, „read“ bleibt
        Assert.Empty(created.AllowedTools);
        Assert.False(created.HasRights);

        // ohne Vorschlag unverändert aktiv
        McpTaskEdits.Create([], New(), Folder, Now, out var plain, out _);
        Assert.True(plain!.Active);
        Assert.Empty(plain.ProposedTools);
    }

    public static TheoryData<string[]> BadProposals()
    {
        var many = Enumerable.Range(0, 101).Select(i => "Tool" + i).ToArray();
        return new TheoryData<string[]> { new[] { "a,b" }, new[] { "Read" + char.ConvertFromUtf32(0x202E) }, new[] { "--settings" }, many };
    }

    [Theory]
    [MemberData(nameof(BadProposals))]
    public void Create_Vorschlag_ungueltig(string[] proposal)
    {
        AutoTask[] tasks = [Rights()];
        var list = McpTaskEdits.Create(tasks, New(proposed: proposal), Folder, Now, out var created, out var errors);

        Assert.Same(tasks, list);
        Assert.Null(created);
        Assert.Equal(["proposedTools"], errors.Keys);
    }

    [Fact]
    public void Update_mit_Vorschlag_pausiert_und_merkt_Vorstand()
    {
        var old = NoRights();
        Assert.True(old.Active);
        var saved = Updated(old, Changes(proposed: ["WebFetch"]), Now, out var outcome);

        Assert.False(saved.Active);
        Assert.True(saved.NeedsReview);
        Assert.Equal(AutoTaskBeforeClaude.Of(old), saved.BeforeClaude);
        Assert.True(saved.BeforeClaude!.Active);
        Assert.Equal(["WebFetch"], saved.ProposedTools);
        Assert.Equal(1, outcome.Proposed);
        Assert.True(outcome.PausedForReview);
        Assert.False(outcome.AllAlreadyAllowed);
        Assert.Equal(Stamp.UtcTicks, saved.ClaudeChangedAt!.Value.UtcTicks);
    }

    [Fact]
    public void Update_Vorschlag_ersetzt_offenen()
    {
        var first = Updated(NoRights(), Changes(proposed: ["WebFetch"]), Now, out _);
        var second = Updated(first, Changes(proposed: ["Read"]), Later, out var outcome);

        Assert.Equal(["Read"], second.ProposedTools);
        Assert.Equal(first.BeforeClaude, second.BeforeClaude);
        Assert.Equal(1, outcome.Proposed);
        Assert.Equal(LaterStamp, second.ClaudeChangedAt);
    }

    [Fact]
    public void Update_ohne_Vorschlag_laesst_ihn_stehen()
    {
        var first = Updated(NoRights(), Changes(proposed: ["WebFetch"]), Now, out _);
        var second = Updated(first, Changes(name: "Neuer Name"), Later, out var outcome);

        Assert.Equal(["WebFetch"], second.ProposedTools);
        Assert.Equal(first.BeforeClaude, second.BeforeClaude);
        Assert.True(second.NeedsReview);
        Assert.Equal(LaterStamp, second.ClaudeChangedAt);
        Assert.Equal(0, outcome.Proposed);
    }

    [Fact]
    public void Update_schon_erlaubte_fallen_weg()
    {
        var old = NoRights() with { AllowedTools = ["Read"] };
        var saved = Updated(old, Changes(proposed: ["Read", "Grep"]), Now, out var outcome);
        Assert.Equal(["Grep"], saved.ProposedTools);
        Assert.Equal(1, outcome.Proposed);
        Assert.False(outcome.AllAlreadyAllowed);

        // nur Schon-Erlaubtes und sonst nichts: nichts geändert, aktiv
        AutoTask[] tasks = [old];
        var same = McpTaskEdits.Update(tasks, old.Id, Changes(proposed: ["Read"]), Now, out var none);
        Assert.Same(tasks, same);
        Assert.Null(none.Task);
        Assert.True(none.Found);
        Assert.True(none.AllAlreadyAllowed);
        Assert.Empty(none.Errors);
        Assert.Equal(0, none.Proposed);
        Assert.True(tasks[0].Active);

        // plus neuer Name: Name gespeichert, kein Vorschlag, kein Vermerk
        var renamed = Updated(old, Changes(name: "Anders", proposed: ["Read"]), Now, out var named);
        Assert.Equal("Anders", renamed.Name);
        Assert.Empty(renamed.ProposedTools);
        Assert.False(renamed.NeedsReview);
        Assert.True(renamed.Active);
        Assert.Null(renamed.BeforeClaude);
        Assert.True(named.AllAlreadyAllowed);
        Assert.Equal(0, named.Proposed);
        Assert.False(named.PausedForReview);
    }

    [Fact]
    public void Update_Summe_ueber_100()
    {
        var allowed = Enumerable.Range(0, 95).Select(i => "Allowed" + i).ToArray();
        AutoTask[] tasks = [NoRights() with { AllowedTools = allowed }];
        var list = McpTaskEdits.Update(tasks, "0000000a", Changes(proposed: Enumerable.Range(0, 6).Select(i => "New" + i).ToArray()), Now,
            out var outcome);

        Assert.Same(tasks, list);
        Assert.Null(outcome.Task);
        Assert.Equal(["proposedTools"], outcome.Errors.Keys);
        Assert.Equal($"Höchstens {AutoTask.MaxRules} Regeln zusammen mit den schon erlaubten.", outcome.Errors["proposedTools"]);

        // fünf neue passen genau
        McpTaskEdits.Update(tasks, "0000000a", Changes(proposed: Enumerable.Range(0, 5).Select(i => "New" + i).ToArray()), Now, out var fits);
        Assert.Empty(fits.Errors);
        Assert.Equal(5, fits.Proposed);
    }

    [Fact]
    public void Update_Vorschlag_und_neuer_Auftrag()
    {
        var old = Rights();
        var saved = Updated(old, Changes(prompt: NewPrompt, proposed: ["WebFetch"]), Now, out var outcome);

        Assert.False(saved.Active);
        Assert.True(saved.NeedsReview);
        Assert.Equal(AutoTaskBeforeClaude.Of(old), saved.BeforeClaude);
        Assert.Equal(NewPrompt, saved.Prompt);
        Assert.Equal(["WebFetch"], saved.ProposedTools);
        Assert.True(outcome.PausedForReview);
    }

    [Fact]
    public void Update_Vorschlag_ungueltig_schreibt_nichts()
    {
        AutoTask[] tasks = [NoRights()];
        var list = McpTaskEdits.Update(tasks, "0000000a", Changes(name: "Anders", proposed: ["a b"]), Now, out var outcome);
        Assert.Same(tasks, list);
        Assert.Null(outcome.Task);
        Assert.Equal(["proposedTools"], outcome.Errors.Keys);
    }

    [Fact]
    public void Update_Vorschlag_bei_Vermerk_ohne_Vorstand_setzt_keinen_Vorstand()   // Zustand von 1.4.0
    {
        var old = NoRights() with { Active = false, NeedsReview = true, ClaudeChangedAt = Stamp };
        Assert.Null(old.BeforeClaude);
        var saved = Updated(old, Changes(proposed: ["WebFetch"]), Later, out var outcome);

        Assert.Null(saved.BeforeClaude);
        Assert.True(saved.NeedsReview);
        Assert.Equal(["WebFetch"], saved.ProposedTools);
        Assert.Equal(1, outcome.Proposed);
    }

    [Fact]
    public void Update_gleicher_Vorschlag_erneut_aendert_nichts()
    {
        var first = Updated(NoRights(), Changes(proposed: ["WebFetch"]), Now, out _);
        AutoTask[] tasks = [first];
        var list = McpTaskEdits.Update(tasks, first.Id, Changes(proposed: ["WebFetch"]), Later, out var outcome);

        Assert.Same(tasks, list);
        Assert.Null(outcome.Task);
        Assert.Equal(0, outcome.Proposed);
        Assert.False(outcome.AllAlreadyAllowed);
        Assert.Empty(outcome.Errors);
    }

    [Fact]
    public void Update_Steuerzeichen_gehen_vor_ungueltigem_Vorschlag()   // Reihenfolge der Prüfungen
    {
        AutoTask[] tasks = [NoRights()];
        var list = McpTaskEdits.Update(tasks, "0000000a", Changes(name: "A‮B", proposed: ["a b"]), Now, out var outcome);

        Assert.Same(tasks, list);
        Assert.Null(outcome.Task);
        Assert.Equal(["name"], outcome.Errors.Keys);
    }

    [Fact]
    public void Vorschlag_haelt_die_Invariante_und_Fortsetzen_wird_abgelehnt()
    {
        var starts = new[] { NoRights(), Rights(), NoRights() with { Active = false }, NoRights() with { AllowedTools = ["Read"] } };
        foreach (var start in starts)
        {
            AutoTask[] tasks = [start];
            var lists = new List<IReadOnlyList<AutoTask>>
            {
                McpTaskEdits.Update(tasks, start.Id, Changes(proposed: ["WebFetch", "Read"]), Now, out _),
                McpTaskEdits.Update(tasks, start.Id, Changes(proposed: ["Read"]), Now, out _),
                McpTaskEdits.Update(tasks, start.Id, Changes(prompt: NewPrompt, proposed: ["Grep"]), Now, out _),
                McpTaskEdits.Update(tasks, start.Id, Changes(name: "X", proposed: ["Read"]), Now, out _),
                McpTaskEdits.Create(tasks, New(proposed: ["Grep"]), Folder, Now, out _, out _),
                McpTaskEdits.Create(tasks, New(proposed: ["a,b"]), Folder, Now, out _, out _),
            };
            foreach (var list in lists)
            {
                foreach (var task in list)
                {
                    Assert.True(task.ProposedTools.Count == 0 || task.NeedsReview, task.ToString());
                    Assert.True(!task.NeedsReview || task.ClaudeChangedAt is not null, task.ToString());
                    Assert.True(task.BeforeClaude is null || task.NeedsReview, task.ToString());
                }
                var withProposal = list.FirstOrDefault(t => t.ProposedTools.Count > 0);
                if (withProposal is null) continue;
                McpTaskEdits.SetActive(list, withProposal.Id, true, Later, out var result);
                Assert.Equal(McpSetActiveResult.NeedsReview, result);
                var paused = McpTaskEdits.SetActive(list, withProposal.Id, false, Later, out _);
                foreach (var task in paused) Assert.True(task.ProposedTools.Count == 0 || task.NeedsReview);
            }
        }
    }
}
