// Stand: 2026-12-21
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverRoutineTests
{
    private const string Sid = "7fa50d5a-1111-2222-3333-444455556666";
    private const string Project = @"C:\P";
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 14, 12, 0, TimeSpan.FromHours(1));
    private static readonly long NowMs = Now.ToUnixTimeMilliseconds();
    private static readonly long CycleMs = Now.AddHours(-1).ToUnixTimeMilliseconds();
    private static readonly string Folder = Path.Combine(Project, HandoverDefaults.CockpitFolder.Replace('/', '\\'));
    private static readonly string Requested = Rel("2026-12-21_1412-7fa50d5a.md");
    private static readonly string Mark = HandoverMark.Line(Sid);
    private static readonly string[] All = ["report", "remind", "switch:40", "switch:45"];

    /// <summary>Pfad relativ zum Projekt, wie ihn Claude im Text sieht (mit „/“).</summary>
    private static string Rel(string name) => HandoverDefaults.CockpitFolder + "/" + name;

    private static RoutineFile Routine(int? percent, bool auto = true) =>
        new(RoutineFile.CurrentVersion, 7, 8, "de", true, auto, Project, Folder, null, new RoutineLevels(30, 35, [40, 45]), 14,
            percent is { } p ? new RoutineContext(Sid, p) : null, @"C:\L");

    private static RoutineFile At(RoutineFile r, int percent) => r with { Context = new RoutineContext(Sid, percent) };

    private static HandoverInput Prompt { get; } = new("UserPromptSubmit", Sid, null, null);
    private static HandoverInput Tool { get; } = new("PostToolUse", Sid, null, null);
    private static HandoverInput Start(string? source) => new("SessionStart", Sid, null, source);

    private static HandoverState One(long cycleStartMs, string[] asked, string? reportPath = null, long? lastLineMs = null, bool waitLow = false) =>
        HandoverState.Empty.With(new HandoverSessionState(Sid, cycleStartMs, asked, reportPath, lastLineMs, waitLow));

    private static HandoverFileInfo F(string name, DateTimeOffset modified) => new(name, modified);

    /// <summary>Dateiliste mit Zähler: zeigt, ob und wie oft Decide sie abfragt.</summary>
    private sealed class Listing(params HandoverFileInfo[] files)
    {
        public int Calls { get; private set; }

        public IReadOnlyList<HandoverFileInfo> List()
        {
            Calls++;
            return files;
        }
    }

    private static HandoverDecision Decide(HandoverInput input, RoutineFile routine, HandoverState state, Listing? files = null) =>
        HandoverRoutine.Decide(input, routine, state, Now, (files ?? new Listing()).List);

    private static HandoverSessionState S(HandoverDecision d) => Assert.IsType<HandoverSessionState>(d.State.For(Sid));

    /// <summary>Gefragte Stufen als Menge; die feste Reihenfolge prüft ein eigener Test.</summary>
    private static void AssertAsked(HandoverDecision d, params string[] expected) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), S(d).Asked.Order(StringComparer.Ordinal));

    private static void AssertSilent(HandoverDecision d, HandoverState before, string code)
    {
        Assert.Equal(code, d.Code);
        Assert.Null(d.Context);
        Assert.Same(before, d.State);
    }

    // ---------- Teil A: Ausgabe, Grenzen, Codes ----------

    [Fact]
    public void Ausgabe_hat_nur_hookSpecificOutput()
    {
        var bytes = HandoverRoutine.Output("PostToolUse", "x äö `<>`");
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
        var top = doc.RootElement.EnumerateObject().ToList();
        Assert.Single(top);
        Assert.Equal("hookSpecificOutput", top[0].Name);
        Assert.Equal(2, top[0].Value.EnumerateObject().Count());
        Assert.Equal("PostToolUse", top[0].Value.GetProperty("hookEventName").GetString());
        Assert.Equal("x äö `<>`", top[0].Value.GetProperty("additionalContext").GetString());
    }

    [Fact]
    public void Grenzen_sind_festgelegt()
    {
        Assert.Equal(2000, HandoverRoutine.MaxContextChars);
        Assert.Equal(TimeSpan.FromMinutes(10), HandoverRoutine.LineInterval);
    }

    [Fact]
    public void Codes_haben_ihre_Werte()
    {
        Assert.Equal("cockpit-gone", HandoverCodes.CockpitGone);
        Assert.Equal("busy", HandoverCodes.Busy);
        Assert.Equal("too-large", HandoverCodes.TooLarge);
        Assert.Equal("bad-args", HandoverCodes.BadArgs);
        Assert.Equal("error", HandoverCodes.Error);
        Assert.Equal("no-report", HandoverCodes.NoReport);
    }

    // ---------- Teil B: Stufen ----------

    [Fact]
    public void Unter_report_stumm()
    {
        var files = new Listing();
        AssertSilent(Decide(Tool, Routine(29), HandoverState.Empty, files), HandoverState.Empty, HandoverCodes.None);
        AssertSilent(Decide(Prompt, Routine(29), HandoverState.Empty, files), HandoverState.Empty, HandoverCodes.None);
        Assert.Equal(0, files.Calls);
    }

    [Fact]
    public void Report_ab_30_einmal()
    {
        var first = Decide(Tool, Routine(30), HandoverState.Empty);
        Assert.Equal(HandoverCodes.Report, first.Code);
        Assert.NotNull(first.Context);
        Assert.StartsWith(HandoverTexts.Current.Prefix, first.Context);
        Assert.Contains(".cockpit/handover/2026-12-21_1412-7fa50d5a.md", first.Context);
        Assert.DoesNotContain("handover-complete", first.Context);
        Assert.Equal(HandoverTexts.Current.Report(30, 30, Requested, null), first.Context);
        Assert.Equal(Requested, S(first).ReportPath);
        AssertAsked(first, "report");

        var files = new Listing();
        AssertSilent(Decide(Prompt, Routine(30), first.State, files), first.State, HandoverCodes.None);
        AssertSilent(Decide(Tool, Routine(34), first.State, files), first.State, HandoverCodes.None);
        Assert.Equal(0, files.Calls);
    }

    [Fact]
    public void Report_mit_Vorlage_nennt_sie()
    {
        var withTemplate = Routine(30) with { Template = Path.Combine(Folder, HandoverDefaults.TemplateName) };
        var d = Decide(Tool, withTemplate, HandoverState.Empty);
        Assert.Contains(Rel("TEMPLATE.md"), d.Context);
        Assert.DoesNotContain(HandoverTexts.Current.Outline, d.Context);
        Assert.Equal(HandoverTexts.Current.Report(30, 30, Requested, Rel("TEMPLATE.md")), d.Context);

        var plain = Decide(Tool, Routine(30), HandoverState.Empty);
        Assert.Contains(HandoverTexts.Current.Outline, plain.Context);
    }

    [Fact]
    public void Sprung_über_mehrere_Stufen_ein_Hinweis()
    {
        var d = Decide(Prompt, Routine(46), HandoverState.Empty);
        Assert.Equal(HandoverCodes.Switch, d.Code);
        AssertAsked(d, All);
        Assert.Contains(Mark, d.Context);
        Assert.Equal(HandoverTexts.Current.Switch(46, 45, Requested, Mark, true), d.Context);
        Assert.Equal(Requested, S(d).ReportPath);   // Pfad jetzt gewählt und gemerkt
        Assert.Equal(NowMs, S(d).LastLineMs);

        AssertSilent(Decide(Prompt, Routine(46), d.State), d.State, HandoverCodes.None);
        AssertSilent(Decide(Tool, Routine(46), d.State), d.State, HandoverCodes.None);
    }

    [Fact]
    public void Sprung_über_report_und_remind_ergibt_Report()
    {
        var d = Decide(Tool, Routine(36), HandoverState.Empty);
        Assert.Equal(HandoverCodes.Report, d.Code);
        AssertAsked(d, "report", "remind");
        Assert.Equal(HandoverTexts.Current.Report(36, 30, Requested, null), d.Context);
    }

    [Fact]
    public void Remind_nur_ohne_Bericht()
    {
        var state = One(CycleMs, ["report"], Requested);
        var withReport = new Listing(F("2026-12-21_1412-7fa50d5a.md", Now.AddMinutes(-5)));
        var quiet = Decide(Tool, Routine(36), state, withReport);
        Assert.Equal(HandoverCodes.None, quiet.Code);
        Assert.Null(quiet.Context);
        AssertAsked(quiet, "report", "remind");
        Assert.Equal(1, withReport.Calls);

        var loud = Decide(Tool, Routine(36), state, new Listing());
        Assert.Equal(HandoverCodes.Remind, loud.Code);
        Assert.Equal(HandoverTexts.Current.Remind(36, 35, Requested), loud.Context);
        AssertAsked(loud, "report", "remind");
    }

    [Fact]
    public void Bericht_vor_dem_Zyklus_zählt_nicht()
    {
        var state = One(Now.AddMinutes(-30).ToUnixTimeMilliseconds(), ["report"], Requested);
        var files = new Listing(F("2026-12-21_1312-7fa50d5a.md", Now.AddMinutes(-60)), F("2026-12-21_1400-aaaaaaaa.md", Now.AddMinutes(-1)));
        var d = Decide(Tool, Routine(36), state, files);
        Assert.Equal(HandoverCodes.Remind, d.Code);
        Assert.Equal(HandoverTexts.Current.Remind(36, 35, Requested), d.Context);
    }

    [Fact]
    public void Wechselbitte_mit_und_ohne_Automatik()
    {
        var reportPath = Rel("2026-12-21_1300-7fa50d5a.md");
        var state = One(CycleMs, ["report", "remind"], reportPath);
        var on = Decide(Tool, Routine(41, auto: true), state);
        var off = Decide(Tool, Routine(41, auto: false), state);
        Assert.Equal(HandoverCodes.Switch, on.Code);
        Assert.Equal(HandoverCodes.Switch, off.Code);
        Assert.Equal(HandoverTexts.Current.Switch(41, 40, reportPath, Mark, true), on.Context);
        Assert.Equal(HandoverTexts.Current.Switch(41, 40, reportPath, Mark, false), off.Context);
        Assert.NotEqual(on.Context, off.Context);
        Assert.Contains(Mark, on.Context);
        Assert.Contains(Mark, off.Context);

        // Ein vorhandener Bericht der Sitzung im Zyklus geht vor ReportPath; ReportPath bleibt, wie er war.
        var existing = new Listing(F("2026-12-21_1350-7fa50d5a.md", Now.AddMinutes(-20)), F("2026-12-21_1355-aaaaaaaa.md", Now.AddMinutes(-10)),
            F("2026-12-21_1320-7fa50d5a.md", Now.AddMinutes(-50)));
        var withFile = Decide(Tool, Routine(41), state, existing);
        Assert.Equal(HandoverTexts.Current.Switch(41, 40, Rel("2026-12-21_1350-7fa50d5a.md"), Mark, true), withFile.Context);
        Assert.Equal(reportPath, S(withFile).ReportPath);
        Assert.Equal(1, existing.Calls);
    }

    [Fact]
    public void Zeile_über_Wechselstufe_höchstens_alle_10_min()
    {
        var files = new Listing();
        var nine = One(CycleMs, All, Requested, Now.AddMinutes(-9).ToUnixTimeMilliseconds());
        AssertSilent(Decide(Prompt, Routine(47), nine, files), nine, HandoverCodes.None);
        Assert.Equal(0, files.Calls);

        var ten = One(CycleMs, All, Requested, Now.AddMinutes(-10).ToUnixTimeMilliseconds());
        var line = Decide(Prompt, Routine(47), ten);
        Assert.Equal(HandoverCodes.Line, line.Code);
        Assert.Equal(HandoverTexts.Current.Line(47, Requested, Mark), line.Context);
        Assert.Equal(NowMs, S(line).LastLineMs);
        AssertAsked(line, All);

        // Pfad wie bei der Wechselbitte: der vorhandene Bericht der Sitzung geht vor ReportPath.
        var withFile = Decide(Prompt, Routine(47), ten, new Listing(F("2026-12-21_1350-7fa50d5a.md", Now.AddMinutes(-20))));
        Assert.Equal(HandoverTexts.Current.Line(47, Rel("2026-12-21_1350-7fa50d5a.md"), Mark), withFile.Context);

        var never = One(CycleMs, All, Requested);
        Assert.Equal(HandoverCodes.Line, Decide(Prompt, Routine(47), never).Code);

        var old = One(CycleMs, All, Requested, Now.AddHours(-1).ToUnixTimeMilliseconds());
        AssertSilent(Decide(Tool, Routine(47), old, files), old, HandoverCodes.None);
        var below = One(CycleMs, ["report", "remind"], Requested);
        AssertSilent(Decide(Prompt, Routine(39), below, files), below, HandoverCodes.None);
        Assert.Equal(0, files.Calls);
    }

    [Fact]
    public void Compact_beginnt_neuen_Zyklus()
    {
        var old = One(Now.AddHours(-3).ToUnixTimeMilliseconds(), All, Rel("2026-12-21_1100-7fa50d5a.md"), Now.AddMinutes(-30).ToUnixTimeMilliseconds());
        var files = new Listing();
        var d = Decide(Start("compact"), Routine(46), old, files);
        Assert.Equal(HandoverCodes.Compact, d.Code);
        Assert.Equal(HandoverTexts.Current.Compact(Requested, null), d.Context);
        var s = S(d);
        Assert.Equal(NowMs, s.CycleStartMs);
        AssertAsked(d, "report");
        Assert.Equal(Requested, s.ReportPath);
        Assert.Null(s.LastLineMs);
        Assert.True(s.WaitLow);
        Assert.Equal(0, files.Calls);

        // Danach zählt ein Bericht von vor der Verdichtung nicht mehr.
        var low = Decide(Tool, Routine(12), d.State);
        var later = Decide(Tool, Routine(36), low.State, new Listing(F("2026-12-21_1100-7fa50d5a.md", Now.AddMinutes(-1))));
        Assert.Equal(HandoverCodes.Remind, later.Code);
        Assert.Equal(HandoverTexts.Current.Remind(36, 35, Requested), later.Context);
    }

    [Fact]
    public void Startup_und_clear_zeigen_neuesten_offenen_Bericht()
    {
        var young = Now.AddDays(-1);
        foreach (var source in new[] { "startup", "clear" })
        {
            var oldEntry = One(1, All, Requested, 2, waitLow: true);
            var files = new Listing(F("TEMPLATE.md", Now.AddMinutes(-1)), F("template.md", Now.AddMinutes(-2)), F("x-snapshot.md", Now.AddMinutes(-3)),
                F("2026-12-01_0900-bbbbbbbb.md", Now.AddDays(-20)), F("2026-12-20_0900-aaaaaaaa.md", young));
            var d = Decide(Start(source), Routine(null), oldEntry, files);
            Assert.Equal(HandoverCodes.Pointer, d.Code);
            var written = young.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            Assert.Equal(HandoverTexts.Current.Pointer(Rel("2026-12-20_0900-aaaaaaaa.md"), written), d.Context);
            var s = S(d);
            Assert.Equal(NowMs, s.CycleStartMs);
            Assert.Empty(s.Asked);
            Assert.Null(s.ReportPath);
            Assert.Null(s.LastLineMs);
            Assert.False(s.WaitLow);
            Assert.Equal(1, files.Calls);

            var none = Decide(Start(source), Routine(null), HandoverState.Empty,
                new Listing(F("TEMPLATE.md", Now.AddMinutes(-1)), F("x-snapshot.md", Now.AddMinutes(-3)), F("2026-12-01_0900-bbbbbbbb.md", Now.AddDays(-20))));
            Assert.Equal(HandoverCodes.NoReport, none.Code);
            Assert.Null(none.Context);
            Assert.Equal(NowMs, S(none).CycleStartMs);
            Assert.False(S(none).WaitLow);
        }

        // Grenze: genau openReportDays alt zählt noch, eine Minute älter nicht.
        var edge = Decide(Start("startup"), Routine(null), HandoverState.Empty, new Listing(F("2026-12-07_1412-cccccccc.md", Now.AddDays(-14))));
        Assert.Equal(HandoverCodes.Pointer, edge.Code);
        var over = Decide(Start("startup"), Routine(null), HandoverState.Empty,
            new Listing(F("2026-12-07_1411-cccccccc.md", Now.AddDays(-14).AddMinutes(-1))));
        Assert.Equal(HandoverCodes.NoReport, over.Code);
    }

    // ---------- Teil B: stumm ----------

    [Fact]
    public void Resume_und_fork_stumm()
    {
        var state = One(1, ["report"]);
        foreach (var source in new[] { "resume", "fork", "", null })
        {
            var files = new Listing();
            AssertSilent(Decide(Start(source), Routine(41), state, files), state, HandoverCodes.Ignored);
            Assert.Equal(0, files.Calls);
        }
    }

    [Fact]
    public void Anderes_Ereignis_ignoriert()
    {
        var state = One(1, []);
        foreach (var name in new[] { "Stop", "PreToolUse", "SubagentStop", "userpromptsubmit", "" })
        {
            var files = new Listing();
            AssertSilent(Decide(new HandoverInput(name, Sid, null, "startup"), Routine(46), state, files), state, HandoverCodes.Ignored);
            Assert.Equal(0, files.Calls);
        }
    }

    [Fact]
    public void Subagent_stumm()
    {
        var state = One(1, []);
        foreach (var input in new[] { Start("startup"), Start("clear"), Start("compact"), Prompt, Tool })
        {
            var files = new Listing(F("2026-12-20_0900-aaaaaaaa.md", Now.AddDays(-1)));
            AssertSilent(Decide(input with { AgentId = "a1" }, Routine(46), state, files), state, HandoverCodes.Agent);
            Assert.Equal(0, files.Calls);
        }
    }

    [Fact]
    public void Andere_Sitzung_stumm()
    {
        var state = One(1, []);
        var other = Routine(46) with { Context = new RoutineContext("8bb00000-1111-2222-3333-444455556666", 46) };
        foreach (var input in new[] { Prompt, Tool })
        {
            var files = new Listing();
            AssertSilent(Decide(input, other, state, files), state, HandoverCodes.NoContext);
            Assert.Equal(0, files.Calls);
        }
    }

    [Fact]
    public void Context_null_stumm()
    {
        var state = One(1, []);
        foreach (var input in new[] { Prompt, Tool })
            AssertSilent(Decide(input, Routine(null), state), state, HandoverCodes.NoContext);
    }

    [Fact]
    public void Routine_aus_stumm()
    {
        var state = One(1, []);
        var off = Routine(46) with { Routine = false };
        foreach (var input in new[] { Start("startup"), Start("compact"), Prompt, Tool })
            AssertSilent(Decide(input, off, state), state, HandoverCodes.Off);
    }

    [Fact]
    public void Ordner_null_stumm()
    {
        var state = One(1, []);
        var noFolder = Routine(46) with { Folder = null };
        foreach (var input in new[] { Start("startup"), Start("compact"), Prompt, Tool })
            AssertSilent(Decide(input, noFolder, state), state, HandoverCodes.NoFolder);
    }

    [Fact]
    public void Ohne_Sitzung_stumm()
    {
        var state = One(1, []);
        foreach (var sid in new[] { null, "" })
            foreach (var input in new[] { Start("startup"), Prompt, Tool })
                AssertSilent(Decide(input with { SessionId = sid }, Routine(46), state), state, HandoverCodes.NoSession);
    }

    [Fact]   // nur ASCII-Buchstaben, Ziffern und „-“, sonst wie fehlend
    public void Ungültige_Sitzungskennung_stumm()
    {
        var state = One(1, []);
        foreach (var sid in new[] { "a b", "<x>", "..\\x", "a/b", "ä1", "a\nb", "a_b", "x>" })
            foreach (var input in new[] { Start("startup"), Start("compact"), Prompt, Tool })
            {
                var files = new Listing();
                AssertSilent(Decide(input with { SessionId = sid }, Routine(46) with { Context = new RoutineContext(sid, 46) }, state, files),
                    state, HandoverCodes.NoSession);
                Assert.Equal(0, files.Calls);
            }
        Assert.True(HandoverRoutine.IsValidSessionId(Sid));
        Assert.True(HandoverRoutine.IsValidSessionId("A-z-0-9"));
        foreach (var bad in new[] { null, "", " ", "a b", "ä", "a.b", "a\\b" })
            Assert.False(HandoverRoutine.IsValidSessionId(bad));
    }

    [Fact]   // höchstens 64 Zeichen (Claude liefert 36), hält die Grenze eines Hinweises
    public void Zu_lange_Sitzungskennung_stumm()
    {
        var state = One(1, []);
        var tooLong = new string('a', 65);
        foreach (var input in new[] { Start("startup"), Start("compact"), Prompt, Tool })
        {
            var files = new Listing();
            AssertSilent(Decide(input with { SessionId = tooLong }, Routine(46) with { Context = new RoutineContext(tooLong, 46) }, state, files),
                state, HandoverCodes.NoSession);
            Assert.Equal(0, files.Calls);
        }
        Assert.False(HandoverRoutine.IsValidSessionId(tooLong));
        Assert.True(HandoverRoutine.IsValidSessionId(new string('a', 64)));
        Assert.True(HandoverRoutine.IsValidSessionId(new string('-', 64)));
    }

    [Fact]
    public void Stumme_Gründe_in_fester_Reihenfolge()
    {
        var state = HandoverState.Empty;
        var worst = Routine(46) with { Routine = false, Folder = null };
        var input = Tool with { AgentId = "a1", SessionId = null, EventName = "Stop" };
        AssertSilent(Decide(input, worst, state), state, HandoverCodes.Off);
        AssertSilent(Decide(input, worst with { Routine = true }, state), state, HandoverCodes.Agent);
        AssertSilent(Decide(input with { AgentId = null }, worst with { Routine = true }, state), state, HandoverCodes.NoSession);
        AssertSilent(Decide(input with { AgentId = null, SessionId = Sid }, worst with { Routine = true }, state), state, HandoverCodes.NoFolder);
        AssertSilent(Decide(input with { AgentId = null, SessionId = Sid }, Routine(46), state), state, HandoverCodes.Ignored);
    }

    // ---------- Teil B: Bericht der Sitzung, Sperre, Reihenfolge, Pfade ----------

    [Fact]
    public void Fehlende_Sitzung_zählt_jeden_Bericht()
    {
        var files = new Listing(F("2026-12-20_1000-7fa50d5a.md", Now.AddDays(-1)));
        var d = Decide(Tool, Routine(36), HandoverState.Empty, files);
        Assert.Equal(HandoverCodes.None, d.Code);
        Assert.Null(d.Context);
        AssertAsked(d, "report", "remind");
        Assert.Equal(0, S(d).CycleStartMs);
        Assert.Equal(1, files.Calls);
    }

    [Fact]
    public void Report_entfällt_bei_vorhandenem_Bericht()
    {
        var state = One(CycleMs, []);
        var d = Decide(Tool, Routine(31), state, new Listing(F("2026-12-21_1330-7fa50d5a.md", Now.AddMinutes(-30))));
        Assert.Equal(HandoverCodes.None, d.Code);
        Assert.Null(d.Context);
        AssertAsked(d, "report");
    }

    [Fact]
    public void Compact_mit_altem_Prozent_löst_keine_Wechselbitte_aus()
    {
        var compact = Decide(Start("compact"), Routine(100), HandoverState.Empty);
        var files = new Listing();
        var stale = Decide(Tool, Routine(100), compact.State, files);
        AssertSilent(stale, compact.State, HandoverCodes.None);
        AssertAsked(stale, "report");
        AssertSilent(Decide(Prompt, Routine(100), compact.State, files), compact.State, HandoverCodes.None);
        AssertSilent(Decide(Tool, Routine(30), compact.State, files), compact.State, HandoverCodes.None);
        Assert.Equal(0, files.Calls);

        var low = Decide(Tool, Routine(12), stale.State, files);
        Assert.Equal(HandoverCodes.None, low.Code);
        Assert.Null(low.Context);
        Assert.False(S(low).WaitLow);
        AssertAsked(low, "report");
        Assert.Equal(0, files.Calls);

        var next = Decide(Tool, Routine(41), low.State);
        Assert.Equal(HandoverCodes.Switch, next.Code);
        AssertAsked(next, "report", "remind", "switch:40");
    }

    [Fact]
    public void Compact_Sperre_nur_im_compact_Zyklus()
    {
        var start = Decide(Start("startup"), Routine(46), HandoverState.Empty);
        Assert.False(S(start).WaitLow);
        var d = Decide(Tool, Routine(46), start.State);
        Assert.Equal(HandoverCodes.Switch, d.Code);
    }

    [Fact]
    public void Fehlende_Sitzung_ohne_Sperre()
    {
        var d = Decide(Tool, Routine(41), HandoverState.Empty);
        Assert.Equal(HandoverCodes.Switch, d.Code);
        Assert.Equal(HandoverTexts.Current.Switch(41, 40, Requested, Mark, true), d.Context);
        Assert.False(S(d).WaitLow);
        Assert.Equal(0, S(d).CycleStartMs);
    }

    [Fact]
    public void Asked_steht_in_fester_Reihenfolge()
    {
        var d = Decide(Tool, Routine(46), One(CycleMs, ["switch:40", "report"]));
        Assert.Equal(HandoverCodes.Switch, d.Code);
        Assert.Equal(HandoverTexts.Current.Switch(46, 45, Requested, Mark, true), d.Context);
        Assert.Equal(All, S(d).Asked);

        // Wechselstufen nach Zahl, nicht nach Text („switch:9“ vor „switch:40“).
        var small = Routine(41) with { Levels = new RoutineLevels(3, 5, [9, 40]) };
        var e = Decide(Tool, small, HandoverState.Empty);
        Assert.Equal(new[] { "report", "remind", "switch:9", "switch:40" }, S(e).Asked);
    }

    [Fact]
    public void Dateiname_aus_der_Uhr_ohne_Umrechnung()
    {
        var tokyo = new DateTimeOffset(2026, 12, 21, 22, 12, 0, TimeSpan.FromHours(9));
        var d = HandoverRoutine.Decide(Tool, Routine(30), HandoverState.Empty, tokyo, () => []);
        Assert.Equal(Rel("2026-12-21_2212-7fa50d5a.md"), S(d).ReportPath);
    }

    [Fact]
    public void Ordner_außerhalb_des_Projekts_absolut()
    {
        foreach (var folder in new[] { @"D:\Reports\handover", @"C:\Px\handover" })
        {
            var template = folder + @"\TEMPLATE.md";
            var d = Decide(Tool, Routine(30) with { Folder = folder, Template = template }, HandoverState.Empty);
            var path = folder + @"\2026-12-21_1412-7fa50d5a.md";
            Assert.Equal(HandoverTexts.Current.Report(30, 30, path, template), d.Context);
            Assert.Equal(path, S(d).ReportPath);
        }

        // Ordner gleich dem Projekt: nur der Dateiname.
        var same = Decide(Tool, Routine(30) with { Folder = Project }, HandoverState.Empty);
        Assert.Equal("2026-12-21_1412-7fa50d5a.md", S(same).ReportPath);

        // Projekt in anderer Schreibweise und mit Trenner am Ende: weiter relativ.
        var upper = Decide(Tool, Routine(30) with { ProjectRoot = @"c:\p\" }, HandoverState.Empty);
        Assert.Equal(Requested, S(upper).ReportPath);
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Jeder_Hinweis_höchstens_2000_Zeichen_in_beiden_Sprachen(UiLanguage lang)
    {
        using (UiText.Use(lang))
        {
            var project = @"C:\" + new string('p', 120);
            foreach (var folder in new[] { project + @"\.cockpit\handover", @"D:\" + new string('f', 200) + @"\handover" })
            {
                var r = Routine(0) with { ProjectRoot = project, Folder = folder, Template = folder + @"\TEMPLATE.md" };
                var decisions = new[]
                {
                    Decide(Tool, At(r, 30), HandoverState.Empty),
                    Decide(Tool, At(r, 36), One(CycleMs, ["report"])),
                    Decide(Tool, At(r, 46), HandoverState.Empty),
                    Decide(Tool, At(r, 46) with { Auto = false }, HandoverState.Empty),
                    Decide(Prompt, At(r, 47), One(CycleMs, All)),
                    Decide(Start("compact"), r, HandoverState.Empty),
                    Decide(Start("startup"), r, HandoverState.Empty, new Listing(F("2026-12-20_0900-aaaaaaaa.md", Now.AddDays(-1)))),
                };
                Assert.Equal(
                    new[] { HandoverCodes.Report, HandoverCodes.Remind, HandoverCodes.Switch, HandoverCodes.Switch, HandoverCodes.Line, HandoverCodes.Compact, HandoverCodes.Pointer },
                    decisions.Select(d => d.Code));
                foreach (var d in decisions)
                {
                    Assert.NotNull(d.Context);
                    Assert.StartsWith(HandoverTexts.Current.Prefix, d.Context);
                    Assert.True(d.Context.Length <= HandoverRoutine.MaxContextChars, $"{d.Code}: {d.Context.Length}");
                }
            }
        }
    }
}
