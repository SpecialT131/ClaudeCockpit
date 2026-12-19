// AutoTaskRunNoteTests.cs – Hinweise eines Laufs als Code
// Stand: 2026-12-19
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunNoteTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(1));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static AutoTaskRunRecord Record(string? detail, IReadOnlyList<AutoTaskRunNote>? notes) =>
        new("0000000a", "20261204-090000", Scheduled: null, CatchUp: false, Manual: true, Start, Start.AddMinutes(1),
            AutoTaskRunState.Error, ExitCode: null, Pid: null, ProcessCreatedUtcTicks: null, detail, notes);

    private string Folder(string name)
    {
        var folder = Path.Combine(_dir.Root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Raw(string notesJson) =>
        "{\"taskId\":\"0000000a\",\"runId\":\"20261204-090000\",\"scheduled\":null,\"catchUp\":false,\"manual\":true,"
        + "\"started\":null,\"ended\":null,\"state\":\"error\",\"exitCode\":null,\"pid\":null,\"processCreatedUtcTicks\":null,"
        + "\"detail\":\"3 ältere Termine verpasst\"" + (notesJson.Length == 0 ? "" : ",\"notes\":" + notesJson) + "}";

    private AutoTaskRunRecord? ReadRaw(string json)
    {
        var folder = Folder("raw" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(Path.Combine(folder, AutoTaskRunFolders.RunFile), json, new UTF8Encoding(false));
        return AutoTaskRunRecord.Read(folder);
    }

    [Fact]
    public void Write_Read_notes_rund()
    {
        var notes = new[] { AutoTaskRunNote.Missed(3)!, AutoTaskRunNote.StartFailed(2, @"C:\x\claude.exe") };
        var folder = Folder("rund");
        Record("detail", notes).Write(folder);

        var read = AutoTaskRunRecord.Read(folder)!;
        Assert.Equal("detail", read.Detail);
        Assert.Equal(2, read.Notes!.Count);
        Assert.Equal("missed", read.Notes[0].Code);
        Assert.Equal("3", read.Notes[0].Values!["count"]);
        Assert.Equal("startFailed", read.Notes[1].Code);
        Assert.Equal("2", read.Notes[1].Values!["win32Error"]);
        Assert.Equal(@"C:\x\claude.exe", read.Notes[1].Values!["executable"]);

        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, AutoTaskRunFolders.RunFile)));
        var first = doc.RootElement.GetProperty("notes")[0];
        Assert.Equal("missed", first.GetProperty("code").GetString());
        Assert.Equal("3", first.GetProperty("values").GetProperty("count").GetString());
    }

    [Fact]
    public void Write_ohne_notes_schreibt_null()
    {
        var folder = Folder("ohne");
        Record("x", null).Write(folder);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, AutoTaskRunFolders.RunFile)));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("notes").ValueKind);
        Assert.Null(AutoTaskRunRecord.Read(folder)!.Notes);
    }

    [Fact]
    public void Read_alte_Datei_ohne_notes_gibt_Notes_null()
    {
        var read = ReadRaw(Raw(""))!;
        Assert.Null(read.Notes);
        Assert.Equal("3 ältere Termine verpasst", read.Detail);
    }

    [Fact]
    public void Read_mit_fremden_Schluesseln_und_unbekanntem_Code_behaelt_alles()
    {
        var read = ReadRaw(Raw("[{\"code\":\"zukunft\",\"values\":{\"a\":\"b\"},\"extra\":1}]"))!;
        Assert.Equal("zukunft", Assert.Single(read.Notes!).Code);
        Assert.Equal("3 ältere Termine verpasst", read.Detail);
    }

    public static TheoryData<string> BrokenNotes
    {
        get
        {
            var many = "[" + string.Join(",", Enumerable.Repeat("{\"code\":\"needsReview\"}", 1000)) + "]";
            return new TheoryData<string>
            {
                "5", "{}", "\"x\"", "[{}]", "[{\"code\":1}]", "[5]", "[{\"code\":\"missed\",\"values\":{\"count\":3}}]",
                "[{\"code\":\"missed\",\"values\":[]}]", many,
            };
        }
    }

    [Theory]
    [MemberData(nameof(BrokenNotes))]
    public void Read_mit_kaputten_notes_behaelt_den_Lauf(string notes)
    {
        var read = ReadRaw(Raw(notes));
        Assert.NotNull(read);
        Assert.Null(read.Notes);
        Assert.Equal("3 ältere Termine verpasst", read.Detail);
    }

    [Fact]
    public void Display_ohne_notes_zeigt_detail()
    {
        Assert.Equal("alt", AutoTaskRunNotes.Display(null, "alt", NoteSurface.Window));
        Assert.Equal("alt", AutoTaskRunNotes.Display([], "alt", NoteSurface.Window));
        Assert.Null(AutoTaskRunNotes.Display(null, null, NoteSurface.Window));
    }

    [Fact]
    public void Display_mit_unbekanntem_Code_zeigt_detail()
    {
        AutoTaskRunNote[] unknown = [AutoTaskRunNote.Missed(3)!, new("zukunft", null)];
        Assert.Equal("gespeichert", AutoTaskRunNotes.Display(unknown, "gespeichert", NoteSurface.Window));
        AutoTaskRunNote[] missingValue = [new(AutoTaskRunNoteCodes.Missed, new Dictionary<string, string>())];
        Assert.Equal("gespeichert", AutoTaskRunNotes.Display(missingValue, "gespeichert", NoteSurface.Window));
        AutoTaskRunNote[] badNumber = [new(AutoTaskRunNoteCodes.Missed, new Dictionary<string, string> { ["count"] = "viele" })];
        Assert.Equal("gespeichert", AutoTaskRunNotes.Display(badNumber, "gespeichert", NoteSurface.Window));
        AutoTaskRunNote[] noError = [new(AutoTaskRunNoteCodes.RulesRejected, null)];
        Assert.Equal("gespeichert", AutoTaskRunNotes.Display(noError, "gespeichert", NoteSurface.Window));
    }

    [Fact]
    public void Display_Deutsch_gleich_dem_heutigen_detail()
    {
        string? D(AutoTaskRunNote note) => AutoTaskRunNotes.Display([note], null, NoteSurface.Window);
        Assert.Equal("1 älterer Termin verpasst", D(AutoTaskRunNote.Missed(1)!));
        Assert.Equal("3 ältere Termine verpasst", D(AutoTaskRunNote.Missed(3)!));
        Assert.Equal("1.234 ältere Termine verpasst", D(AutoTaskRunNote.Missed(1234)!));
        Assert.Equal("mindestens 10.000 ältere Termine verpasst", D(AutoTaskRunNote.Missed(AutoTaskPlanner.MissedMax)!));
        Assert.Equal(AutoTaskRunPolicy.MissedNote(7), D(AutoTaskRunNote.Missed(7)!));
        Assert.Equal("Claude ließ sich nicht starten: Programmdatei nicht gefunden (C:\\x\\claude.exe)", D(AutoTaskRunNote.StartFailed(2, @"C:\x\claude.exe")));
        Assert.Equal("Claude ließ sich nicht starten: Programmdatei nicht gefunden", D(AutoTaskRunNote.StartFailed(3, null)));
        Assert.Equal("Claude ließ sich nicht starten (Windows-Fehler 5)", D(AutoTaskRunNote.StartFailed(5, "x")));
        Assert.Equal("Claude ließ sich nicht starten", D(AutoTaskRunNote.StartFailed(null, null)));
        Assert.Equal(HostTexts.TaskNeedsReview, D(AutoTaskRunNote.NeedsReview()));
        Assert.Equal(HostTexts.TaskAllowStale, D(AutoTaskRunNote.AllowStale()));
        Assert.Equal("Regeln ungültig: Bash(x", D(AutoTaskRunNote.RulesRejected("Bash(x")));
        Assert.Equal(AutoTaskRunPolicy.RulesNotSavedDetail, D(AutoTaskRunNote.RulesNotSaved()));
        Assert.Equal("Regeln nicht gespeichert: Aufgaben-Datei belegt oder unlesbar", D(AutoTaskRunNote.RulesNotSaved()));
        Assert.Equal("nach dem Ergebnis gestoppt", D(AutoTaskRunNote.ForcedStopped()));
        Assert.Equal("nach dem Ergebnis wegen Zeitlimit beendet", D(AutoTaskRunNote.ForcedTimeLimit()));
        Assert.Equal("Ordner fehlt: C:\\x", D(AutoTaskRunNote.LaunchRejected("Ordner fehlt: C:\\x")));
    }

    [Fact]
    public void Display_verbindet_mehrere_Hinweise_wie_JoinDetail()
    {
        AutoTaskRunNote[] notes = [AutoTaskRunNote.Missed(3)!, AutoTaskRunNote.StartFailed(5, null)];
        Assert.Equal(AutoTaskRunPolicy.JoinDetail("3 ältere Termine verpasst", "Claude ließ sich nicht starten (Windows-Fehler 5)"),
                     AutoTaskRunNotes.Display(notes, null, NoteSurface.Window));
    }

    [Fact]
    public void Display_englisch_je_Code()
    {
        using var _ = UiText.Use(UiLanguage.En, new System.Globalization.CultureInfo("en-US"));
        AutoTaskRunNote[] all =
        [
            AutoTaskRunNote.Missed(1)!, AutoTaskRunNote.Missed(3)!, AutoTaskRunNote.Missed(AutoTaskPlanner.MissedMax)!,
            AutoTaskRunNote.NeedsReview(), AutoTaskRunNote.AllowStale(), AutoTaskRunNote.RulesNotSaved(),
            AutoTaskRunNote.StartFailed(2, @"C:\x\claude.exe"), AutoTaskRunNote.StartFailed(5, null), AutoTaskRunNote.StartFailed(null, null),
            AutoTaskRunNote.ForcedStopped(), AutoTaskRunNote.ForcedTimeLimit(),
        ];
        foreach (var note in all)
        {
            foreach (var surface in new[] { NoteSurface.Window, NoteSurface.Central })
            {
                var text = AutoTaskRunNotes.Text(note, surface);
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.DoesNotContain(text, c => "äöüß„“".Contains(c));
            }
        }
        Assert.Contains("C:\\x\\claude.exe", AutoTaskRunNotes.Text(AutoTaskRunNote.StartFailed(2, @"C:\x\claude.exe"), NoteSurface.Window));
        Assert.Contains("5", AutoTaskRunNotes.Text(AutoTaskRunNote.StartFailed(5, null), NoteSurface.Window));
        Assert.Contains("10,000", AutoTaskRunNotes.Text(AutoTaskRunNote.Missed(AutoTaskPlanner.MissedMax)!, NoteSurface.Window));
        Assert.Contains("1 ", AutoTaskRunNotes.Text(AutoTaskRunNote.Missed(1)!, NoteSurface.Window));
        Assert.Contains("Bash(x", AutoTaskRunNotes.Text(AutoTaskRunNote.RulesRejected("Bash(x"), NoteSurface.Window));
        Assert.Equal("Ordner fehlt", AutoTaskRunNotes.Text(AutoTaskRunNote.LaunchRejected("Ordner fehlt"), NoteSurface.Window));
    }

    [Fact]
    public void Missed_ohne_Termine_gibt_null()
    {
        Assert.Null(AutoTaskRunNote.Missed(0));
        Assert.Null(AutoTaskRunNote.Missed(-2));
    }

    [Fact]
    public void Join_haengt_an_und_uebergeht_null()
    {
        Assert.Null(AutoTaskRunNotes.Join(null, null));
        var one = AutoTaskRunNotes.Join(null, AutoTaskRunNote.ForcedStopped())!;
        Assert.Single(one);
        var two = AutoTaskRunNotes.Join(one, AutoTaskRunNote.NeedsReview())!;
        Assert.Equal(["forcedStopped", "needsReview"], two.Select(n => n.Code));
        Assert.Same(one, AutoTaskRunNotes.Join(one, null));
    }

    [Fact]
    public void WithNote_alter_Lauf_ohne_notes_behaelt_das_ganze_detail()
    {
        var adopted = Record("3 ältere Termine verpasst", null);
        var ended = AutoTaskRunPolicy.WithNote(adopted, AutoTaskRunNote.ForcedStopped());
        Assert.Equal("3 ältere Termine verpasst · nach dem Ergebnis gestoppt", ended.Detail);
        Assert.Null(ended.Notes);
        Assert.Equal(ended.Detail, AutoTaskRunNotes.Display(ended.Notes, ended.Detail, NoteSurface.Window));
        Assert.Equal(ended.Detail, AutoTaskView.Detail(ended, null, Zone).Detail);
    }

    [Fact]
    public void WithNote_neuer_Lauf_haengt_den_Code_an()
    {
        var fresh = AutoTaskRunPolicy.WithNote(Record(null, null), AutoTaskRunNote.ForcedTimeLimit());
        Assert.Equal("nach dem Ergebnis wegen Zeitlimit beendet", fresh.Detail);
        Assert.Equal(["forcedTimeLimit"], fresh.Notes!.Select(n => n.Code));

        var missed = AutoTaskRunPolicy.WithNote(Record("3 ältere Termine verpasst", [AutoTaskRunNote.Missed(3)!]), AutoTaskRunNote.ForcedStopped());
        Assert.Equal("3 ältere Termine verpasst · nach dem Ergebnis gestoppt", missed.Detail);
        Assert.Equal(["missed", "forcedStopped"], missed.Notes!.Select(n => n.Code));
        Assert.Equal(missed.Detail, AutoTaskRunNotes.Display(missed.Notes, missed.Detail, NoteSurface.Window));
    }

    // ── Freigabe: Gründe als Code ──

    private static AutoTask Task() => AutoTaskStoreTests.Sample();

    private static AutoTask FullTask() => Task() with { AllowedTools = [.. Enumerable.Range(0, AutoTask.MaxRules).Select(i => $"Bash(git log {i} *)")] };

    [Fact]
    public void AllowRulesWithReason_Codes()
    {
        var review = Task() with { Active = false, NeedsReview = true, ClaudeChangedAt = Start };
        AutoTaskRunPolicy.AllowRulesWithReason(review, ["Read"], Start, out var rejection);
        Assert.Equal(AutoTaskRunNoteCodes.NeedsReview, rejection!.Code);

        var stale = Task() with { ClaudeChangedAt = Start.AddMinutes(5) };
        AutoTaskRunPolicy.AllowRulesWithReason(stale, ["Read"], Start, out rejection);
        Assert.Equal(AutoTaskRunNoteCodes.AllowStale, rejection!.Code);
        AutoTaskRunPolicy.AllowRulesWithReason(stale, ["Read"], null, out rejection);
        Assert.Equal(AutoTaskRunNoteCodes.AllowStale, rejection!.Code);

        var bad = AutoTaskRunPolicy.AllowRulesWithReason(FullTask(), ["WebSearch"], null, out rejection);
        Assert.Equal(AutoTaskRunNoteCodes.RulesRejected, rejection!.Code);
        Assert.False(string.IsNullOrEmpty(rejection.Values!["error"]));
        Assert.Equal("Höchstens 100 Regeln.", rejection.Values["error"]);
        Assert.Equal(AutoTask.MaxRules, bad.AllowedTools.Count);

        var good = AutoTaskRunPolicy.AllowRulesWithReason(Task(), ["Read"], null, out rejection);
        Assert.Null(rejection);
        Assert.Contains("Read", good.AllowedTools);
    }

    [Fact]
    public void AllowRules_Huelle_gleich_dem_bisherigen_Verhalten()
    {
        var review = Task() with { Active = false, NeedsReview = true, ClaudeChangedAt = Start };
        AutoTaskRunPolicy.AllowRules(review, ["Read"], Start, out var error);
        Assert.Equal(HostTexts.TaskNeedsReview, error);
        var stale = Task() with { ClaudeChangedAt = Start.AddMinutes(5) };
        AutoTaskRunPolicy.AllowRules(stale, ["Read"], Start, out error);
        Assert.Equal(HostTexts.TaskAllowStale, error);
        AutoTaskRunPolicy.AllowRules(FullTask(), ["WebSearch"], null, out error);
        Assert.NotNull(error);
        Assert.DoesNotContain("Regeln ungültig", error);   // roher Fehler, nicht der Satz
        AutoTaskRunPolicy.AllowRulesWithReason(FullTask(), ["WebSearch"], null, out var rejection);
        Assert.Equal(rejection!.Values!["error"], error);
    }

    // ── Erlauben mit „Automatisch“ ──

    [Fact]
    public void Automatisch_setzt_den_Freigabemodus()
    {
        // Claudes Änderung vor dem Start des Laufs: erlaubt, „von Claude“ fällt; sonst ändert sich nur der Modus (und die Regel).
        var task = Task() with { Approval = ApprovalMode.Default, ClaudeChangedAt = Start.AddMinutes(-5) };
        var auto = AutoTaskRunPolicy.AllowRulesWithReason(task, [], ApprovalMode.Auto, Start, out var rejection);
        Assert.Null(rejection);
        Assert.Equal(ApprovalMode.Auto, auto.Approval);
        Assert.Null(auto.ClaudeChangedAt);
        Assert.Equal(task with { Approval = ApprovalMode.Auto, ClaudeChangedAt = null }, auto);

        var both = AutoTaskRunPolicy.AllowRulesWithReason(task, ["Read"], ApprovalMode.Auto, Start, out rejection);
        Assert.Null(rejection);
        Assert.Equal(task with { Approval = ApprovalMode.Auto, AllowedTools = ["Read"], ClaudeChangedAt = null }, both);

        // Die Hülle mit Satz (Vorprüfung im Fenster) liefert dasselbe.
        Assert.Equal(both, AutoTaskRunPolicy.AllowRules(task, ["Read"], ApprovalMode.Auto, Start, out var error));
        Assert.Null(error);
    }

    [Fact]
    public void Automatisch_mit_denselben_Pruefungen()
    {
        // Reihenfolge wie ohne Modus: needsReview, allowStale, dann Validate; jede Ablehnung = dieselbe Instanz (Modus bleibt).
        var review = Task() with { Approval = ApprovalMode.Default, Active = false, NeedsReview = true, ClaudeChangedAt = Start.AddMinutes(-5) };
        Assert.Same(review, AutoTaskRunPolicy.AllowRulesWithReason(review, [], ApprovalMode.Auto, Start, out var rejection));
        Assert.Equal(AutoTaskRunNoteCodes.NeedsReview, rejection!.Code);

        var stale = Task() with { Approval = ApprovalMode.Default, ClaudeChangedAt = Start.AddMilliseconds(400) };   // Sekunde des Starts
        Assert.Same(stale, AutoTaskRunPolicy.AllowRulesWithReason(stale, [], ApprovalMode.Auto, Start, out rejection));
        Assert.Equal(AutoTaskRunNoteCodes.AllowStale, rejection!.Code);
        Assert.Same(stale, AutoTaskRunPolicy.AllowRulesWithReason(stale, ["Read"], ApprovalMode.Auto, null, out rejection));   // ohne Start
        Assert.Equal(AutoTaskRunNoteCodes.AllowStale, rejection!.Code);

        var plain = Task() with { Approval = ApprovalMode.Default };
        Assert.Same(plain, AutoTaskRunPolicy.AllowRulesWithReason(plain, ["-x"], ApprovalMode.Auto, Start, out rejection));
        Assert.Equal(AutoTaskRunNoteCodes.RulesRejected, rejection!.Code);

        // Zu viele Regeln: weder die Regel noch der Modus wird übernommen (nie halb).
        var full = FullTask() with { Approval = ApprovalMode.Default };
        Assert.Same(full, AutoTaskRunPolicy.AllowRulesWithReason(full, ["WebSearch"], ApprovalMode.Auto, null, out rejection));
        Assert.Equal("Höchstens 100 Regeln.", rejection!.Values!["error"]);

        // Nur der Modus ist neu, ein anderes Feld ist ungültig (von Hand bearbeitet): abgelehnt mit Feldnamen.
        var broken = plain with { MaxMinutes = 999 };
        Assert.Same(broken, AutoTaskRunPolicy.AllowRulesWithReason(broken, [], ApprovalMode.Auto, Start, out rejection));
        Assert.NotNull(rejection);
        Assert.Equal(AutoTaskRunNoteCodes.RulesRejected, rejection.Code);
        Assert.StartsWith("Aufgabe ungültig: maxMinutes: ", rejection.Values!["error"], StringComparison.Ordinal);
        Assert.Equal("maxMinutes", rejection.Values["field"]);
        Assert.Equal(broken.Validate()["maxMinutes"], rejection.Values["check"]);
    }

    [Fact]
    public void Automatisch_bei_schon_automatisch_ohne_neue_Regel()
    {
        // nichts Neues → dieselbe Instanz; mit Vermerk „von Claude“ eine neue nur ohne ihn.
        var auto = Task() with { Approval = ApprovalMode.Auto, AllowedTools = ["Read"] };
        Assert.Same(auto, AutoTaskRunPolicy.AllowRulesWithReason(auto, [], ApprovalMode.Auto, Start, out var rejection));
        Assert.Null(rejection);
        Assert.Same(auto, AutoTaskRunPolicy.AllowRulesWithReason(auto, ["Read"], ApprovalMode.Auto, Start, out rejection));
        Assert.Null(rejection);

        var byClaude = auto with { ClaudeChangedAt = Start.AddMinutes(-5) };
        var cleared = AutoTaskRunPolicy.AllowRulesWithReason(byClaude, [], ApprovalMode.Auto, Start, out rejection);
        Assert.Null(rejection);
        Assert.NotSame(byClaude, cleared);
        Assert.Equal(auto, cleared);

        // Gegenprobe: bei einem anderen Modus ist „Automatisch“ neu.
        var edits = auto with { Approval = ApprovalMode.AcceptEdits };
        Assert.Equal(auto, AutoTaskRunPolicy.AllowRulesWithReason(edits, [], ApprovalMode.Auto, Start, out rejection));
        Assert.Null(rejection);
    }

    [Fact]
    public void Anderes_Feld_ungueltig_meldet_rulesRejected_mit_Feldnamen()
    {
        // Schutztest, vorher grün: Den Satz liefert schon die Fassung ohne Modus.
        var broken = Task() with { MaxMinutes = 999 };
        Assert.Same(broken, AutoTaskRunPolicy.AllowRulesWithReason(broken, ["Read"], Start, out var rejection));
        Assert.Equal(AutoTaskRunNoteCodes.RulesRejected, rejection!.Code);
        Assert.StartsWith("Aufgabe ungültig: maxMinutes: ", rejection.Values!["error"], StringComparison.Ordinal);

        Assert.Same(broken, AutoTaskRunPolicy.AllowRulesWithReason(broken, ["Read"], ApprovalMode.Auto, Start, out rejection));
        Assert.Equal(AutoTaskRunNoteCodes.RulesRejected, rejection!.Code);
        Assert.StartsWith("Aufgabe ungültig: maxMinutes: ", rejection.Values!["error"], StringComparison.Ordinal);
    }

    [Fact]
    public void Unbekannter_Modus_ist_ein_Programmierfehler()
    {
        // Argumente vor allen Prüfungen; ein unbekannter Wert ließe sich nicht speichern.
        var review = Task() with { NeedsReview = true, ClaudeChangedAt = Start };
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.AllowRulesWithReason(Task(), ["Read"], (ApprovalMode)99, Start, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.AllowRulesWithReason(review, ["Read"], (ApprovalMode)99, Start, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => AutoTaskRunPolicy.AllowRules(Task(), ["Read"], (ApprovalMode)99, Start, out _));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AllowRulesWithReason(Task(), null!, ApprovalMode.Auto, Start, out _));
        Assert.Throws<ArgumentNullException>(() => AutoTaskRunPolicy.AllowRulesWithReason(null!, ["Read"], ApprovalMode.Auto, Start, out _));
    }

    [Fact]
    public void Started_und_NotStarted_tragen_notes_neben_detail()
    {
        var planned = new PlannedRun("0000000a", Start, CatchUp: true, Manual: false);
        var started = AutoTaskRunPolicy.Started(planned, "20261204-090000", Start, 7, 1, "3 ältere Termine verpasst",
                                                notes: [AutoTaskRunNote.Missed(3)!]);
        Assert.Equal("3 ältere Termine verpasst", started.Detail);
        Assert.Equal("missed", Assert.Single(started.Notes!).Code);

        var failed = AutoTaskRunPolicy.NotStarted(planned, "20261204-090000", Start, "3 ältere Termine verpasst",
            notes: [AutoTaskRunNote.Missed(3)!], AutoTaskRunNote.StartFailed(5, null));
        Assert.Equal("3 ältere Termine verpasst · Claude ließ sich nicht starten (Windows-Fehler 5)", failed.Detail);
        Assert.Equal(["missed", "startFailed"], failed.Notes!.Select(n => n.Code));
        Assert.Equal(AutoTaskRunState.Error, failed.State);
    }

    // ── Anzeige: Fenster, Zentrale, MCP-Leser ──

    [Fact]
    public void Ansicht_zeigt_Hinweise_in_Prozesssprache_und_Detail_ohne_notes()
    {
        var withNotes = Record("alt", [AutoTaskRunNote.NeedsReview()]);
        var without = Record("alt", null);
        Assert.Equal(HostTexts.TaskNeedsReview, AutoTaskView.Detail(withNotes, null, Zone).Detail);
        Assert.Equal("alt", AutoTaskView.Detail(without, null, Zone).Detail);
        using var _ = UiText.Use(UiLanguage.En, new System.Globalization.CultureInfo("en-US"));
        var english = AutoTaskView.Detail(withNotes, null, Zone).Detail;
        Assert.NotEqual(TaskRunLegacy.NeedsReview, english);   // der deutsche Satz, nicht die Fassade (die folgt der Sprache)
        Assert.Equal("alt", AutoTaskView.Detail(without, null, Zone).Detail);
    }

    private static AutoTaskStateView StateWith(AutoTaskRunView run) =>
        new("self", null, [new AutoTaskTaskView("0000000a", "n", "p", "f", new AutoTaskScheduleView("daily", 1, null, null, null, null, null, null, null),
            null, null, "default", [], null, 30, false, true, "d", [], null, 0, null, [run])], []);

    private static AutoTaskRunView RunView(string? detail, IReadOnlyList<AutoTaskRunNote>? notes) =>
        new("20261204-090000", null, null, null, "error", null, null, null, false, true, true, null, detail, notes);

    [Fact]
    public void CentralTasks_Wording_Lauf_mit_notes_neu_gebildet()
    {
        var state = StateWith(RunView(HostTexts.TaskNeedsReview, [AutoTaskRunNote.NeedsReview()]));
        Assert.Equal(HostTexts.CentralTaskNeedsReview, CentralTasks.Wording(state).Tasks[0].Runs[0].Detail);

        using var _ = UiText.Use(UiLanguage.En, new System.Globalization.CultureInfo("en-US"));
        var english = CentralTasks.Wording(StateWith(RunView(HostTexts.TaskNeedsReview, [AutoTaskRunNote.NeedsReview()]))).Tasks[0].Runs[0].Detail!;
        Assert.NotEqual("Erst prüfen und aktivieren – Claude hat den Auftrag geändert.", english);   // der deutsche Satz, nicht die Fassade
        Assert.DoesNotContain(english, c => "äöüß„“".Contains(c));
        Assert.Equal(AutoTaskRunNotes.Text(AutoTaskRunNote.NeedsReview(), NoteSurface.Central), english);
    }

    [Fact]
    public void CentralTasks_Wording_alter_Lauf_wie_bisher()
    {
        var state = StateWith(RunView(HostTexts.TaskNeedsReview, null));
        Assert.Equal(HostTexts.CentralTaskNeedsReview, CentralTasks.Wording(state).Tasks[0].Runs[0].Detail);
        var unrelated = StateWith(RunView("etwas anderes", null));
        Assert.Same(unrelated, CentralTasks.Wording(unrelated));
    }

    [Fact]
    public void Notes_gehen_nicht_an_die_Seite()
    {
        var state = StateWith(RunView("x", [AutoTaskRunNote.NeedsReview()]));
        Assert.DoesNotContain("notes", HostMessages.TasksState(state), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void McpTaskReader_Detail_in_Prozesssprache()
    {
        var paths = AutoTaskPaths.ForTesting(_dir.Root);
        var folder = AutoTaskRunFolders.NewRunFolder(paths.RunsRoot, "0000000a", Start);
        (Record("alt", [AutoTaskRunNote.RulesNotSaved()]) with { RunId = Path.GetFileName(folder) }).Write(folder);
        var runId = Path.GetFileName(folder);
        var german = AutoTaskStateReader.Detail(paths, "0000000a", runId, Zone)!;
        Assert.Equal(AutoTaskRunPolicy.RulesNotSavedDetail, german.Detail);
        using var _ = UiText.Use(UiLanguage.En, new System.Globalization.CultureInfo("en-US"));
        var english = AutoTaskStateReader.Detail(paths, "0000000a", runId, Zone)!;
        Assert.NotEqual(german.Detail, english.Detail);
        Assert.DoesNotContain(english.Detail!, c => "äöüß„“".Contains(c));
    }

    // ── Gründe von launchRejected und rulesRejected als Code ──

    private static IDisposable Lang(UiLanguage language) =>
        UiText.Use(language, new System.Globalization.CultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));

    public static TheoryData<string, string[], string> LaunchGerman => new()
    {
        { AutoTaskLaunchReasons.TaskInvalid, ["field", "model", "check", "Ungültig."], "Aufgabe ungültig: model: Ungültig." },
        { AutoTaskLaunchReasons.ForbiddenValue, [], "Aufgabe ungültig: verbotener Wert in der Befehlszeile" },
        { AutoTaskLaunchReasons.ClaudeNotFound, [], "claude.exe nicht gefunden" },
        { AutoTaskLaunchReasons.TestNotExe, [], "Prüf-Programm muss eine .exe sein" },
        { AutoTaskLaunchReasons.CmdOnly, [], "claude.exe ist nur über cmd.exe erreichbar – automatische Aufgaben brauchen claude.exe" },
        { AutoTaskLaunchReasons.FolderNotAllowed, ["folder", @"C:\x"], @"Ordner nicht erlaubt: C:\x" },
        { AutoTaskLaunchReasons.FolderMissing, ["folder", @"C:\x"], @"Ordner fehlt: C:\x" },
        { AutoTaskLaunchReasons.CommandTooLong, ["length", "33000"], "Befehlszeile zu lang (33000 Zeichen, höchstens 32 000)" },
    };

    private static AutoTaskRunNote Launch(string reason, string[] kv)
    {
        var pairs = new List<(string, string)>();
        for (var i = 0; i < kv.Length; i += 2) pairs.Add((kv[i], kv[i + 1]));
        return AutoTaskRunNote.LaunchRejectedWithReason(reason, [.. pairs]);
    }

    [Theory]
    [MemberData(nameof(LaunchGerman))]
    public void Error_deutsch_wortgleich(string reason, string[] kv, string sentence)
    {
        using var _ = Lang(UiLanguage.De);
        var note = Launch(reason, kv);
        Assert.Equal(AutoTaskRunNoteCodes.LaunchRejected, note.Code);
        Assert.Equal(sentence, note.Values!["error"]);
        Assert.Equal(reason, note.Values["reason"]);
        Assert.Equal(sentence, AutoTaskRunNotes.Text(note, NoteSurface.Window));
    }

    [Fact]
    public void LaunchRejected_englisch_beim_Leser()
    {
        AutoTaskRunNote note;
        using (Lang(UiLanguage.De)) note = AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.FolderMissing, ("folder", @"C:\Projekte"));
        using var _ = Lang(UiLanguage.En);
        var text = AutoTaskRunNotes.Text(note, NoteSurface.Window);
        Assert.Contains(@"C:\Projekte", text);
        Assert.DoesNotContain("Ordner", text);
        Assert.Equal("Ordner fehlt: C:\\Projekte", note.Values!["error"]);
    }

    [Fact]
    public void LaunchRejected_alter_Leser_sieht_error()
    {
        using var _ = Lang(UiLanguage.De);
        var note = AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.CommandTooLong, ("length", "40000"));
        Assert.Equal("Befehlszeile zu lang (40000 Zeichen, höchstens 32 000)", note.Values!["error"]);
    }

    [Fact]
    public void LaunchRejected_ohne_reason_zeigt_error()
    {
        using var _ = Lang(UiLanguage.En);
        var note = new AutoTaskRunNote(AutoTaskRunNoteCodes.LaunchRejected, new Dictionary<string, string> { ["error"] = "Ordner fehlt: C:\\x" });
        Assert.Equal("Ordner fehlt: C:\\x", AutoTaskRunNotes.Text(note, NoteSurface.Window));
    }

    [Fact]
    public void LaunchRejected_unbekannter_reason_zeigt_error()
    {
        using var _ = Lang(UiLanguage.En);
        var note = new AutoTaskRunNote(AutoTaskRunNoteCodes.LaunchRejected,
            new Dictionary<string, string> { ["error"] = "Ordner fehlt: C:\\x", ["reason"] = "later", ["folder"] = "C:\\x" });
        Assert.Equal("Ordner fehlt: C:\\x", AutoTaskRunNotes.Text(note, NoteSurface.Window));
    }

    [Fact]
    public void LaunchRejected_fehlender_Wert_zeigt_error()
    {
        using var _ = Lang(UiLanguage.En);
        var note = new AutoTaskRunNote(AutoTaskRunNoteCodes.LaunchRejected,
            new Dictionary<string, string> { ["error"] = "Ordner fehlt: C:\\x", ["reason"] = AutoTaskLaunchReasons.FolderMissing });
        Assert.Equal("Ordner fehlt: C:\\x", AutoTaskRunNotes.Text(note, NoteSurface.Window));
    }

    [Fact]
    public void RulesRejected_mit_field_deutsch_wortgleich()
    {
        AutoTaskRunNote note;
        using (Lang(UiLanguage.De))
        {
            note = AutoTaskRunNote.RulesRejectedTask("maxMinutes", "Zu groß.");
            Assert.Equal("Aufgabe ungültig: maxMinutes: Zu groß.", note.Values!["error"]);
            Assert.Equal("Regeln ungültig: Aufgabe ungültig: maxMinutes: Zu groß.", AutoTaskRunNotes.Text(note, NoteSurface.Window));
        }
        using var _ = Lang(UiLanguage.En);
        Assert.Equal("Invalid rules: Invalid task: maxMinutes: Zu groß.", AutoTaskRunNotes.Text(note, NoteSurface.Window));
        Assert.Equal("maxMinutes", note.Values!["field"]);
        Assert.Equal("Zu groß.", note.Values["check"]);
    }

    [Fact]
    public void Clip_kuerzt_mit_Auslassungszeichen_und_nie_im_Ersatzpaar()
    {
        using var _ = Lang(UiLanguage.De);
        var max = AutoTaskRunNotes.MaxValueChars;
        // Schnitt bei max - 1: das Emoji (zwei Zeichen) beginnt genau auf dem letzten behaltenen Platz → ganzes Paar fällt weg
        var folder = new string('o', max - 2) + "😀" + new string('p', 50);
        var cut = AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.FolderMissing, ("folder", folder)).Values!["folder"];
        Assert.Equal(new string('o', max - 2) + "…", cut);
        Assert.False(char.IsHighSurrogate(cut[^2]));
        // ohne Paar an der Grenze: max - 1 Zeichen und „…“
        var plain = AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.FolderMissing, ("folder", new string('q', max + 10))).Values!["folder"];
        Assert.Equal(max, plain.Length);
        Assert.EndsWith("…", plain);
        // genau an der Grenze: unverändert
        var exact = new string('r', max);
        Assert.Equal(exact, AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.FolderMissing, ("folder", exact)).Values!["folder"]);
    }

    [Fact]
    public void Werte_bleiben_in_den_Grenzen_alter_Leser()
    {
        using var _ = Lang(UiLanguage.De);
        var folder = @"C:\" + new string('o', 5000);
        var notes = new[]
        {
            AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.FolderMissing, ("folder", folder)),
            AutoTaskRunNote.RulesRejectedTask("folder", new string('c', 5000)),
            AutoTaskRunNote.LaunchRejectedWithReason(AutoTaskLaunchReasons.TaskInvalid, ("field", "folder"), ("check", new string('d', 5000))),
        };
        foreach (var note in notes)
        {
            Assert.True(note.Values!.Count <= 4);
            Assert.All(note.Values.Values, v => Assert.True(v.Length <= AutoTaskRunNotes.MaxValueChars));
        }
        var dir = Folder("grenzen");
        Record("detail", notes).Write(dir);
        var read = AutoTaskRunRecord.Read(dir)!;
        Assert.NotNull(read.Notes);
        Assert.Equal(3, read.Notes!.Count);
    }

    [Fact]
    public void Lauf_von_1_6_0_zeigt_error()
    {
        var json = Raw("[{\"code\":\"launchRejected\",\"values\":{\"error\":\"Ordner fehlt: C:\\\\x\"}}]");
        var read = ReadRaw(json)!;
        foreach (var language in new[] { UiLanguage.De, UiLanguage.En })
        {
            using var _ = Lang(language);
            Assert.Equal(@"Ordner fehlt: C:\x", AutoTaskRunNotes.Display(read.Notes, read.Detail, NoteSurface.Window));
        }
    }
}
