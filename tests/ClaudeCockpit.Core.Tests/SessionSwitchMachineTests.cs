// SessionSwitchMachineTests.cs – Zustandsautomat der Wechsel-Automatik (SessionSwitchMachine)
// Stand: 2026-12-10
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;
using static ClaudeCockpit.Core.Tests.SessionSwitchTestData;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchMachineTests
{
    private static SessionSwitchSettings Off => Settings() with { Auto = false };

    private static IEnumerable<string> Codes(IEnumerable<SessionSwitchReason> r) => r.Select(x => x.Code);

    private static SessionSwitchInputs WithStopArrays(SessionSwitchInputs i, int bg, int cron) =>
        i with { Facts = i.Facts with { LastStop = new StopFact(i.MainSessionId!, i.Facts.LastStop!.At, bg, cron, []) } };

    private static SessionSwitchInputs NoReport(SessionSwitchInputs i) => i with { Scan = ScanOf(i.Now) };

    // ---------- Teil A: Zustände, Gründe, Takt der Vorprüfung ----------

    [Fact]
    public void Aus_ohne_Popup_verlangt_keinen_Scan()
    {
        var d = new SwitchDriver(Off);
        d.Tick();
        Assert.Equal(SessionSwitchState.Off, d.V.State);
        for (var s = 0; s < 600; s++)
            Assert.False(d.M.ScanDue(d.I.Now.AddSeconds(s), false, null));
    }

    [Fact]
    public void Aus_mit_Popup_verlangt_alle_2_s_einen_Scan()
    {
        var d = new SwitchDriver(Off);
        d.Tick();
        var t = d.I.Now;
        Assert.True(d.M.ScanDue(t, true, null));
        Assert.False(d.M.ScanDue(t.AddSeconds(1), true, null));
        Assert.True(d.M.ScanDue(t.AddSeconds(2), true, null));
        Assert.False(d.M.ScanDue(t.AddSeconds(3), true, null));
        Assert.True(d.M.ScanDue(t.AddSeconds(4), true, null));
    }

    [Fact]
    public void Aus_sendet_nie_einen_Lauf()
    {
        var d = new SwitchDriver(Off);
        for (var i = 0; i < 20; i++)
        {
            Assert.Empty(d.Tick().Runs);
            d.Advance(1000);
        }
        Assert.Equal(SessionSwitchState.Off, d.V.State);
    }

    [Fact]
    public void Neuer_Stop_und_Takt_in_waiting_verlangen_einen_Scan()
    {
        var d = new SwitchDriver(Settings(), WithStopArrays(Ready(), 1, 0));
        d.Tick();
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        var t = d.I.Now;
        var stop1 = t.AddSeconds(-1);
        Assert.True(d.M.ScanDue(t, false, stop1));
        Assert.False(d.M.ScanDue(t.AddSeconds(1), false, stop1));
        Assert.True(d.M.ScanDue(t.AddSeconds(2), false, stop1));   // alle 2 s in „waiting“
        Assert.True(d.M.ScanDue(t.AddSeconds(2.5), false, t.AddSeconds(2.4)));   // neuer Stop sofort
    }

    [Fact]
    public void Wartet_auf_Bericht_scannt_nur_bei_Stop()
    {
        var d = new SwitchDriver(Settings(), NoReport(Ready()));
        d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        var t = d.I.Now;
        Assert.False(d.M.ScanDue(t, false, null));
        Assert.False(d.M.ScanDue(t.AddSeconds(10), false, null));
        Assert.True(d.M.ScanDue(t.AddSeconds(11), false, t.AddSeconds(10.5)));
        Assert.False(d.M.ScanDue(t.AddSeconds(12), false, t.AddSeconds(10.5)));
    }

    [Fact]
    public void ScanMaxAge_ist_ScanInterval_plus_PageGrace()
    {
        Assert.Equal(SessionSwitchMachine.ScanInterval + SessionSwitchMachine.PageGrace, SessionSwitchLocks.ScanMaxAge);
    }

    [Fact]
    public void Konstanten_des_Entwurfs()
    {
        Assert.Equal(1000, SessionSwitchMachine.SettleMs);
        Assert.Equal(TimeSpan.FromSeconds(3), SessionSwitchMachine.ClearEchoLimit);
        Assert.Equal(TimeSpan.FromSeconds(15), SessionSwitchMachine.SessionStartLimit);
        Assert.Equal(TimeSpan.FromSeconds(20), SessionSwitchMachine.PromptLineLimit);
        Assert.Equal(TimeSpan.FromSeconds(3), SessionSwitchMachine.PromptEchoLimit);
        Assert.Equal(TimeSpan.FromSeconds(10), SessionSwitchMachine.SubmitLimit);
        Assert.Equal(TimeSpan.FromSeconds(2), SessionSwitchMachine.PageGrace);
        Assert.Equal(TimeSpan.FromSeconds(1), SessionSwitchMachine.PrecheckInterval);
        Assert.Equal(TimeSpan.FromSeconds(2), SessionSwitchMachine.ScanInterval);
    }

    [Fact]
    public void Automatik_ohne_Lader_nicht_verfügbar()
    {
        var d = new SwitchDriver(Settings(ownRoutine: false));
        Assert.Empty(d.Tick().Runs);
        Assert.Equal(SessionSwitchState.Unavailable, d.V.State);
        Assert.Equal(["no-loader"], Codes(d.V.Reasons));
    }

    [Fact]
    public void Wartet_auf_Bericht()
    {
        var d = new SwitchDriver(Settings(), NoReport(Ready()));
        Assert.Empty(d.Tick().Runs);
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal("none", d.V.Report);
    }

    [Fact]
    public void Marke_mit_offener_Sperre_wartet()
    {
        var d = new SwitchDriver(Settings(), WithStopArrays(Ready(), 1, 0));
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal([new SessionSwitchReason("background", 1)], d.V.Reasons);
        Assert.Equal("marked", d.V.Report);
        Assert.Contains(fx.Log, l => l.Contains("background(1)"));
    }

    [Fact]
    public void Vorprüfung_höchstens_jede_Sekunde()
    {
        var d = new SwitchDriver();
        var first = d.Tick().Runs.Single();
        Assert.Equal(new SessionSwitchRun(1, "precheck", null, null), first);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        foreach (var ms in new[] { 300, 300, 300, 100, 1900 })
        {
            d.Advance(ms);
            Assert.Empty(d.Tick().Runs);   // kumuliert 300, 600, 900, 1000, 2900 ms: Id 1 gilt noch nicht als verloren
        }
        d.Advance(100);   // 3000 ms: PrecheckInterval + PageGrace
        var second = d.Tick().Runs.Single();
        Assert.Equal(new SessionSwitchRun(2, "precheck", null, null), second);
    }

    [Fact]
    public void Vorprüfung_ok_startet_Ankündigung()
    {
        var d = new SwitchDriver();
        d.Tick();
        var fx = d.Report(1, "ok");
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Countdown, d.V.State);
        Assert.Equal(d.I.Now.AddSeconds(10), d.V.CountdownEndsAt);
        Assert.Contains("Sitzungswechsel: Ankündigung, Wechsel in 10 s", fx.Log);
        Assert.Null(d.V.RunId);
    }

    [Theory]
    [InlineData("no-prompt-line")]
    [InlineData("prompt-not-empty")]
    [InlineData("menu-open")]
    [InlineData("user-typing")]
    [InlineData("other-sequence")]
    [InlineData("page-hidden")]
    [InlineData("page-slow")]
    public void Vorprüfung_mit_Code_bleibt_wartend(string code)
    {
        var d = new SwitchDriver();
        d.Tick();
        var fx = d.Report(1, code);
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal([new SessionSwitchReason(code)], d.V.Reasons);
        d.Advance(1000);
        var next = d.Tick().Runs.Single();
        Assert.Equal(new SessionSwitchRun(2, "precheck", null, null), next);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("sent")]
    [InlineData("failed-internal")]
    [InlineData("failed-dialog")]
    [InlineData("failed-keys")]
    public void Vorprüfung_unerwartetes_Ergebnis_geht_nach_wartend_ohne_Taste(string result)
    {
        var d = new SwitchDriver();
        d.Tick();
        var fx = d.Report(1, result);
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.NotEmpty(fx.Log);
        d.Advance(1000);
        Assert.Equal("precheck", d.Tick().Runs.Single().Kind);
    }

    [Fact]
    public void Sperre_fällt_während_der_Ankündigung()
    {
        var d = new SwitchDriver();
        d.ToCountdown();
        d.Advance(3000);
        d.I = d.I with { RunningMainAgents = 1 };
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal([new SessionSwitchReason("agents", 1)], d.V.Reasons);
        Assert.Null(d.V.CountdownEndsAt);
    }

    [Fact]
    public void Abbrechen_während_der_Ankündigung()
    {
        var d = new SwitchDriver();
        d.ToCountdown();
        var fx = d.Act(SessionSwitchAction.Cancel);
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("cancelled", d.V.PauseCode);
        Assert.Equal("paused", fx.Notice!.Kind);
        Assert.Equal("cancelled", fx.Notice.Code);
        Assert.False(fx.Notice.Toast);
        Assert.Empty(d.Tick().Runs);
    }

    [Fact]
    public void Ende_der_Ankündigung_mit_veraltetem_Scan()
    {
        var d = new SwitchDriver();
        d.ToCountdown();
        d.Advance(10_000);
        d.I = d.I with { Scan = d.I.Scan! with { ScannedAt = d.I.Now.AddSeconds(-5) } };
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal(["quiet"], Codes(d.V.Reasons));
    }

    [Fact]
    public void NowReasons_werden_immer_berechnet()
    {
        var d = new SwitchDriver(Off, NoReport(Ready()));
        d.Tick();
        Assert.Equal(SessionSwitchState.Off, d.V.State);
        Assert.Equal(["no-mark"], Codes(d.V.NowReasons));
        var ready = new SwitchDriver(Off);
        ready.Tick();
        Assert.Empty(ready.V.NowReasons);
    }

    [Fact]
    public void RunId_der_Ansicht_nur_in_switching()
    {
        var d = new SwitchDriver();
        d.Tick();   // Vorprüfung läuft, erscheint nie in der Ansicht
        Assert.Null(d.V.RunId);
        Assert.Null(d.V.Step);
    }

    [Fact]
    public void Version_steigt_nur_bei_sichtbarer_Änderung()
    {
        var d = new SwitchDriver();
        d.Tick();
        var v = d.V.Version;
        d.Advance(100);
        d.Tick();
        Assert.Equal(v, d.V.Version);
        d.Report(1, "ok");
        Assert.True(d.V.Version > v);
    }

    [Fact]
    public void Prozent_der_Hauptsitzung_steht_in_der_Ansicht()
    {
        var d = new SwitchDriver(Off, Ready() with { UsedPercent = 41.4 });
        d.Tick();
        Assert.Equal(41.4, d.V.Percent);
    }

    [Fact]
    public void Gründe_liefern_Protokollzeile_nur_bei_Änderung()
    {
        var d = new SwitchDriver(Settings(), WithStopArrays(Ready(), 1, 0));
        Assert.Contains(d.Tick().Log, l => l.Contains("wartet"));
        d.Advance(500);
        Assert.Empty(d.Tick().Log);
    }

    [Fact]
    public void Konfiguration_wird_protokolliert()
    {
        var d = new SwitchDriver();
        Assert.Contains(d.Configure(Settings()).Log, l => l == SessionSwitchLog.Configured(true, true));
    }


    [Fact]
    public void Ankündigung_null_Sekunden()
    {
        var s = Settings() with { CountdownSeconds = 0 };
        var d = new SwitchDriver(s);
        d.Tick();
        var fx = d.Report(1, "ok");
        Assert.Equal(new SessionSwitchRun(2, "clear", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
    }

    [Fact]
    public void Ende_der_Ankündigung_sendet_clear()
    {
        var d = new SwitchDriver();
        d.ToCountdown();
        d.Advance(9000);
        Assert.Empty(d.Tick().Runs);
        d.Advance(1000);
        var fx = d.Tick();
        Assert.Equal(new SessionSwitchRun(2, "clear", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        Assert.Equal(1, d.V.Step);
        Assert.Equal(2, d.V.RunId);
    }

    [Fact]
    public void W1_Echo_scheitert()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid, "failed-clear-echo");
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("failed-clear-echo", d.V.PauseCode);
        Assert.Equal(1, d.V.PauseStep);
        Assert.Equal("paused", fx.Notice!.Kind);
        Assert.Equal(1, fx.Notice.Step);
        Assert.True(fx.Notice.Toast);
        Assert.Equal("stop", fx.Runs.Single().Kind);
        Assert.Empty(d.Tick().Runs);
    }

    [Fact]
    public void W1_Vorprüfung_scheitert_zurück_nach_wartend()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid, "menu-open");
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Contains("menu-open", Codes(d.V.Reasons));
        Assert.DoesNotContain(fx.Runs, r => r.Kind is "clear" or "prompt");
        Assert.Null(fx.Notice);
    }

    [Fact]
    public void W2_neue_Sitzung()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var sentAt = d.I.Now;
        d.Advance(500);
        d.Report(cid, "sent");
        Assert.Equal(2, d.V.Step);
        Assert.Equal(cid, d.V.RunId);
        d.I = WithSession(d.I, "s-neu", sentAt.AddMilliseconds(270));
        var fx = d.Tick();
        Assert.Equal(new SessionSwitchRun(3, "prompt", "weiter", 1000), fx.Runs.Single());
        Assert.Equal(3, d.V.Step);
        Assert.Equal(3, d.V.RunId);
    }

    [Fact]
    public void W2_SessionStart_vor_der_Meldung_zählt()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var sentAt = d.I.Now;
        d.Advance(500);
        d.I = WithSession(d.I, "s-neu", sentAt.AddMilliseconds(270));
        var fx = d.Report(cid, "sent");
        Assert.Equal(new SessionSwitchRun(3, "prompt", "weiter", 1000), fx.Runs.Single());
    }

    [Fact]
    public void W2_gleiche_Sitzung_zählt_nicht()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(300);
        d.I = WithSession(d.I, "s-main", d.I.Now);
        Assert.Empty(d.Tick().Runs);
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        Assert.Equal(2, d.V.Step);
    }

    [Fact]
    public void W2_Zeitgrenze()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(14_900);
        Assert.Empty(d.Tick().Runs);
        d.Advance(100);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("failed-no-session-start", d.V.PauseCode);
        Assert.Equal(2, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.True(fx.Notice!.Toast);
    }

    [Theory]
    [InlineData("failed-no-prompt-line", 3)]
    [InlineData("failed-prompt-echo", 4)]
    [InlineData("failed-dialog", 3)]
    [InlineData("failed-keys", 3)]
    [InlineData("failed-internal", 3)]
    public void W3_W4_Fehler_der_Seite(string code, int step)
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(300);
        d.I = WithSession(d.I, "s-neu", d.I.Now);
        var pid = d.Tick().Runs.Single().Id;
        var fx = d.Report(pid, code);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal(code, d.V.PauseCode);
        Assert.Equal(step, d.V.PauseStep);
        Assert.Equal("stop", fx.Runs.Single().Kind);
    }

    private static (SwitchDriver d, long pid, DateTimeOffset promptSentAt) ToW5(SessionSwitchSettings? s = null)
    {
        var d = new SwitchDriver(s);
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(300);
        d.I = WithSession(d.I, "s-neu", d.I.Now);
        var pid = d.Tick().Runs.Single().Id;
        var at = d.I.Now;
        d.Advance(200);
        d.Report(pid, "sent");
        return (d, pid, at);
    }

    [Fact]
    public void W5_Bestätigung()
    {
        var (d, _, _) = ToW5();
        Assert.Equal(5, d.V.Step);
        d.Advance(500);
        d.I = WithPrompt(d.I, "  weiter ", d.I.Now);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(1, d.V.Count);
        Assert.Equal(new SessionSwitchNotice("switched", null, 1, 3, null, null, false), fx.Notice);
        Assert.Contains(fx.Log, l => l.StartsWith("Sitzungswechsel: fertig nach "));
        Assert.Null(d.V.RunId);
        Assert.Empty(fx.Runs);
    }

    [Fact]
    public void W5_Zeitgrenze()
    {
        var (d, pid, _) = ToW5();
        d.Advance(9_700);
        Assert.Empty(d.Tick().Runs);
        d.Advance(300);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("failed-no-submit", d.V.PauseCode);
        Assert.Equal(5, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
    }

    [Fact]
    public void W5_fremder_Prompt_ist_Eingabe_des_Owners()
    {
        var (d, pid, _) = ToW5();
        d.Advance(500);
        d.I = WithPrompt(d.I, "ganz etwas anderes", d.I.Now);
        var fx = d.Tick();
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
        Assert.Null(d.V.PauseCode);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TaskNotification_und_CronPrompt_in_W5_sind_kein_fremder_Prompt(bool taskNotification, bool cron)
    {
        var (d, _, _) = ToW5();
        d.Advance(500);
        d.I = WithPrompt(d.I, "<task-notification>x</task-notification>", d.I.Now, taskNotification, cron);
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        Assert.Equal(5, d.V.Step);
    }

    [Fact]
    public void Eingabe_während_W2_pausiert()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(50);
        var fx = d.Report(cid, "input");
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("input", d.V.PauseCode);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.False(fx.Notice!.Toast);
        d.Advance(2000);
        d.I = WithPrompt(d.I, "anderer Text", d.I.Now);
        d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
    }

    [Fact]
    public void Eingabe_während_W5_pausiert()
    {
        var (d, pid, _) = ToW5();
        var fx = d.Report(pid, "input");
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("input", d.V.PauseCode);
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
    }

    [Fact]
    public void Input_mit_alter_Kennung_wird_verworfen()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid + 40, "input");
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        Assert.Empty(fx.Runs);
        Assert.Contains(fx.Log, l => l.Contains("verworfen"));
    }

    [Fact]
    public void Alte_Lauf_Kennung_wird_verworfen()
    {
        var d = new SwitchDriver();
        d.Tick();
        var before = d.V;
        var fx = d.Report(99, "ok");
        Assert.Contains(fx.Log, l => l.Contains("verworfen"));
        Assert.Equal(before.State, d.V.State);
        Assert.Equal(before.Version, d.V.Version);
    }

    [Fact]
    public void Keine_Meldung_der_Seite()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(4900);
        Assert.Empty(d.Tick().Runs);
        d.Advance(100);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("failed-internal", d.V.PauseCode);
        Assert.Equal(1, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
    }

    [Fact]
    public void Später_eigener_Prompt_hebt_die_Pause_nicht_auf()
    {
        // Runde 1 erfolgreich (Zähler 1), Runde 2 läuft ab (failed-no-submit)
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        Assert.Equal(1, d.V.Count);
        d.NextRound(31);
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(300);
        d.I = WithSession(d.I, "s-3", d.I.Now);
        var pid = d.Tick().Runs.Single().Id;
        var sentAt = d.I.Now;
        d.Advance(200);
        d.Report(pid, "sent");
        d.Advance(10_000);
        d.Tick();
        Assert.Equal("failed-no-submit", d.V.PauseCode);
        // 12 s nach dem Senden kommt der eigene Text doch noch
        d.I = WithPrompt(d.I with { Now = sentAt.AddSeconds(12) }, "weiter", sentAt.AddSeconds(12));
        d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal(1, d.V.Count);
        d.I = WithPrompt(d.I with { Now = sentAt.AddSeconds(61) }, "weiter", sentAt.AddSeconds(61));
        d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
    }


    [Fact]
    public void Zähler_und_Pause_max_in_row()
    {
        var d = new SwitchDriver(Settings() with { MaxInRow = 2, MinMinutes = 1 });
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(2);
        SwitchDriver.AutoSwitch(d, "s-3");
        Assert.Equal(2, d.V.Count);
        d.NextRound(2);
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("max-in-row", d.V.PauseCode);
        Assert.Equal("paused", fx.Notice!.Kind);
        Assert.Equal("max-in-row", fx.Notice.Code);
        Assert.True(fx.Notice.Toast);
        Assert.Equal(2, fx.Notice.Count);
        Assert.Equal(2, fx.Notice.Max);
    }

    [Fact]
    public void Max_in_row_geht_dem_Mindestabstand_vor()
    {
        var d = new SwitchDriver(Settings() with { MaxInRow = 1 });
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(1);
        d.Tick();
        Assert.Equal("max-in-row", d.V.PauseCode);
    }

    [Fact]
    public void Eingabe_des_Owners_setzt_Zähler_zurück_und_hebt_Pause_auf()
    {
        var d = new SwitchDriver(Settings() with { MaxInRow = 1 });
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(1);
        d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        d.Advance(2000);
        d.I = WithPrompt(d.I, "mach etwas anderes", d.I.Now);
        d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
        Assert.Null(d.V.PauseCode);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TaskNotification_und_CronPrompt_sind_keine_Eingabe_des_Owners(bool taskNotification, bool cron)
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(31);
        d.ToCountdown();
        d.Act(SessionSwitchAction.Cancel);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        d.Advance(2000);
        d.I = WithPrompt(d.I, "<task-notification>x</task-notification>", d.I.Now, taskNotification, cron);
        d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal(1, d.V.Count);
    }

    [Fact]
    public void Mindestabstand()
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        var t = d.I.Now;
        d.NextRound(10);
        var fx = d.Tick();
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal([new SessionSwitchReason("interval", null, t.AddMinutes(30))], d.V.Reasons);
        d.NextRound(20);
        Assert.Equal(t.AddMinutes(30), d.I.Now);
        Assert.Equal("precheck", d.Tick().Runs.Single().Kind);
    }

    [Fact]
    public void Jetzt_wechseln_ohne_Zähler_und_Abstand()
    {
        var d = new SwitchDriver(Settings() with { MaxInRow = 1 });
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(1);
        d.Tick();
        Assert.Equal("max-in-row", d.V.PauseCode);   // Pause und Mindestabstand gelten
        var fx = d.Act(SessionSwitchAction.Now);
        Assert.Equal("clear", fx.Runs.Single().Kind);   // sofort, keine Ankündigung
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        d.Finish("s-3", fx.Runs.Single().Id);
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
        Assert.Equal("switched", d.Fx.Notice!.Kind);
        d.NextRound(1);
        Assert.Equal("precheck", d.Tick().Runs.Single().Kind);   // kein Abstand, kein Zähler
    }

    [Fact]
    public void Jetzt_wechseln_bei_Automatik_aus()
    {
        // Menü offen: zurück nach „aus“, der Grund steht bis zum nächsten Takt in NowReasons
        var a = new SwitchDriver(Off);
        var fx = a.Act(SessionSwitchAction.Now);
        Assert.Equal(new SessionSwitchRun(1, "clear", null, null), fx.Runs.Single());
        a.Report(1, "menu-open");
        Assert.Equal(SessionSwitchState.Off, a.V.State);
        Assert.Contains("menu-open", Codes(a.V.NowReasons));
        Assert.Empty(a.Tick().Runs);
        Assert.DoesNotContain("menu-open", Codes(a.V.NowReasons));

        // Erfolg: „aus“ mit Hinweis, kein weiterer Lauf
        var b = new SwitchDriver(Off);
        SwitchDriver.ManualSwitch(b, "s-2");
        Assert.Equal(SessionSwitchState.Off, b.V.State);
        Assert.Equal("switched", b.Fx.Notice!.Kind);
        b.NextRound(60);
        Assert.Empty(b.Tick().Runs);

        // Fehlschlag: Pause, „Fortsetzen“ führt nach „aus“
        var c = new SwitchDriver(Off);
        c.Act(SessionSwitchAction.Now);
        c.Report(1, "failed-clear-echo");
        Assert.Equal(SessionSwitchState.Paused, c.V.State);
        c.Act(SessionSwitchAction.Resume);
        Assert.Equal(SessionSwitchState.Off, c.V.State);
        Assert.Empty(c.Tick().Runs);
    }

    [Fact]
    public void Jetzt_wechseln_mit_offener_Sperre()
    {
        var d = new SwitchDriver(Settings(), NoReport(Ready()));
        d.Tick();
        var fx = d.Act(SessionSwitchAction.Now);
        Assert.Empty(fx.Runs);
        Assert.Equal(["no-mark"], Codes(d.V.NowReasons));
    }

    [Fact]
    public void Jetzt_wechseln_während_switching_wird_ignoriert()
    {
        var d = new SwitchDriver();
        d.ToClear();
        var fx = d.Act(SessionSwitchAction.Now);
        Assert.Empty(fx.Runs);
        Assert.Equal(1, d.V.Step);
    }

    [Fact]
    public void Kreislauf()
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(31);
        d.I = d.I with { UsedPercent = 35 };
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("loop", d.V.PauseCode);
        Assert.Equal(35, fx.Notice!.Percent);
        Assert.True(fx.Notice.Toast);
        Assert.Empty(fx.Runs);
    }

    [Fact]
    public void Kreislauf_ohne_Prozentwert_keine_Pause()
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(31);
        d.Tick();
        Assert.NotEqual(SessionSwitchState.Paused, d.V.State);
    }

    [Fact]
    public void Kreislauf_nach_Jetzt_wechseln_keine_Prüfung()
    {
        var d = new SwitchDriver();
        SwitchDriver.ManualSwitch(d, "s-2");
        d.NextRound(1);
        d.I = d.I with { UsedPercent = 35 };
        d.Tick();
        Assert.NotEqual(SessionSwitchState.Paused, d.V.State);
    }

    [Fact]
    public void Neue_Sitzung_des_Owners_setzt_zurück()
    {
        var waiting = new SwitchDriver(Settings(), WithStopArrays(Ready(), 1, 0));
        waiting.Tick();
        Assert.Equal(SessionSwitchState.Waiting, waiting.V.State);
        waiting.Advance(1000);
        waiting.I = ReadyAt("s-andere", waiting.I.Now);   // eigene Marke und Fakten, aber nicht aus dem Wechsel
        waiting.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, waiting.V.State);
        waiting.I = ReadyAt("s-andere", waiting.I.Now.AddSeconds(30));   // erst ein neuerer Bericht gilt wieder
        waiting.Tick();
        Assert.Equal(SessionSwitchState.Waiting, waiting.V.State);

        var paused = new SwitchDriver();
        paused.ToCountdown();
        paused.Act(SessionSwitchAction.Cancel);
        paused.Advance(1000);
        paused.I = ReadyAt("s-andere", paused.I.Now);
        paused.Tick();
        Assert.Equal(SessionSwitchState.Paused, paused.V.State);
    }

    [Fact]
    public void Compact_setzt_zurück()
    {
        var d = new SwitchDriver(Settings(), WithStopArrays(Ready(), 1, 0));
        d.Tick();
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        d.Advance(1000);
        d.I = d.I with { Facts = d.I.Facts with { LastCompact = new SessionStartFact("s-main", "compact", d.I.Now) } };
        d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
    }

    [Fact]
    public void Ausschalten_während_switching()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Configure(Off);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.Off, d.V.State);
        Assert.Empty(d.Tick().Runs);
    }

    [Fact]
    public void Claude_endet_während_switching()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(500);
        d.I = d.I with { ClaudeRunning = false };
        var fx = d.Tick();
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.Unavailable, d.V.State);
    }

    [Fact]
    public void Fortsetzen()
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        d.NextRound(31);
        d.ToCountdown();
        d.Act(SessionSwitchAction.Cancel);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        d.Act(SessionSwitchAction.Resume);
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
        Assert.Null(d.V.PauseCode);
    }

    [Fact]
    public void Protokoll_der_Schritte_nach_Erfolg()
    {
        var d = new SwitchDriver();
        SwitchDriver.AutoSwitch(d, "s-2");
        Assert.Contains(d.Log, l => l == SessionSwitchLog.Countdown(10));
        Assert.Contains(d.Log, l => l.StartsWith("Sitzungswechsel: fertig nach "));
    }

    [Fact]
    public void Kein_clear_oder_prompt_bei_offener_Sperre_am_Ende_der_Ankündigung()
    {
        var d = new SwitchDriver();
        d.ToCountdown();
        d.Advance(10_000);
        d.I = WithStopArrays(d.I, 0, 1);
        var fx = d.Tick();
        Assert.DoesNotContain(fx.Runs, r => r.Kind is "clear" or "prompt");
    }

    // ---------- Teil B: Ergebnis × Lauf-Art, Wächter, Prüfsumme ----------

    [Theory]
    [InlineData("no-prompt-line")]
    [InlineData("prompt-not-empty")]
    [InlineData("menu-open")]
    [InlineData("user-typing")]
    [InlineData("other-sequence")]
    [InlineData("page-hidden")]
    [InlineData("page-slow")]
    public void Lauf_clear_Melde_Codes_der_Vorprüfung_gehen_ohne_Taste_nach_wartend(string code)
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid, code);
        Assert.Empty(fx.Runs);
        Assert.Null(fx.Notice);
        Assert.Equal(SessionSwitchState.Waiting, d.V.State);
        Assert.Equal([new SessionSwitchReason(code)], d.V.Reasons);
    }

    [Theory]
    [InlineData("failed-clear-echo", "failed-clear-echo")]
    [InlineData("failed-dialog", "failed-dialog")]
    [InlineData("failed-keys", "failed-keys")]
    [InlineData("failed-internal", "failed-internal")]
    [InlineData("ok", "failed-internal")]
    [InlineData("failed-prompt-echo", "failed-internal")]
    [InlineData("unbekannt", "failed-internal")]
    public void Lauf_clear_Fehlschläge_pausieren_in_Schritt_1(string result, string code)
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid, result);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal(code, d.V.PauseCode);
        Assert.Equal(1, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.True(fx.Notice!.Toast);
    }

    [Fact]
    public void Lauf_clear_input_vor_sent_pausiert_ohne_Toast()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        var fx = d.Report(cid, "input");
        Assert.Equal("input", d.V.PauseCode);
        Assert.Equal(1, d.V.PauseStep);
        Assert.False(fx.Notice!.Toast);
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
    }

    [Theory]
    [InlineData("failed-dialog")]
    [InlineData("failed-clear-echo")]
    [InlineData("menu-open")]
    [InlineData("sent")]
    public void Lauf_clear_nach_sent_gilt_nur_noch_input(string result)
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Report(cid, "sent");
        var fx = d.Report(cid, result);
        Assert.Empty(fx.Runs);
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        Assert.Equal(2, d.V.Step);
    }

    private static (SwitchDriver d, long pid) ToPrompt()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(300);
        d.I = WithSession(d.I, "s-neu", d.I.Now);
        return (d, d.Tick().Runs.Single().Id);
    }

    [Theory]
    [InlineData("failed-no-prompt-line", "failed-no-prompt-line", 3)]
    [InlineData("failed-prompt-echo", "failed-prompt-echo", 4)]
    [InlineData("failed-dialog", "failed-dialog", 3)]
    [InlineData("failed-keys", "failed-keys", 3)]
    [InlineData("failed-internal", "failed-internal", 3)]
    [InlineData("failed-clear-echo", "failed-internal", 3)]
    [InlineData("ok", "failed-internal", 3)]
    [InlineData("menu-open", "failed-internal", 3)]
    [InlineData("user-typing", "failed-internal", 3)]
    [InlineData("page-hidden", "failed-internal", 3)]
    [InlineData("unbekannt", "failed-internal", 3)]
    public void Lauf_prompt_Ergebnis_nach_Lauf_Art(string result, string code, int step)
    {
        var (d, pid) = ToPrompt();
        var fx = d.Report(pid, result);
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal(code, d.V.PauseCode);
        Assert.Equal(step, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
        Assert.True(fx.Notice!.Toast);
    }

    [Fact]
    public void Lauf_prompt_input_pausiert_ohne_Toast()
    {
        var (d, pid) = ToPrompt();
        var fx = d.Report(pid, "input");
        Assert.Equal("input", d.V.PauseCode);
        Assert.False(fx.Notice!.Toast);
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
    }

    [Fact]
    public void Wächter_prompt_25_s_ohne_Meldung()
    {
        var (d, pid) = ToPrompt();
        d.Advance(24_900);
        Assert.Empty(d.Tick().Runs);
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        d.Advance(100);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
        Assert.Equal("failed-internal", d.V.PauseCode);
        Assert.Equal(3, d.V.PauseStep);
        Assert.Equal(new SessionSwitchRun(pid, "stop", null, null), fx.Runs.Single());
    }

    [Fact]
    public void Prompt_in_den_Einstellungen_ändert_sich_vor_der_Bestätigung_weiter_Erfolg()
    {
        var (d, pid) = ToPrompt();
        d.Advance(200);
        d.Report(pid, "sent");
        d.Configure(Settings() with { Prompt = "etwas ganz anderes" });   // gilt der Text des gesendeten Laufs
        d.Advance(500);
        d.I = WithPrompt(d.I, "weiter", d.I.Now);
        var fx = d.Tick();
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(1, d.V.Count);
        Assert.Equal("switched", fx.Notice!.Kind);
    }

    [Fact]
    public void Eigener_Prompt_vor_der_Meldung_sent_zählt_beim_sent()
    {
        var (d, pid) = ToPrompt();
        d.Advance(200);
        d.I = WithPrompt(d.I, "weiter", d.I.Now);   // der Hook ist schneller als die Meldung der Seite
        Assert.Empty(d.Tick().Runs);
        Assert.Equal(SessionSwitchState.Switching, d.V.State);
        d.Advance(100);
        d.Report(pid, "sent");
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(1, d.V.Count);
    }

    [Fact]
    public void Fremder_Prompt_vor_dem_eigenen_Lauf_prompt_ist_Eingabe_des_Owners()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Advance(100);
        d.Report(cid, "sent");
        d.Advance(200);
        d.I = WithSession(d.I, "s-neu", d.I.Now);
        d.Advance(50);
        d.I = WithPrompt(d.I, "ich tippe schneller", d.I.Now);
        var fx = d.Tick();
        Assert.DoesNotContain(fx.Runs, r => r.Kind is "clear" or "prompt");
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.WaitingReport, d.V.State);
        Assert.Equal(0, d.V.Count);
    }

    [Fact]
    public void Nach_einem_Fehlschlag_kommt_nie_wieder_eine_Taste()
    {
        var (d, pid) = ToPrompt();
        d.Report(pid, "failed-prompt-echo");
        for (var n = 0; n < 120; n++)
        {
            d.Advance(1000);
            Assert.Empty(d.Tick().Runs);
        }
        Assert.Equal(SessionSwitchState.Paused, d.V.State);
    }

    [Fact]
    public void Jetzt_wechseln_bei_Automatik_aus_nach_Erfolg_sendet_nie_wieder_einen_Lauf()
    {
        var d = new SwitchDriver(Off);
        SwitchDriver.ManualSwitch(d, "s-2");
        for (var n = 0; n < 40; n++)
        {
            d.NextRound(1);
            Assert.Empty(d.Tick().Runs);
        }
        Assert.Equal(SessionSwitchState.Off, d.V.State);
    }

    [Fact]
    public void S1_fällt_während_switching_beendet_den_Lauf_ohne_Taste()
    {
        var d = new SwitchDriver();
        var cid = d.ToClear();
        d.Report(cid, "sent");
        d.I = d.I with { HooksOk = false };
        var fx = d.Tick();
        Assert.Equal(new SessionSwitchRun(cid, "stop", null, null), fx.Runs.Single());
        Assert.Equal(SessionSwitchState.Unavailable, d.V.State);
        d.I = d.I with { HooksOk = true };
        d.Advance(1000);
        Assert.DoesNotContain(d.Tick().Runs, r => r.Kind is "clear" or "prompt");
    }
}
