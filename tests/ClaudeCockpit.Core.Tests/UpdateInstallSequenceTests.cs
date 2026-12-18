// UpdateInstallSequenceTests.cs – Schrittfolge des Auslösers der Installation (UpdateInstallSequence.Run)
// Zweck: Reihenfolge der Schritte, Start nur aus ready oder waitingIdle, der Helfer
//        startet aus der Kopie (nie aus dem Programmordner), Fehlstart und Fehler beim Kopieren oder Schreiben der Liste schließen
//        nichts und setzen ready mit HelperNotStarted, der Eintrag des Helfers wird dreimal versucht und bricht nichts ab.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateInstallSequenceTests
{
    private static readonly UpdateVersion Installed = new(1, 5, 0);
    private static readonly UpdateVersion Offered = new(1, 5, 1);
    private static readonly DateTimeOffset At = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly UpdateProcessRef Self = new(4711, 1000);
    private static readonly UpdateProcessRef Helper = new(4712, 2000);
    private const string App = @"C:\Program Files\Claude Cockpit\ClaudeCockpit.exe";
    private static readonly Uri Page = new("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1");

    private static UpdateOfferInfo Offer() =>
        new(new UpdateManifest(Offered, UpdateManifest.ExpectedFileName(Offered), 1234, new string('a', 64)), "k1", "c2ln", "Neues", Page);

    private static UpdateInstallInput Input(string? data = null, byte[]? key = null, string? cockpits = null) =>
        new(UpdatePaths.Default(@"C:\Users\x\AppData\Local"), Installed, App, data, key, cockpits, [], Self, At);

    /// <summary>Alle Schritte als Aufzeichnung; der Zustand liegt im Speicher.</summary>
    private sealed class Rig
    {
        public UpdateState State = new(UpdatePhase.Ready, Offer: Offer());
        public readonly List<string> Calls = [];
        public bool WriteRestoreOk = true;
        public Exception? CopyThrows, StartThrows;
        public int InstallerWritesFailing;   // so viele Schreibversuche für den Eintrag des Helfers scheitern
        public string? CopiedFrom, CopiedTo, StartedExe;
        public IReadOnlyList<string> StartedArgs = [];
        public (int, int) CloseResult = (2, 0);

        public UpdateInstallActions Actions => new(
            change =>
            {
                var next = change(State);
                if (next.Installer == Helper && InstallerWritesFailing > 0)
                {
                    InstallerWritesFailing--;
                    Calls.Add("state-fail");
                    return null;
                }
                Calls.Add($"state:{next.Phase}");
                State = next;
                return State;
            },
            () => { Calls.Add("living"); return []; },
            _ => { Calls.Add("restore"); return WriteRestoreOk; },
            () => Calls.Add("restore-delete"),
            (from, to) =>
            {
                Calls.Add("copy");
                CopiedFrom = from;
                CopiedTo = to;
                if (CopyThrows is not null) throw CopyThrows;
            },
            (exe, args) =>
            {
                Calls.Add("start");
                StartedExe = exe;
                StartedArgs = args;
                if (StartThrows is not null) throw StartThrows;
                return Helper;
            },
            ok => Calls.Add($"notify:{ok}"),
            () => { Calls.Add("close"); return CloseResult; },
            () => Calls.Add("close-self"),
            text => Calls.Add("log"));
    }

    [Fact]
    public void Reihenfolge_der_Schritte_bei_Erfolg()
    {
        var rig = new Rig();
        Assert.True(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.Equal(["state:Installing", "living", "restore", "copy", "start", "state:Installing", "notify:True", "close", "log", "close-self"],
            rig.Calls);
        Assert.Equal(UpdatePhase.Installing, rig.State.Phase);
        Assert.Equal(Helper, rig.State.Installer);   // der Helfer, nicht der Auslöser
    }

    [Theory]
    [InlineData(UpdatePhase.Ready)]
    [InlineData(UpdatePhase.WaitingIdle)]
    public void Startet_aus_ready_und_waitingIdle(UpdatePhase phase)
    {
        var rig = new Rig { State = new UpdateState(phase, Offer: Offer()) };
        Assert.True(UpdateInstallSequence.Run(Input(), rig.Actions));
    }

    [Theory]
    [InlineData(UpdatePhase.None)]
    [InlineData(UpdatePhase.Downloading)]
    [InlineData(UpdatePhase.Untrusted)]
    [InlineData(UpdatePhase.Installing)]
    public void Andere_Phasen_tun_nichts(UpdatePhase phase)
    {
        var rig = new Rig { State = new UpdateState(phase, Offer: Offer(), Installer: phase == UpdatePhase.Installing ? Self : null) };
        var before = rig.State;
        Assert.False(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.Equal(before, rig.State);
        Assert.DoesNotContain(rig.Calls, c => c is "restore" or "copy" or "start" or "close" or "close-self" or "notify:True");
    }

    [Fact]
    public void Ohne_Angebot_tut_nichts()
    {
        var rig = new Rig { State = new UpdateState(UpdatePhase.Ready) };
        Assert.False(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.DoesNotContain("start", rig.Calls);
    }

    [Fact]
    public void Zustand_nicht_geschrieben_tut_nichts()
    {
        var rig = new Rig();
        var actions = rig.Actions with { ChangeState = _ => null };
        Assert.False(UpdateInstallSequence.Run(Input(), actions));
        Assert.DoesNotContain("start", rig.Calls);
        Assert.DoesNotContain("close-self", rig.Calls);
    }

    [Fact]
    public void Helfer_startet_aus_der_Kopie_nie_aus_dem_Programmordner()
    {
        var rig = new Rig();
        var input = Input();
        Assert.True(UpdateInstallSequence.Run(input, rig.Actions));
        var copy = input.Paths.HelperFile(Installed);
        Assert.Equal(@"C:\Program Files\Claude Cockpit\cockpit-update.exe", rig.CopiedFrom);
        Assert.Equal(copy, rig.CopiedTo);
        Assert.Equal(copy, rig.StartedExe);
        Assert.NotEqual(rig.CopiedFrom, rig.StartedExe);
        Assert.StartsWith(input.Paths.HelperFolder, rig.StartedExe, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Argumente_des_Helfers_ohne_Pruefoptionen()
    {
        var rig = new Rig();
        var input = Input();
        UpdateInstallSequence.Run(input, rig.Actions);
        Assert.Equal(["--setup", input.Paths.SetupFile(Offered), "--version", "1.5.1", "--app", App], rig.StartedArgs);
    }

    [Fact]
    public void Argumente_des_Helfers_mit_Pruefoptionen()
    {
        var rig = new Rig();
        var key = new byte[] { 1, 2, 3 };
        UpdateInstallSequence.Run(Input(@"C:\T\upd", key, @"C:\T\cockpits"), rig.Actions);
        Assert.Equal(["--setup", UpdatePaths.Default(@"C:\Users\x\AppData\Local").SetupFile(Offered), "--version", "1.5.1", "--app", App,
            "--data", @"C:\T\upd", "--key", Convert.ToBase64String(key), "--cockpits", @"C:\T\cockpits"], rig.StartedArgs);
    }

    [Fact]
    public void Schluessel_ohne_Data_geht_nie_mit()
    {
        var rig = new Rig();
        UpdateInstallSequence.Run(Input(null, [1, 2, 3], null), rig.Actions);
        Assert.DoesNotContain("--key", rig.StartedArgs);
    }

    [Fact]
    public void Fehlstart_schliesst_nichts_und_setzt_ready_mit_HelperNotStarted()
    {
        var rig = new Rig { StartThrows = new IOException("x") };
        Assert.False(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.Null(rig.State.Installer);
        var last = Assert.IsType<UpdateInstallResult>(rig.State.LastInstall);
        Assert.Equal(UpdateInstallOutcome.Failed, last.Outcome);
        Assert.Equal(UpdateInstallReason.HelperNotStarted, last.Reason);
        Assert.Equal(Offered, last.Version);
        Assert.Equal(Self, last.ShowBy);   // der Auslöser lebt weiter und zeigt den Fehlschlag
        Assert.False(last.Shown);
        Assert.Contains("restore-delete", rig.Calls);
        Assert.Contains("notify:False", rig.Calls);
        Assert.DoesNotContain("close", rig.Calls);
        Assert.DoesNotContain("close-self", rig.Calls);
        Assert.DoesNotContain("notify:True", rig.Calls);
    }

    [Fact]
    public void Fehler_beim_Kopieren_startet_nichts_und_rollt_zurueck()
    {
        var rig = new Rig { CopyThrows = new UnauthorizedAccessException() };
        Assert.False(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.DoesNotContain("start", rig.Calls);
        Assert.DoesNotContain("close-self", rig.Calls);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.Equal(UpdateInstallReason.HelperNotStarted, rig.State.LastInstall!.Reason);
    }

    [Fact]
    public void Liste_nicht_geschrieben_startet_nichts_und_rollt_zurueck()
    {
        var rig = new Rig { WriteRestoreOk = false };
        Assert.False(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.DoesNotContain("copy", rig.Calls);
        Assert.DoesNotContain("start", rig.Calls);
        Assert.DoesNotContain("close-self", rig.Calls);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
    }

    [Fact]
    public void Eintrag_des_Helfers_wird_dreimal_versucht_und_bricht_nichts_ab()
    {
        var rig = new Rig { InstallerWritesFailing = 3 };
        Assert.True(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.Equal(3, rig.Calls.Count(c => c == "state-fail"));
        Assert.Contains("notify:True", rig.Calls);
        Assert.Contains("close", rig.Calls);
        Assert.Contains("close-self", rig.Calls);
        Assert.Equal(Self, rig.State.Installer);   // unverändert: der Auslöser, bis Normalize ihn als tot erkennt
    }

    [Fact]
    public void Eintrag_des_Helfers_gelingt_beim_zweiten_Versuch()
    {
        var rig = new Rig { InstallerWritesFailing = 1 };
        Assert.True(UpdateInstallSequence.Run(Input(), rig.Actions));
        Assert.Equal(1, rig.Calls.Count(c => c == "state-fail"));
        Assert.Equal(Helper, rig.State.Installer);
    }

    [Fact]
    public void Liste_der_Fenster_geht_in_den_Plan()
    {
        var rig = new Rig();
        UpdateRestoreFile? written = null;
        var status = new CockpitStatus(CockpitStatusKinds.Session, 100, 5, 1, @"C:\Work\A", null, "0b9c1f0e-6f5c-4e0a-9c33-1b0a0b9c1f0e", null,
            CockpitStates.Idle, null, null, null, null, null, null, null, 0, null, null, At);
        var actions = rig.Actions with { Living = () => [status], WriteRestore = file => { written = file; return true; } };
        Assert.True(UpdateInstallSequence.Run(Input(), actions));
        var entry = Assert.Single(written!.Entries);
        Assert.Equal(UpdateReopen.KeyOf(100, 5), entry.Key);
    }
}
