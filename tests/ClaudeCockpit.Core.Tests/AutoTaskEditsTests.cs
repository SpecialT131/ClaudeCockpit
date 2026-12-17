// AutoTaskEditsTests.cs – Änderungen an der Aufgabenliste aus dem Fenster „Aufgaben“ (AutoTaskEdits)
// Zweck: Speichern
//        mit der frisch gelesenen Liste (die Funktionen laufen im change von AutoTaskStore.Update), neue Aufgabe immer mit
//        neuer Kennung, eine Kennung der Seite nur für eine vorhandene Aufgabe, eindeutiger Name ohne Groß-/Kleinschreibung
//        und ohne Leerraum am Rand, Fehler von AutoTask.Validate zuerst; Pausieren und Fortsetzen über WithActive;
//        Entfernen. Rein, ohne Dateien.
//        Speichern im Formular entfernt beide Vermerke, Pausieren „von Claude“ nur ohne
//        „bitte prüfen“, Fortsetzen beide – bei „bitte prüfen“ nur mit dem gezeigten Stand, sonst abgelehnt (stale) und
//        dieselbe Liste. Pausieren und Fortsetzen entfernen „von Claude“ nur
//        mit dem gezeigten Stand; aus einem veralteten Fenster bleibt der Vermerk, und „Erlauben“ am früheren Lauf bleibt
//        gesperrt.
// Stand: 2026-12-17
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskEditsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));

    /// <summary>Zeitpunkt am 17.11.2026 (Winterzeit, +01:00).</summary>
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 17, hour, minute, 0, TimeSpan.FromHours(1));

    /// <summary>Entwurf wie aus task-save (AutoTaskStore.TryReadDraft): Kennung der Seite oder "", Zeiten default.</summary>
    private static AutoTask Draft(string id = "", string name = "Bericht") =>
        AutoTaskStoreTests.Sample() with { Id = id, Name = name, CreatedAt = default, ActiveSince = default, LastScheduledRun = null };

    private static readonly AutoTask A = AutoTaskStoreTests.Sample("0000000a", "Nachrichten");
    private static readonly AutoTask B = AutoTaskStoreTests.Sample("0000000b", "Wochenbericht");

    /// <summary>A, von Claude angelegt oder geändert (ohne „bitte prüfen“).</summary>
    private static readonly AutoTask ByClaude = A with { ClaudeChangedAt = At(9) };

    /// <summary>A, deren Auftrag Claude um 09:05 geändert hat, mit Rechten: pausiert mit „bitte prüfen“.</summary>
    private static readonly AutoTask ToReview = A with { Active = false, ClaudeChangedAt = At(9, 5), NeedsReview = true };

    [Fact]
    public void Neue_Aufgabe_bekommt_neue_Kennung_und_kommt_ans_Ende()
    {
        var list = AutoTaskEdits.Save([A, B], null, Draft(), Now, out var saved, out var errors);
        Assert.Empty(errors);
        Assert.NotNull(saved);
        Assert.True(AutoTask.IsValidId(saved.Id));
        Assert.NotEqual(A.Id, saved.Id);
        Assert.NotEqual(B.Id, saved.Id);
        Assert.Equal(Now, saved.CreatedAt);
        Assert.Equal(Now, saved.ActiveSince);
        Assert.Equal([A, B, saved], list);
    }

    [Fact]
    public void Geaenderte_Aufgabe_behaelt_Kennung_Platz_und_Daten_der_frischen_Liste()
    {
        // Hinweis (d): previous kommt aus der frisch gelesenen Liste – hier hat der Ausführer inzwischen einen Termin
        // eingetragen; der Entwurf der Seite kennt ihn nicht, er bleibt trotzdem.
        var fresh = A with { LastScheduledRun = Now.AddHours(-1) };
        var edited = Draft(A.Id, A.Name) with { Prompt = "Fasse die Nachrichten von gestern zusammen." };
        var list = AutoTaskEdits.Save([fresh, B], A.Id, edited, Now, out var saved, out var errors);
        Assert.Empty(errors);
        Assert.NotNull(saved);
        Assert.Equal(A.Id, saved.Id);
        Assert.Equal(A.CreatedAt, saved.CreatedAt);
        Assert.Equal(fresh.LastScheduledRun, saved.LastScheduledRun);
        Assert.Equal(A.ActiveSince, saved.ActiveSince);   // Takt gleich: ActiveSince bleibt
        Assert.Equal("Fasse die Nachrichten von gestern zusammen.", saved.Prompt);
        Assert.Equal([saved, B], list);

        // Geänderter Takt: nach dem Speichern zählt erst der nächste Termin (ActiveSince = jetzt).
        var hourly = Draft(A.Id, A.Name) with { Schedule = new AutoTaskSchedule(ScheduleKind.EveryHours, 2, StartTime: new TimeOnly(8, 0), StartDate: new DateOnly(2026, 11, 17)) };
        AutoTaskEdits.Save([fresh, B], A.Id, hourly, Now, out var rescheduled, out _);
        Assert.Equal(Now, rescheduled!.ActiveSince);
    }

    [Fact]
    public void Unbekannte_Kennung_legt_nichts_an()   // nie mit der fremden Kennung neu anlegen
    {
        IReadOnlyList<AutoTask> before = [A, B];
        var list = AutoTaskEdits.Save(before, "0000000f", Draft("0000000f"), Now, out var saved, out var errors);
        Assert.Null(saved);
        Assert.Same(before, list);
        Assert.Equal(HostTexts.TaskGone, errors["_"]);
        Assert.Single(errors);
    }

    [Theory]
    [InlineData("nachrichten")]
    [InlineData("NACHRICHTEN")]
    [InlineData("  Nachrichten ")]
    public void Name_eindeutig_ohne_Gross_Klein_und_Rand(string name)
    {
        IReadOnlyList<AutoTask> before = [A, B];
        var list = AutoTaskEdits.Save(before, null, Draft(name: name), Now, out var saved, out var errors);
        Assert.Null(saved);
        Assert.Same(before, list);
        Assert.Equal(HostTexts.TaskNameTaken, errors["name"]);

        // Die Aufgabe selbst darf ihren Namen behalten oder anders schreiben.
        AutoTaskEdits.Save(before, A.Id, Draft(A.Id, name), Now, out var renamed, out var none);
        Assert.Empty(none);
        Assert.Equal(name, renamed!.Name);
    }

    [Fact]
    public void Formular_speichert_Steuerzeichen_der_Schreibrichtung()
    {
        var rlo = char.ConvertFromUtf32(0x202A);
        var draft = Draft(name: "Bericht " + rlo + "x") with { Prompt = "Lies " + rlo + "den Pfad und fasse zusammen" };
        var list = AutoTaskEdits.Save([A], null, draft, Now, out var saved, out var errors);

        Assert.Empty(errors);
        Assert.NotNull(saved);
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public void Fehler_aus_Validate_gehen_vor()
    {
        var bad = Draft(name: "") with { Prompt = "" };
        var list = AutoTaskEdits.Save([A], null, bad, Now, out var saved, out var errors);
        Assert.Null(saved);
        Assert.Equal([A], list);
        Assert.Equal(bad.Validate()["name"], errors["name"]);   // nicht von „Name vergeben“ überschrieben
        Assert.True(errors.ContainsKey("prompt"));
    }

    [Fact]
    public void Pausieren_und_Fortsetzen_ueber_WithActive()
    {
        var paused = AutoTaskEdits.SetActive([A, B], A.Id, false, Now, null, out var found, out var stale);
        Assert.True(found);
        Assert.False(stale);
        Assert.False(paused[0].Active);
        Assert.Equal(A.ActiveSince, paused[0].ActiveSince);
        Assert.Same(B, paused[1]);

        var resumed = AutoTaskEdits.SetActive(paused, A.Id, true, Now, null, out found, out stale);
        Assert.True(found);
        Assert.False(stale);
        Assert.True(resumed[0].Active);
        Assert.Equal(Now, resumed[0].ActiveSince);   // nach dem Fortsetzen zählt erst der nächste Termin

        IReadOnlyList<AutoTask> before = [A];
        Assert.Same(before, AutoTaskEdits.SetActive(before, "0000000f", false, Now, null, out found, out stale));
        Assert.False(found);
        Assert.False(stale);
        Assert.Throws<ArgumentNullException>(() => AutoTaskEdits.SetActive(null!, A.Id, true, Now, null, out _, out _));
        Assert.Throws<ArgumentNullException>(() => AutoTaskEdits.SetActive([A], null!, true, Now, null, out _, out _));
    }

    [Fact]
    public void Entfernen()
    {
        var list = AutoTaskEdits.Remove([A, B], A.Id, out var found);
        Assert.True(found);
        Assert.Equal([B], list);

        IReadOnlyList<AutoTask> before = [B];
        Assert.Same(before, AutoTaskEdits.Remove(before, A.Id, out found));
        Assert.False(found);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Vermerke „von Claude“ und „bitte prüfen“

    [Fact]
    public void Speichern_im_Formular_entfernt_beide_Vermerke()
    {
        // Der Entwurf aus dem Formular trägt nie Vermerke (AutoTaskStore.TryReadDraft); Speichern mit „aktiv“ setzt fort.
        var list = AutoTaskEdits.Save([ToReview, B], A.Id, Draft(A.Id, A.Name) with { Active = true }, Now, out var saved, out var errors);
        Assert.Empty(errors);
        Assert.NotNull(saved);
        Assert.Null(saved.ClaudeChangedAt);
        Assert.False(saved.NeedsReview);
        Assert.True(saved.Active);
        Assert.Equal(Now, saved.ActiveSince);
        Assert.Equal([saved, B], list);

        AutoTaskEdits.Save([ByClaude], A.Id, Draft(A.Id, A.Name), Now, out var plain, out _);
        Assert.Null(plain!.ClaudeChangedAt);
        Assert.False(plain.NeedsReview);

        // ForSave übernimmt die Vermerke des Entwurfs.
        AutoTaskEdits.Save([A], null, Draft() with { ClaudeChangedAt = At(9, 30) }, Now, out var created, out _);
        Assert.Equal(At(9, 30), created!.ClaudeChangedAt);
        Assert.False(created.NeedsReview);
    }

    [Fact]
    public void Pausieren_entfernt_von_Claude_nur_mit_gezeigtem_Stand()
    {
        var list = AutoTaskEdits.SetActive([ByClaude, B], A.Id, false, Now, At(9), out var found, out var stale);
        Assert.True(found);
        Assert.False(stale);
        Assert.Equal(A with { Active = false }, list[0]);   // pausiert, ActiveSince bleibt, ohne Vermerk
        Assert.Same(B, list[1]);

        // Derselbe Stand in einem anderen Offset und mit Bruchteilen in der Datei.
        var fractional = ByClaude with { ClaudeChangedAt = At(9).AddTicks(3_456_789) };
        Assert.Equal(A with { Active = false },
            AutoTaskEdits.SetActive([fractional], A.Id, false, Now, At(9).ToUniversalTime(), out _, out stale)[0]);
        Assert.False(stale);

        var again = AutoTaskEdits.SetActive([ByClaude with { Active = false }], A.Id, false, Now, At(9), out _, out stale);
        Assert.False(stale);
        Assert.Equal(A with { Active = false }, again[0]);

        // Ohne Stand oder mit einem anderen (veraltetes Fenster): pausiert, der Vermerk bleibt stehen.
        var unseen = AutoTaskEdits.SetActive([ByClaude], A.Id, false, Now, null, out found, out stale);
        Assert.True(found);
        Assert.False(stale);
        Assert.Equal(ByClaude with { Active = false }, unseen[0]);
        var older = AutoTaskEdits.SetActive([ByClaude], A.Id, false, Now, At(8), out _, out stale);
        Assert.False(stale);
        Assert.Equal(ByClaude with { Active = false }, older[0]);
    }

    [Fact]
    public void Pausieren_aus_veraltetem_Fenster_laesst_Erlauben_am_frueheren_Lauf_gesperrt()
    {
        // Aufgabe ohne Rechte, Lauf um 09:00 abgelehnt; um 09:10 ändert Claude den
        // Auftrag (ohne Rechte kein „bitte prüfen“). Ein Fenster, das „von Claude“ nie zeigte, pausiert bzw. setzt fort –
        // danach darf „Erlauben …“ am Lauf von 09:00 keine Rechte für den nie gezeigten Auftrag vergeben.
        var runStarted = At(9);
        var changed = A with { Approval = ApprovalMode.Default, Prompt = "Neuer Auftrag von Claude.", ClaudeChangedAt = At(9, 10) };
        Assert.False(changed.HasRights);

        var paused = AutoTaskEdits.SetActive([changed], A.Id, false, Now, null, out _, out var stale)[0];
        Assert.False(stale);
        Assert.Equal(At(9, 10), paused.ClaudeChangedAt);
        Assert.Same(paused, AutoTaskRunPolicy.AllowRules(paused, ["WebFetch"], runStarted, out var error));
        Assert.Equal(HostTexts.TaskAllowStale, error);

        // Ebenso mit dem Stand einer früheren Änderung und beim Fortsetzen aus dem veralteten Fenster.
        var pausedOld = AutoTaskEdits.SetActive([changed], A.Id, false, Now, At(9, 5), out _, out _)[0];
        Assert.Same(pausedOld, AutoTaskRunPolicy.AllowRules(pausedOld, ["WebFetch"], runStarted, out error));
        Assert.Equal(HostTexts.TaskAllowStale, error);
        var resumed = AutoTaskEdits.SetActive([changed with { Active = false }], A.Id, true, Now, null, out _, out stale)[0];
        Assert.False(stale);
        Assert.True(resumed.Active);
        Assert.Same(resumed, AutoTaskRunPolicy.AllowRules(resumed, ["WebFetch"], runStarted, out error));
        Assert.Equal(HostTexts.TaskAllowStale, error);

        var seen = AutoTaskEdits.SetActive([changed], A.Id, false, Now, At(9, 10), out _, out _)[0];
        Assert.Null(seen.ClaudeChangedAt);
        Assert.Equal(["WebFetch"], AutoTaskRunPolicy.AllowRules(seen, ["WebFetch"], runStarted, out error).AllowedTools);
        Assert.Null(error);
    }

    [Fact]
    public void Pausieren_bei_bitte_pruefen_behaelt_beide()
    {
        // „bitte prüfen“ ⇒ „von Claude“ bleibt – sonst könnte das Fenster keinen Stand zurückschicken.
        var list = AutoTaskEdits.SetActive([ToReview], A.Id, false, Now, null, out var found, out var stale);
        Assert.True(found);
        Assert.False(stale);
        Assert.Equal(ToReview, list[0]);

        // Auch eine (von Hand) aktive Aufgabe mit „bitte prüfen“: pausiert, beide Vermerke bleiben.
        var paused = AutoTaskEdits.SetActive([ToReview with { Active = true }], A.Id, false, Now, At(9, 5), out _, out stale);
        Assert.False(stale);
        Assert.Equal(ToReview, paused[0]);
    }

    [Fact]
    public void Fortsetzen_mit_gezeigtem_Stand_entfernt_beide()
    {
        var list = AutoTaskEdits.SetActive([ToReview, B], A.Id, true, Now, At(9, 5), out var found, out var stale);
        Assert.True(found);
        Assert.False(stale);
        var resumed = list[0];
        Assert.True(resumed.Active);
        Assert.Equal(Now, resumed.ActiveSince);
        Assert.Null(resumed.ClaudeChangedAt);
        Assert.False(resumed.NeedsReview);
        Assert.Equal(A with { ActiveSince = Now }, resumed);   // sonst nichts geändert
        Assert.Same(B, list[1]);

        // Derselbe Zeitpunkt in einem anderen Offset ist derselbe Stand.
        AutoTaskEdits.SetActive([ToReview], A.Id, true, Now, At(9, 5).ToUniversalTime(), out _, out stale);
        Assert.False(stale);

        // Ohne „bitte prüfen“ entfernt Fortsetzen „von Claude“ nur mit dem gezeigten Stand; ohne oder mit einem anderen Stand setzt es nur fort, der Vermerk bleibt – abgelehnt wird nichts.
        var plain = AutoTaskEdits.SetActive([ByClaude with { Active = false }], A.Id, true, Now, At(9), out _, out stale);
        Assert.False(stale);
        Assert.Equal(A with { ActiveSince = Now }, plain[0]);
        var active = AutoTaskEdits.SetActive([ByClaude], A.Id, true, Now, At(9), out _, out stale);
        Assert.False(stale);
        Assert.Equal(A, active[0]);
        var unseen = AutoTaskEdits.SetActive([ByClaude with { Active = false }], A.Id, true, Now, null, out _, out stale);
        Assert.False(stale);
        Assert.Equal(ByClaude with { ActiveSince = Now }, unseen[0]);
        var older = AutoTaskEdits.SetActive([ByClaude], A.Id, true, Now, At(8), out _, out stale);
        Assert.False(stale);
        Assert.Equal(ByClaude, older[0]);
    }

    [Fact]
    public void Fortsetzen_mit_altem_Stand_bei_bitte_pruefen_wird_abgelehnt()
    {
        // Das Fenster zeigte den Stand 09:00, inzwischen hat Claude um 09:05 den Auftrag geändert – ein
        // veraltetes Fenster aktiviert nie einen ungesehenen Auftrag.
        IReadOnlyList<AutoTask> before = [ToReview, B];
        var list = AutoTaskEdits.SetActive(before, A.Id, true, Now, At(9), out var found, out var stale);
        Assert.True(found);
        Assert.True(stale);
        Assert.Same(before, list);   // dieselbe Instanz: AutoTaskStore.Update schreibt nicht
    }

    [Fact]
    public void Fortsetzen_ohne_Stand_bei_bitte_pruefen_wird_abgelehnt()
    {
        IReadOnlyList<AutoTask> before = [ToReview];
        var list = AutoTaskEdits.SetActive(before, A.Id, true, Now, null, out var found, out var stale);
        Assert.True(found);
        Assert.True(stale);
        Assert.Same(before, list);
    }

    // der Vorstand geht mit den Vermerken.
    private static readonly AutoTask ToReviewWithBefore = ToReview with { BeforeClaude = AutoTaskBeforeClaude.Of(A) };

    [Fact]
    public void Fortsetzen_mit_Stand_entfernt_den_Vorstand()
    {
        var list = AutoTaskEdits.SetActive([ToReviewWithBefore], A.Id, true, Now, At(9, 5), out _, out var stale);
        Assert.False(stale);
        Assert.Null(list[0].BeforeClaude);
        Assert.False(list[0].NeedsReview);
        Assert.Null(list[0].ClaudeChangedAt);
    }

    [Fact]
    public void Pausieren_bei_bitte_pruefen_behaelt_den_Vorstand()
    {
        var list = AutoTaskEdits.SetActive([ToReviewWithBefore with { Active = true }], A.Id, false, Now, At(9, 5), out _, out _);
        Assert.False(list[0].Active);
        Assert.True(list[0].NeedsReview);
        Assert.Equal(ToReviewWithBefore.BeforeClaude, list[0].BeforeClaude);
    }

    [Fact]
    public void Veraltetes_Fortsetzen_laesst_den_Vorstand()
    {
        var before = new[] { ToReviewWithBefore };
        var list = AutoTaskEdits.SetActive(before, A.Id, true, Now, At(9), out _, out var stale);
        Assert.True(stale);
        Assert.Same(before, list);
        Assert.NotNull(list[0].BeforeClaude);
    }

    [Fact]
    public void Speichern_im_Formular_entfernt_den_Vorstand()
    {
        var list = AutoTaskEdits.Save([ToReviewWithBefore], A.Id, Draft(A.Id, A.Name), Now, out var saved, out var errors);
        Assert.Empty(errors);
        Assert.Null(saved!.BeforeClaude);
        Assert.Null(list[0].BeforeClaude);
    }

    [Fact]
    public void Jede_Rueckgabe_haelt_beide_Invarianten()
    {
        var starts = new List<AutoTask>();
        foreach (var active in new[] { true, false })
        {
            var task = A with { Active = active };
            starts.Add(task);
            starts.Add(task with { ClaudeChangedAt = At(9, 5) });
            starts.Add(task with { ClaudeChangedAt = At(9, 5), NeedsReview = true });
            starts.Add(task with { ClaudeChangedAt = At(9, 5), NeedsReview = true, BeforeClaude = AutoTaskBeforeClaude.Of(task with { Name = "Alt" }) });
            starts.Add(task with { ClaudeChangedAt = At(9, 5), NeedsReview = true, ProposedTools = ["Read"] });
        }

        var lists = 0;
        void Check(IReadOnlyList<AutoTask> list)
        {
            lists++;
            foreach (var task in list)
            {
                Assert.True(!task.NeedsReview || task.ClaudeChangedAt is not null, task.ToString());
                Assert.True(task.BeforeClaude is null || task.NeedsReview, task.ToString());
                Assert.True(task.ProposedTools.Count == 0 || task.NeedsReview, task.ToString());
            }
        }

        foreach (var start in starts)
        {
            AutoTask[] tasks = [start, B];
            foreach (var shown in new DateTimeOffset?[] { null, At(9, 5), At(9, 6) })
            {
                foreach (var active in new[] { true, false })
                    Check(AutoTaskEdits.SetActive(tasks, A.Id, active, Now, shown, out _, out _));
                foreach (var action in Enum.GetValues<AutoTaskReviewAction>())
                    Check(AutoTaskEdits.Review(tasks, A.Id, action, shown, Now, out _, out _));
            }
            Check(AutoTaskEdits.Save(tasks, A.Id, Draft(A.Id, "Umbenannt"), Now, out _, out _));
            Check(AutoTaskEdits.Save(tasks, null, Draft(name: "Neu"), Now, out _, out _));
            Check(AutoTaskEdits.Save(tasks, A.Id, Draft(A.Id, B.Name), Now, out _, out var errors));   // Name vergeben: dieselbe Liste
            Assert.NotEmpty(errors);
        }
        Assert.Equal(starts.Count * (3 * (2 + 3) + 3), lists);
    }

    // der Vorschlag geht mit den Vermerken (nur der Nutzer entfernt ihn).
    private static readonly AutoTask ToReviewWithProposal = ToReview with
    {
        Approval = ApprovalMode.AcceptEdits,
        AllowedTools = ["Read"],
        BeforeClaude = AutoTaskBeforeClaude.Of(A),
        ProposedTools = ["Bash(git log *)", "Edit"],
    };

    [Fact]
    public void Fortsetzen_mit_Stand_entfernt_den_Vorschlag_und_uebernimmt_nichts()
    {
        var list = AutoTaskEdits.SetActive([ToReviewWithProposal], A.Id, true, Now, At(9, 5), out _, out var stale);
        Assert.False(stale);
        Assert.Empty(list[0].ProposedTools);
        Assert.Null(list[0].BeforeClaude);
        Assert.False(list[0].NeedsReview);
        Assert.Null(list[0].ClaudeChangedAt);
        Assert.Equal(["Read"], list[0].AllowedTools);
    }

    [Fact]
    public void Fortsetzen_ohne_Stand_laesst_den_Vorschlag()
    {
        IReadOnlyList<AutoTask> before = [ToReviewWithProposal];
        var list = AutoTaskEdits.SetActive(before, A.Id, true, Now, null, out _, out var stale);
        Assert.True(stale);
        Assert.Same(before, list);
        Assert.Same(before[0].ProposedTools, list[0].ProposedTools);
    }

    [Fact]
    public void Pausieren_behaelt_den_Vorschlag()
    {
        var list = AutoTaskEdits.SetActive([ToReviewWithProposal with { Active = true }], A.Id, false, Now, At(9, 5), out _, out _);
        Assert.False(list[0].Active);
        Assert.True(list[0].NeedsReview);
        Assert.Equal(["Bash(git log *)", "Edit"], list[0].ProposedTools);
        Assert.NotNull(list[0].BeforeClaude);
        Assert.NotNull(list[0].ClaudeChangedAt);
    }

    [Theory]
    [InlineData(AutoTaskReviewAction.Dismiss)]
    [InlineData(AutoTaskReviewAction.Revert)]
    [InlineData(AutoTaskReviewAction.Activate)]
    public void Review_entfernt_den_Vorschlag_und_uebernimmt_nichts(AutoTaskReviewAction action)
    {
        var list = AutoTaskEdits.Review([ToReviewWithProposal], A.Id, action, At(9, 5), Now, out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Empty(list[0].ProposedTools);
        Assert.False(list[0].NeedsReview);
        Assert.Equal(["Read"], list[0].AllowedTools);
    }

    [Fact]
    public void Veraltete_Review_laesst_den_Vorschlag()
    {
        IReadOnlyList<AutoTask> before = [ToReviewWithProposal];
        var list = AutoTaskEdits.Review(before, A.Id, AutoTaskReviewAction.Dismiss, At(9), Now, out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Stale, result);
        Assert.Same(before, list);
    }

    // Übernahme der gewählten Regeln in der Prüfung.
    private static readonly AutoTask WithThree = ToReviewWithProposal with { ProposedTools = ["Bash(npm test)", "WebFetch", "Grep"] };

    private static IReadOnlyList<AutoTask> ReviewTools(IReadOnlyList<AutoTask> list, AutoTaskReviewAction action, DateTimeOffset? shown,
        IReadOnlyList<string>? tools, out AutoTaskReviewResult result, out IReadOnlyList<string> fields) =>
        AutoTaskEdits.Review(list, A.Id, action, shown, tools, Now, out result, out fields);

    [Fact]
    public void Review_uebernimmt_gewaehlte_Regeln()
    {
        var list = ReviewTools([WithThree], AutoTaskReviewAction.Activate, At(9, 5), ["Grep", "Bash(npm test)"], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Equal(["Read", "Bash(npm test)", "Grep"], list[0].AllowedTools);
        Assert.True(list[0].Active);
        Assert.Empty(list[0].ProposedTools);
        Assert.False(list[0].NeedsReview);
        Assert.Null(list[0].ClaudeChangedAt);
        Assert.Null(list[0].BeforeClaude);
    }

    [Fact]
    public void Review_mit_leerer_Auswahl_uebernimmt_nichts()
    {
        var list = ReviewTools([WithThree], AutoTaskReviewAction.Activate, At(9, 5), [], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Equal(["Read"], list[0].AllowedTools);
        Assert.Empty(list[0].ProposedTools);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("Write")]
    public void Review_mit_Regel_ausserhalb_des_Vorschlags_ist_stale(string rule)
    {
        IReadOnlyList<AutoTask> before = [WithThree];
        var list = ReviewTools(before, AutoTaskReviewAction.Activate, At(9, 5), ["Grep", rule], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Stale, result);
        Assert.Same(before, list);
    }

    [Fact]
    public void Review_mit_Regeln_ohne_Vorschlag_ist_stale()
    {
        IReadOnlyList<AutoTask> before = [ToReview];
        var list = ReviewTools(before, AutoTaskReviewAction.Activate, At(9, 5), ["Grep"], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Stale, result);
        Assert.Same(before, list);
    }

    [Fact]
    public void Review_mit_veraltetem_Stand_ist_stale_vor_der_Regelpruefung()
    {
        IReadOnlyList<AutoTask> before = [WithThree];
        ReviewTools(before, AutoTaskReviewAction.Activate, At(9), ["Unbekannt"], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Stale, result);
    }

    [Fact]
    public void Review_mit_ungueltiger_Uebernahme_ist_BeforeInvalid()
    {
        var many = Enumerable.Range(0, 99).Select(i => "Tool" + i).ToArray();
        IReadOnlyList<AutoTask> before = [WithThree with { AllowedTools = many, ProposedTools = ["Neu1", "Neu2"] }];
        var list = ReviewTools(before, AutoTaskReviewAction.Activate, At(9, 5), ["Neu1", "Neu2"], out var result, out var fields);
        Assert.Equal(AutoTaskReviewResult.BeforeInvalid, result);
        Assert.Equal(["allowedTools"], fields);
        Assert.Same(before, list);
    }

    [Theory]
    [InlineData(AutoTaskReviewAction.Dismiss)]
    [InlineData(AutoTaskReviewAction.Revert)]
    public void Review_ohne_Aktivieren_ignoriert_tools(AutoTaskReviewAction action)
    {
        var list = ReviewTools([WithThree], action, At(9, 5), ["Grep"], out var result, out _);
        Assert.Equal(AutoTaskReviewResult.Done, result);
        Assert.Equal(["Read"], list[0].AllowedTools);
    }

    [Fact]
    public void Speichern_im_Formular_entfernt_den_Vorschlag()
    {
        var list = AutoTaskEdits.Save([ToReviewWithProposal], A.Id, Draft(A.Id, A.Name), Now, out var saved, out var errors);
        Assert.Empty(errors);
        Assert.Empty(saved!.ProposedTools);
        Assert.Empty(list[0].ProposedTools);
        Assert.False(list[0].NeedsReview);
    }
}
