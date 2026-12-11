// SessionSwitchLocksTests.cs
// Zweck: jede Sperre mit Grund-Code, Marke fremder oder alter
//        Sitzung löst nie aus, fehlende Angabe ist nie „frei“. Ohne Uhr, ohne Dateizugriff.
// Stand: 2026-12-10
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;
using static ClaudeCockpit.Core.Tests.SessionSwitchTestData;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchLocksTests
{
    private static SessionSwitchSettings S => Settings();

    private static SessionSwitchReason R(string code, int? count = null) => new(code, count);

    private static IReadOnlyList<SessionSwitchReason> Core(SessionSwitchInputs i) =>
        SessionSwitchLocks.Core(i, S, SessionSwitchLocks.Mark(i));

    private static IReadOnlyList<SessionSwitchReason> Avail(SessionSwitchInputs i, SessionSwitchSettings? s = null) =>
        SessionSwitchLocks.Availability(i, s ?? S);

    private static SessionSwitchInputs WithFacts(SessionSwitchInputs i, Func<SessionSwitchFacts, SessionSwitchFacts> f) =>
        i with { Facts = f(i.Facts) };

    private static SessionSwitchInputs WithFiles(SessionSwitchInputs i, params HandoverFile[] files) =>
        i with { Scan = ScanOf(i.Now, files) };

    [Fact]
    public void Alle_Sperren_gelten()
    {
        var i = Ready();
        Assert.Empty(Avail(i));
        Assert.Empty(Core(i));
        Assert.Equal("marked", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal(T0, SessionSwitchLocks.Mark(i).Modified);
    }

    [Fact]
    public void Konstanten()
    {
        Assert.Equal(TimeSpan.FromSeconds(4), SessionSwitchLocks.ScanMaxAge);
        Assert.False(SessionSwitchLocks.LockWhenMinimized);
    }

    [Theory]
    [InlineData("hooks")]
    [InlineData("ended")]
    [InlineData("nomain")]
    [InlineData("nostart-null")]
    [InlineData("nostart-other")]
    public void S1(string kind)
    {
        var i = Ready();
        i = kind switch
        {
            "hooks" => i with { HooksOk = false },
            "ended" => i with { ClaudeRunning = false },
            "nomain" => i with { MainSessionId = null },
            "nostart-null" => WithFacts(i, f => f with { LastSessionStart = null }),
            _ => WithFacts(i, f => f with { LastSessionStart = new SessionStartFact("s-other", "startup", T0) }),
        };
        Assert.Equal([R(kind == "ended" ? "claude-ended" : "hooks-off")], Avail(i));
    }

    [Fact]
    public void S2_Lader_und_Ordner()
    {
        Assert.Equal([R("no-loader")], Avail(Ready(), Settings(ownRoutine: false)));
        var invalid = Ready() with { Scan = new HandoverScanResult(HandoverFolderState.Invalid, [], T0.AddSeconds(10)) };
        Assert.Equal([R("folder-invalid")], Avail(invalid));
        var missing = Ready() with { Scan = new HandoverScanResult(HandoverFolderState.Missing, [], T0.AddSeconds(10)) };
        Assert.Empty(Avail(missing));
        Assert.Equal([R("no-mark")], Core(missing));
    }

    [Fact]
    public void S3_kein_Bericht()
    {
        var i = WithFiles(Ready());
        Assert.Equal("none", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal([R("no-mark")], Core(i));
        Assert.Equal("none", SessionSwitchLocks.Mark(Ready() with { Scan = null }).Report);
    }

    [Fact]
    public void S3_Datei_ohne_Marke()
    {
        var i = WithFiles(Ready(), FileOf("s-main", T0, null));
        Assert.Equal("present", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal([R("no-mark")], Core(i));
    }

    [Fact]
    public void Marke_einer_anderen_Sitzung_löst_nie_aus()
    {
        // Datei trägt den Namen der Hauptsitzung, aber die Marke einer anderen
        var named = WithFiles(Ready(), FileOf("s-main", T0, "s-other"));
        Assert.Equal("present", SessionSwitchLocks.Mark(named).Report);
        Assert.Equal([R("no-mark")], Core(named));
        // Datei einer anderen Sitzung mit deren Marke: nicht maßgeblich
        var other = WithFiles(Ready(), FileOf("s-other", T0, "s-other"));
        Assert.Equal("none", SessionSwitchLocks.Mark(other).Report);
        Assert.Equal([R("no-mark")], Core(other));
    }

    [Fact]
    public void Marke_vor_LastPrompt_ist_veraltet()
    {
        var i = WithFacts(Ready(), f => f with { LastPrompt = new PromptFact("s-main", T0.AddSeconds(2), "h", false, false) });
        Assert.Equal("outdated", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal([R("mark-outdated")], Core(i));
    }

    [Fact]
    public void Gleiche_Zeit_gilt_nicht_als_nach()
    {
        var i = WithFacts(Ready(), f => f with { LastPrompt = new PromptFact("s-main", T0, "h", false, false) });
        Assert.Equal([R("mark-outdated")], Core(i));
        var c = WithFacts(Ready(), f => f with { LastCompact = new SessionStartFact("s-main", "compact", T0) });
        Assert.Equal([R("mark-outdated")], Core(c));
        var s = WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { At = T0 } });
        Assert.Equal([R("no-stop")], Core(s));
    }

    [Fact]
    public void TaskNotification_nach_der_Marke_macht_sie_veraltet()
    {
        var i = WithFacts(Ready(), f => f with { LastPrompt = new PromptFact("s-main", T0.AddSeconds(2), "h", true, false) });
        Assert.Equal([R("mark-outdated")], Core(i));
    }

    [Fact]
    public void CronPrompt_nach_der_Marke_macht_sie_veraltet()
    {
        var i = WithFacts(Ready(), f => f with { LastPrompt = new PromptFact("s-main", T0.AddSeconds(2), "h", false, true) });
        Assert.Equal([R("mark-outdated")], Core(i));
    }

    [Fact]
    public void LastCompact_nach_der_Marke_ist_veraltet()
    {
        var i = WithFacts(Ready(), f => f with { LastCompact = new SessionStartFact("s-main", "compact", T0.AddSeconds(2)) });
        Assert.Equal([R("mark-outdated")], Core(i));
        var before = WithFacts(Ready(), f => f with { LastCompact = new SessionStartFact("s-main", "compact", T0.AddSeconds(-5)) });
        Assert.Empty(Core(before));
    }

    [Fact]
    public void Prompt_und_Compact_einer_anderen_Sitzung_zählen_nicht()
    {
        var i = WithFacts(Ready(), f => f with
        {
            LastPrompt = new PromptFact("s-other", T0.AddSeconds(5), "h", false, false),
            LastCompact = new SessionStartFact("s-other", "compact", T0.AddSeconds(5)),
        });
        Assert.Equal("marked", SessionSwitchLocks.Mark(i).Report);
    }

    [Fact]
    public void Neuer_Bericht_ohne_Marke_gilt()
    {
        var i = WithFiles(Ready(), FileOf("s-main", T0, "s-main", "2026-12-09_0900-s-main.md"),
            FileOf("s-main", T0.AddSeconds(3), null, "2026-12-10_1201-s-main.md"));
        Assert.Equal("present", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal([R("no-mark")], Core(i));
    }

    [Fact]
    public void Jüngster_markierter_Bericht_entscheidet_ohne_Namensregel()
    {
        // eine Datei ohne passenden Namen, aber mit Marke der Hauptsitzung, ist maßgeblich, wenn sie die jüngste ist
        var i = WithFiles(Ready(), FileOf("x", T0.AddSeconds(-30), null, "alt-s-main.md"),
            FileOf("x", T0, "s-main", "irgendwas.md"));
        Assert.Equal("marked", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal(T0, SessionSwitchLocks.Mark(i).Modified);
    }

    [Fact]
    public void Kurzname_nutzt_die_ersten_acht_Zeichen()
    {
        var main = "abcdef12-3456-7890";
        var i = Ready(main);
        i = WithFiles(i, FileOf("x", T0, null, "2026-12-10_1200-abcdef12.md"));
        Assert.Equal("present", SessionSwitchLocks.Mark(i).Report);
    }

    [Fact]
    public void Alte_Marke_nach_Resume_löst_nicht_aus()
    {
        var i = Ready("s-old");
        i = WithFacts(i, f => f with { LastStop = new StopFact("s-main", T0.AddSeconds(1), 0, 0, []) });
        Assert.Equal("marked", SessionSwitchLocks.Mark(i).Report);
        Assert.Equal([R("no-stop")], Core(i));
        var prompted = WithFacts(i, f => f with { LastPrompt = new PromptFact("s-old", T0.AddSeconds(5), "h", false, false) });
        Assert.Equal([R("mark-outdated")], Core(prompted));
    }

    [Fact]
    public void S4_kein_gültiger_Stop()
    {
        Assert.Equal([R("no-stop")], Core(WithFacts(Ready(), f => f with { LastStop = null })));
        Assert.Equal([R("no-stop")], Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { At = T0.AddSeconds(-1) } })));
        Assert.Equal([R("no-stop")], Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { SessionId = "s-other" } })));
    }

    [Fact]
    public void Fehlendes_Array_heißt_unbekannt()
    {
        Assert.Equal([R("tasks-unknown")], Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { BackgroundCount = null } })));
        Assert.Equal([R("tasks-unknown")], Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { CronCount = null } })));
        Assert.Equal([R("tasks-unknown")], Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { BackgroundCount = null, CronCount = null } })));
        Assert.Equal([R("tasks-unknown"), R("crons", 1)],
            Core(WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { BackgroundCount = null, CronCount = 1 } })));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    public void S4_Hintergrund_und_Crons(int background, int crons)
    {
        var i = WithFacts(Ready(), f => f with { LastStop = f.LastStop! with { BackgroundCount = background, CronCount = crons } });
        var expected = new List<SessionSwitchReason>();
        if (background > 0) expected.Add(R("background", background));
        if (crons > 0) expected.Add(R("crons", crons));
        Assert.Equal(expected, Core(i));
    }

    [Fact]
    public void S5()
    {
        Assert.Equal([R("agents", 2)], Core(Ready() with { RunningMainAgents = 2 }));
        Assert.Equal([R("claude-working")], Core(Ready() with { MainState = MainState.Working }));
        Assert.Equal([R("claude-waiting")], Core(Ready() with { MainState = MainState.Waiting }));
    }

    [Fact]
    public void S6()
    {
        var i = Ready();
        Assert.Equal([R("quiet")], Core(WithFacts(i, f => f with { LastWorkAt = i.Now.AddSeconds(-3) })));
        Assert.Equal([R("quiet")], Core(i with { LastBusyAt = i.Now.AddSeconds(-1) }));
        Assert.Equal([R("quiet")], Core(WithFiles(i, FileOf("s-main", i.Now.AddSeconds(-2), "s-main")) with
        {
            Facts = WithFacts(i, f => f with { LastStop = f.LastStop! with { At = i.Now.AddSeconds(-1) } }).Facts,
        }));
        Assert.Empty(Core(WithFacts(i, f => f with { LastWorkAt = i.Now.AddSeconds(-6) })));
        Assert.Empty(Core(i with { LastBusyAt = i.Now.AddSeconds(-5) })); // genau quietSeconds: ruhig genug
    }

    [Fact]
    public void S6_veralteter_Scan()
    {
        var i = Ready();
        Assert.Equal([R("quiet")], Core(i with { Scan = i.Scan! with { ScannedAt = i.Now.AddSeconds(-5) } }));
        Assert.Empty(Core(i with { Scan = i.Scan! with { ScannedAt = i.Now.AddSeconds(-3) } }));
    }

    [Fact]
    public void Minimiert()
    {
        var i = Ready() with { Minimized = true };
        Assert.Empty(Core(i)); // Konstante false, minimiert sperrt nicht
        Assert.Equal([R("minimized")], SessionSwitchLocks.Core(i, S, SessionSwitchLocks.Mark(i), true));
        Assert.Empty(SessionSwitchLocks.Core(Ready(), S, SessionSwitchLocks.Mark(Ready()), true));
    }

    [Fact]
    public void Mehrere_Gründe_in_fester_Reihenfolge()
    {
        var i = Ready() with { RunningMainAgents = 1 };
        i = WithFacts(i, f => f with
        {
            LastStop = f.LastStop! with { BackgroundCount = 1 },
            LastWorkAt = i.Now.AddSeconds(-3),
        });
        Assert.Equal([R("background", 1), R("agents", 1), R("quiet")], Core(i));
    }

    [Fact]
    public void Ungültige_Marke_nennt_nur_S3()
    {
        var i = Ready() with { RunningMainAgents = 2, MainState = MainState.Working, Minimized = true };
        i = WithFiles(i);
        Assert.Equal([R("no-mark")], SessionSwitchLocks.Core(i, S, SessionSwitchLocks.Mark(i), true));
    }
}
