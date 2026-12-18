// UpdateHelperCloseResendTests.cs – der Helfer wiederholt beim Warten den Schließ-Befehl
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateHelperCloseResendTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static void WriteStatus(HelperRig rig, int pid, long hwnd, string kind = CockpitStatusKinds.Session)
    {
        var started = 1000L + pid;
        rig.Platform.Alive.Add(pid + "-" + started);
        Directory.CreateDirectory(rig.Args.CockpitsDir!);
        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(rig.Args.CockpitsDir!, new CockpitStatus(
            Kind: kind, Pid: pid, Started: started, Hwnd: hwnd, Cwd: null, ProjectDir: null, SessionId: null, Title: null,
            State: CockpitStates.Idle, WaitingFor: null, Since: null, Seen: null, Model: null, Effort: null, Context: null,
            Agents: null, Background: 0, Quota: null, EndHint: null, Updated: At)));
    }

    [Fact]
    public void Fenster_das_waehrend_des_Wartens_erscheint_bekommt_genau_einen_Befehl()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = 40;   // 20 s
        p.OnSleep = n => { if (n == 9) WriteStatus(rig, 321, 0x1234); };

        Assert.Equal(UpdateHelperExit.Done, rig.Run());

        var close = Assert.Single(p.Closes);
        Assert.Equal((0x1234L, 321, false), close);
        Assert.Contains(p.LogLines, l => l.Contains("Schließ-Befehl wiederholt: 1 Fenster, 0 fehlgeschlagen."));
        Assert.True(p.IndexOf("SendClose") < p.IndexOf("RunAndWait"));
    }

    [Fact]
    public void Zentrale_bekommt_CentralUpdateClose_Cockpit_UpdateClose()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = 8;
        WriteStatus(rig, 100, 0x10);
        WriteStatus(rig, 200, 0x20, CockpitStatusKinds.Central);

        rig.Run();

        Assert.Equal(2, p.Closes.Count);
        Assert.Contains((0x10L, 100, false), p.Closes);
        Assert.Contains((0x20L, 200, true), p.Closes);
    }

    [Fact]
    public void Kein_zweiter_Befehl_an_dasselbe_Fenster_ueber_mehrere_Takte()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = 100;   // 50 s, 25 Takte zu 2 s
        WriteStatus(rig, 100, 0x10);

        rig.Run();

        Assert.Single(p.Closes);
    }

    [Fact]
    public void Einträge_ohne_Fenster_bekommen_keinen_Befehl()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = 20;
        WriteStatus(rig, 100, 0);

        rig.Run();

        Assert.Empty(p.Closes);
        Assert.DoesNotContain(p.LogLines, l => l.Contains("Schließ-Befehl"));
    }

    [Fact]
    public void Fehlgeschlagener_Befehl_wird_gezaehlt_und_nicht_wiederholt()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = 20;
        p.CloseResult = false;
        WriteStatus(rig, 100, 0x10);

        rig.Run();

        Assert.Single(p.Closes);
        Assert.Contains(p.LogLines, l => l.Contains("Schließ-Befehl wiederholt: 0 Fenster, 1 fehlgeschlagen."));
    }

    [Fact]
    public void Ohne_wartendes_Fenster_keine_Befehle_und_Zeitgrenze_bleibt()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = int.MaxValue;

        Assert.Equal(UpdateHelperExit.Failed, rig.Run());

        Assert.Empty(p.Closes);
        Assert.Equal(240, p.Sleeps.Count(s => s == UpdateHelperRun.ClosePoll));
    }
}
