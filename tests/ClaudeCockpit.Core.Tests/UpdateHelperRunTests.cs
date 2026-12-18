// UpdateHelperRunTests.cs – Tests für UpdateHelperRun (Ablauf des Hilfsprogramms) mit einer Fake-Plattform
// Zweck: Die Fake-Plattform schreibt jeden Aufruf in Reihenfolge mit; state.json und
//        restore.json liegen unter einem Temp-Ordner (UpdatePaths.ForTestData), Signaturen mit einem Testschlüssel.
// Stand: 2026-12-17
using System.Security.Cryptography;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

internal sealed class FakeHelperPlatform : IUpdateHelperPlatform
{
    private sealed class Held(FakeHelperPlatform owner) : IDisposable
    {
        public void Dispose() => owner.Calls.Add("Release Updating");
    }

    private sealed class Tracked(byte[] data, FakeHelperPlatform owner) : MemoryStream(data, false)
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing) owner.Calls.Add("StreamClosed");
            base.Dispose(disposing);
        }
    }

    private int _nextPid = 9000;

    public List<string> Calls { get; } = [];
    public List<(string Exe, IReadOnlyList<string> Args, string Dir, UpdateProcessRef Ref)> Starts { get; } = [];
    public List<(string Text, bool IsError)> Messages { get; } = [];
    public List<string> LogLines { get; } = [];
    public List<TimeSpan> Sleeps { get; } = [];

    public string LocalAppData { get; set; } = @"C:\fake\local";
    public string LogsFolder { get; set; } = @"C:\fake\local\ClaudeCockpit\logs";
    public UpdateProcessRef Self { get; set; } = new(7777, 1_700_000_000_000);
    public DateTimeOffset Now { get; set; } = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    public bool UpdatingHeld { get; set; }
    public int RunningChecks { get; set; }                 // so oft meldet MutexExists true
    public string? SetupPath { get; set; }
    public byte[]? SetupBytes { get; set; }
    public UpdateVersion? InstalledVersion { get; set; } = new(1, 6, 0);
    public Queue<int?> SetupResults { get; } = new();
    public Func<int, int?>? OnRunAndWait { get; set; }     // Nummer des Aufrufs (1-basiert) → Exit-Code
    public Action? OnSetupRun { get; set; }
    public Action<int>? OnStart { get; set; }              // Nummer des Starts (1-basiert)
    public Action<int>? OnSleep { get; set; }              // Nummer des Schlafs (1-basiert)
    public HashSet<string> Alive { get; } = [];            // Schlüssel ‹pid›-‹startedMs›
    public int StatusChecksUntilPresent { get; set; }
    public Exception? ThrowOnOpen { get; set; }
    public bool StartReturnsNull { get; set; }
    public int SetupRuns { get; private set; }

    public IDisposable? TryHoldMutex(string name)
    {
        Calls.Add("TryHoldMutex");
        return UpdatingHeld ? null : new Held(this);
    }

    public bool MutexExists(string name)
    {
        Assert.Equal(UpdateHelperRun.RunningMutexName, name);
        Calls.Add("MutexExists");
        if (RunningChecks <= 0) return false;
        RunningChecks--;
        return true;
    }

    public Stream? OpenShared(string path)
    {
        Calls.Add("OpenShared");
        if (ThrowOnOpen is not null) throw ThrowOnOpen;
        if (SetupPath is null || !string.Equals(path, SetupPath, StringComparison.OrdinalIgnoreCase) || SetupBytes is null) return null;
        return new Tracked(SetupBytes, this);
    }

    public int? RunAndWait(string exe, IReadOnlyList<string> args, TimeSpan timeout)
    {
        SetupRuns++;
        Calls.Add("RunAndWait " + timeout.TotalMinutes + "min " + string.Join(" ", args));
        SetupArgs.Add(args);
        OnSetupRun?.Invoke();
        if (OnRunAndWait is not null) return OnRunAndWait(SetupRuns);
        return SetupResults.Count > 0 ? SetupResults.Dequeue() : 0;
    }

    public List<IReadOnlyList<string>> SetupArgs { get; } = [];

    public UpdateProcessRef? Start(string exe, IReadOnlyList<string> args, string workingDirectory)
    {
        Calls.Add("Start");
        OnStart?.Invoke(Starts.Count + 1);
        if (StartReturnsNull) return null;
        var r = new UpdateProcessRef(_nextPid++, 1_700_000_100_000 + Starts.Count);
        Starts.Add((exe, args, workingDirectory, r));
        return r;
    }

    public UpdateVersion? FileVersion(string path)
    {
        Calls.Add("FileVersion");
        return InstalledVersion;
    }

    public bool StatusFileExists(string cockpitsDir, int pid)
    {
        Calls.Add("StatusFileExists " + pid);
        if (StatusChecksUntilPresent <= 0) return true;
        StatusChecksUntilPresent--;
        return false;
    }

    public bool IsAlive(int pid, long startedMs) => Alive.Contains(pid + "-" + startedMs);

    public List<(long Hwnd, int Pid, bool Central)> Closes { get; } = [];
    public bool CloseResult { get; set; } = true;

    public bool SendClose(long hwnd, int pid, bool central)
    {
        Calls.Add("SendClose " + pid);
        Closes.Add((hwnd, pid, central));
        return CloseResult;
    }

    public void Sleep(TimeSpan span)
    {
        Calls.Add("Sleep " + span.TotalMilliseconds);
        Sleeps.Add(span);
        OnSleep?.Invoke(Sleeps.Count);
    }

    public void DeleteFile(string path)
    {
        Calls.Add("DeleteFile");
        try { File.Delete(path); } catch (IOException) { }
    }

    public void ShowMessage(string text, bool isError) => Messages.Add((text, isError));

    public void Log(string line) => LogLines.Add(line);

    public int IndexOf(string prefix, int from = 0)
    {
        for (var i = from; i < Calls.Count; i++)
            if (Calls[i].StartsWith(prefix, StringComparison.Ordinal)) return i;
        return -1;
    }
}

internal sealed class HelperRig : IDisposable
{
    public static readonly UpdateVersion V = new(1, 6, 1);
    public const string Guid1 = "0b9a3c1e-5d2f-4a7b-9c10-1234567890ab";

    private readonly TempDir _dir = new();
    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public HelperRig(bool badSignature = false, bool writeSetup = true)
    {
        Paths = UpdatePaths.ForTestData(_dir.Root);
        Directory.CreateDirectory(_dir.Root);
        Key = _ecdsa.ExportSubjectPublicKeyInfo();
        var updateKey = new UpdateKey("test", Key);
        var bytes = new byte[(int)UpdateRelease.MinAssetSize + 1000];
        new Random(5).NextBytes(bytes);
        var manifest = new UpdateManifest(V, UpdateManifest.ExpectedFileName(V), bytes.Length,
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var signed = badSignature ? manifest with { Size = manifest.Size + 1 } : manifest;
        var sig = Convert.ToBase64String(_ecdsa.SignData(signed.ToBytes(), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        Release = new Uri("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.6.1");
        Offer = new UpdateOfferInfo(manifest, updateKey.Id, sig, "x", Release);
        SetupFile = Paths.SetupFile(V);
        if (writeSetup) File.WriteAllBytes(SetupFile, bytes);
        Platform = new FakeHelperPlatform { SetupPath = SetupFile, SetupBytes = bytes, LocalAppData = Path.Combine(_dir.Root, "local") };
        Platform.LogsFolder = Path.Combine(_dir.Root, "logs");
        Platform.OnRunAndWait = _ => { Platform.InstalledVersion = V; return 0; };
        Args = new UpdateHelperArgs(SetupFile, V, @"C:\Programs\Claude Cockpit\ClaudeCockpit.exe", _dir.Root, Key, Path.Combine(_dir.Root, "cockpits"));
        WriteState(UpdatePhase.Installing);
    }

    public UpdatePaths Paths { get; }
    public byte[] Key { get; }
    public UpdateOfferInfo Offer { get; }
    public Uri Release { get; }
    public string SetupFile { get; }
    public FakeHelperPlatform Platform { get; }
    public UpdateHelperArgs Args { get; set; }

    public void WriteState(UpdatePhase phase)
    {
        Assert.True(UpdateStateStore.TryChange(Paths, _ => new UpdateState(phase, Offer: Offer,
            Installer: phase == UpdatePhase.Installing ? new UpdateProcessRef(5, 5) : null), out _));
    }

    public static UpdateRestoreEntry Session(int pid, string folder = "Alpha", string? sessionId = Guid1)
        => new($"{pid}-{1000 + pid}", UpdateRestoreKind.Session, @"C:\p\" + folder, sessionId);

    public static UpdateRestoreEntry Central(int pid) => new($"{pid}-{1000 + pid}", UpdateRestoreKind.Central, null);

    public void WriteRestore(params UpdateRestoreEntry[] entries)
        => Assert.True(UpdateRestoreStore.TryChange(Paths, _ => new UpdateRestoreFile(entries, [])));

    public void AppendRestore(UpdateRestoreEntry entry)
        => Assert.True(UpdateRestoreStore.TryChange(Paths, f => new UpdateRestoreFile([.. f?.Entries ?? [], entry], [])));

    public UpdateInstallResult? LastInstall => UpdateStateStore.Read(Paths).State.LastInstall;
    public UpdateState State => UpdateStateStore.Read(Paths).State;

    public UpdateHelperExit Run() => UpdateHelperRun.Run(Args, Platform);

    public void Dispose()
    {
        _ecdsa.Dispose();
        _dir.Dispose();
    }
}

public sealed class UpdateHelperRunTests
{
    private static readonly string NewDir = Path.GetTempPath().TrimEnd((char)92);

    private static readonly string[] SetupArgs =
        ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/NOCANCEL"];

    [Fact]
    public void Erfolg_Ablauf_in_Reihenfolge()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        rig.WriteRestore(HelperRig.Session(1), HelperRig.Session(2, "Beta"), HelperRig.Central(3));
        p.RunningChecks = 3;
        p.StatusChecksUntilPresent = 1;

        Assert.Equal(UpdateHelperExit.Done, rig.Run());

        // Mutex, Öffnen, Warten (3× true, dann false), Setup, Dateiversion
        var mutex = p.IndexOf("TryHoldMutex");
        var open = p.IndexOf("OpenShared");
        var firstWait = p.IndexOf("MutexExists");
        var setup = p.IndexOf("RunAndWait");
        var version = p.IndexOf("FileVersion", setup);
        Assert.True(mutex < open && open < firstWait && firstWait < setup && setup < version, string.Join("|", p.Calls));
        Assert.Equal(4, p.Calls.Count(c => c == "MutexExists"));
        Assert.Equal(3, p.Calls.Take(setup).Count(c => c == "Sleep 500"));

        // Setup-Aufruf wörtlich
        var logArg = "/LOG=" + Path.Combine(p.LogsFolder, "setup-1.6.1.log");
        Assert.Equal([.. SetupArgs, logArg], p.SetupArgs.Single());
        Assert.Contains("RunAndWait 10min", p.Calls[setup], StringComparison.Ordinal);

        // Updating frei vor dem ersten Start; Strom zu und Setup gelöscht
        var released = p.IndexOf("Release Updating");
        var firstStart = p.IndexOf("Start");
        Assert.True(version < released && released < firstStart, string.Join("|", p.Calls));
        Assert.True(p.IndexOf("StreamClosed") > setup);
        Assert.False(File.Exists(rig.SetupFile));

        // drei Starts: 2 s Abstand, Zentrale zuletzt nach den Statusdateien
        Assert.Equal(3, p.Starts.Count);
        Assert.Equal(2, p.Sleeps.Count(s => s == UpdateHelperRun.StartGap));
        Assert.Equal(@"C:\Programs\Claude Cockpit\ClaudeCockpit.exe", p.Starts[0].Exe);
        Assert.Contains("--resume", p.Starts[0].Args);
        Assert.DoesNotContain("--resume", p.Starts[2].Args);
        var central = p.Calls.LastIndexOf("Start");
        var status = p.Calls.FindLastIndex(c => c.StartsWith("StatusFileExists", StringComparison.Ordinal));
        Assert.True(status < central);
        Assert.Contains("StatusFileExists " + p.Starts[0].Ref.Pid, p.Calls);
        Assert.Contains("StatusFileExists " + p.Starts[1].Ref.Pid, p.Calls);

        // Zustand
        Assert.Equal(UpdatePhase.None, rig.State.Phase);
        Assert.Null(rig.State.Offer);
        Assert.Null(rig.State.Installer);
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallOutcome.Succeeded, li.Outcome);
        Assert.Equal(UpdateInstallReason.None, li.Reason);
        Assert.Equal(0, li.ExitCode);
        Assert.Equal(HelperRig.V, li.Version);
        Assert.Equal(rig.Release, li.ReleasePage);
        Assert.Equal(p.Self, li.Helper);
        Assert.False(li.Reopening);
        Assert.Equal(p.Starts[2].Ref, li.ShowBy);   // Zentrale
        Assert.False(li.Shown);
        Assert.False(File.Exists(rig.Paths.RestoreFile));
        Assert.Empty(p.Messages);
    }

    [Fact]
    public void Zustand_nach_Schritt_8_hat_Reopening_true()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1));
        UpdateInstallResult? seen = null;
        rig.Platform.OnStart = _ => seen = rig.LastInstall;
        rig.Run();
        Assert.NotNull(seen);
        Assert.True(seen.Reopening);
        Assert.Null(seen.ShowBy);
        Assert.Equal(UpdatePhase.None, rig.State.Phase);
    }

    [Fact]
    public void Zweiter_Helfer_endet_sofort()
    {
        using var rig = new HelperRig();
        rig.Platform.UpdatingHeld = true;
        Assert.Equal(UpdateHelperExit.AlreadyRunning, rig.Run());
        Assert.Equal(["TryHoldMutex"], rig.Platform.Calls);
        Assert.NotEmpty(rig.Platform.LogLines);
    }

    [Fact]
    public void Falsche_Signatur_installiert_nicht_und_oeffnet_wieder()
    {
        using var rig = new HelperRig(badSignature: true);
        var p = rig.Platform;
        p.RunningChecks = 2;
        rig.WriteRestore(HelperRig.Session(1));

        Assert.Equal(UpdateHelperExit.Failed, rig.Run());

        Assert.Equal(0, p.SetupRuns);
        Assert.False(File.Exists(rig.SetupFile));
        Assert.Contains("DeleteFile", p.Calls);
        Assert.True(p.IndexOf("StreamClosed") < p.IndexOf("DeleteFile"));
        Assert.Equal(UpdatePhase.Untrusted, rig.State.Phase);
        Assert.Equal(HelperRig.V, rig.State.Untrusted!.Version);
        Assert.Equal(UpdateOfferReason.BadSignature, rig.State.Untrusted.Reason);
        Assert.Null(rig.State.Installer);
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallOutcome.Failed, li.Outcome);
        Assert.Equal(UpdateInstallReason.SignatureInvalid, li.Reason);
        // vor dem ersten Start wurde auf das Ende von Running gewartet
        Assert.True(p.IndexOf("MutexExists") >= 0 && p.IndexOf("MutexExists") < p.IndexOf("Start"));
        Assert.Equal(3, p.Calls.Count(c => c == "MutexExists"));
        Assert.Single(p.Starts);
        Assert.Equal(p.Starts[0].Ref, li.ShowBy);
    }

    [Fact]
    public void Falsche_Groesse_ist_nicht_vertrauenswuerdig_mit_Digest_Grund()
    {
        using var rig = new HelperRig();
        File.WriteAllBytes(rig.SetupFile, [1]);
        rig.Platform.SetupBytes = [1, 2, 3];
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(UpdateOfferReason.DigestMismatch, rig.State.Untrusted!.Reason);
        Assert.Equal(0, rig.Platform.SetupRuns);
    }

    [Fact]
    public void Nicht_neuere_Version_installiert_nicht()
    {
        using var rig = new HelperRig();
        rig.Platform.InstalledVersion = HelperRig.V;
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(0, rig.Platform.SetupRuns);
        Assert.Equal(UpdateInstallReason.SignatureInvalid, rig.LastInstall!.Reason);
        Assert.Equal(UpdateOfferReason.NotNewer, rig.State.Untrusted!.Reason);
    }

    [Fact]
    public void Fehlendes_Setup_bleibt_ready()
    {
        using var rig = new HelperRig();
        rig.Platform.SetupBytes = null;
        rig.WriteRestore(HelperRig.Session(1));
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(UpdateInstallReason.SetupMissing, rig.LastInstall!.Reason);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.NotNull(rig.State.Offer);
        Assert.Null(rig.State.Untrusted);
        Assert.Single(rig.Platform.Starts);
    }

    [Fact]
    public void Zustand_nicht_installing_ist_SetupMissing()
    {
        using var rig = new HelperRig();
        rig.WriteState(UpdatePhase.Ready);
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(0, rig.Platform.SetupRuns);
        Assert.Equal(UpdateInstallReason.SetupMissing, rig.LastInstall!.Reason);
    }

    [Fact]
    public void Fenster_schliesst_nicht_Abbruch_nach_120_s_mit_Ordner()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.RunningChecks = int.MaxValue;
        // Das hängende Fenster (Schlüssel lebt) und eines, das geschlossen ist
        rig.WriteRestore(HelperRig.Session(1, "Hängt"), HelperRig.Session(2, "Beta"));
        p.Alive.Add("1-1001");

        Assert.Equal(UpdateHelperExit.Failed, rig.Run());

        Assert.Equal(0, p.SetupRuns);
        Assert.Equal(240, p.Sleeps.Count(s => s == UpdateHelperRun.ClosePoll));
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallReason.WindowsDidNotClose, li.Reason);
        Assert.Equal("Hängt", li.Detail);
        Assert.Equal(UpdateInstallOutcome.Failed, li.Outcome);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.NotNull(rig.State.Offer);
        // das lebende Fenster wird nicht gestartet, das andere schon
        Assert.Single(p.Starts);
        Assert.Contains(p.LogLines, l => l.Contains("läuft noch", StringComparison.Ordinal));
        Assert.True(File.Exists(rig.SetupFile));   // nichts installiert, Setup bleibt für einen neuen Versuch
    }

    [Fact]
    public void Zeitgrenze_bei_der_Zentrale_hat_keinen_Ordner()
    {
        using var rig = new HelperRig();
        rig.Platform.RunningChecks = int.MaxValue;
        rig.WriteRestore(HelperRig.Central(1));
        rig.Platform.Alive.Add("1-1001");
        rig.Run();
        Assert.Equal(UpdateInstallReason.WindowsDidNotClose, rig.LastInstall!.Reason);
        Assert.Null(rig.LastInstall.Detail);
    }

    [Fact]
    public void Exit_1_einmal_erneut_dann_Erfolg()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.OnRunAndWait = n => { if (n == 1) return 1; p.InstalledVersion = HelperRig.V; return 0; };
        Assert.Equal(UpdateHelperExit.Done, rig.Run());
        Assert.Equal(2, p.SetupRuns);
        // vor dem zweiten Setup wurde wieder gewartet (je einmal vor jedem Setup)
        Assert.Equal(2, p.Calls.Count(c => c == "MutexExists"));
        Assert.True(p.IndexOf("MutexExists", p.IndexOf("RunAndWait")) > 0);
        Assert.Equal(UpdateInstallOutcome.Succeeded, rig.LastInstall!.Outcome);
    }

    [Fact]
    public void Exit_5_zweimal_SetupBlocked()
    {
        using var rig = new HelperRig();
        rig.Platform.OnRunAndWait = _ => 5;
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(2, rig.Platform.SetupRuns);
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallReason.SetupBlocked, li.Reason);
        Assert.Equal(5, li.ExitCode);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.True(File.Exists(rig.SetupFile));
    }

    [Theory]
    [InlineData(0, UpdateInstallReason.None)]
    [InlineData(1, UpdateInstallReason.SetupBlocked)]
    [InlineData(5, UpdateInstallReason.SetupBlocked)]
    [InlineData(2, UpdateInstallReason.SetupCanceled)]
    [InlineData(3, UpdateInstallReason.SetupFailed)]
    [InlineData(4, UpdateInstallReason.SetupFailed)]
    [InlineData(7, UpdateInstallReason.McpServerRunning)]
    [InlineData(8, UpdateInstallReason.RestartNeeded)]
    [InlineData(6, UpdateInstallReason.Unknown)]
    [InlineData(-1, UpdateInstallReason.Unknown)]
    [InlineData(99, UpdateInstallReason.Unknown)]
    public void ReasonFor_Tabelle(int exit, UpdateInstallReason expected)
        => Assert.Equal(expected, UpdateHelperRun.ReasonFor(exit));

    [Fact]
    public void Andere_Version_nach_Setup_OtherLocation()
    {
        using var rig = new HelperRig();
        rig.Platform.OnRunAndWait = _ => 0;   // Dateiversion bleibt 1.6.0
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallOutcome.Failed, li.Outcome);
        Assert.Equal(UpdateInstallReason.OtherLocation, li.Reason);
        Assert.Equal(0, li.ExitCode);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
    }

    [Fact]
    public void Setup_Zeitgrenze()
    {
        using var rig = new HelperRig();
        rig.Platform.OnRunAndWait = _ => null;
        rig.WriteRestore(HelperRig.Session(1));
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallReason.SetupTimeout, li.Reason);
        Assert.Null(li.ExitCode);
        Assert.Equal(1, rig.Platform.SetupRuns);
        Assert.Single(rig.Platform.Starts);
    }

    [Fact]
    public void Spaet_angehaengter_Start_wird_geoeffnet()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1));
        // während des Setups hängt ein startendes Cockpit seinen Eintrag an
        rig.Platform.OnSetupRun = () => rig.AppendRestore(new UpdateRestoreEntry("start-1", UpdateRestoreKind.Start, NewDir,
            StartArgs: ["--cockpit-cwd", NewDir]));
        Assert.Equal(UpdateHelperExit.Done, rig.Run());
        Assert.Equal(2, rig.Platform.Starts.Count);
        Assert.Equal(["--cockpit-cwd", NewDir], rig.Platform.Starts[1].Args);
        Assert.Equal(NewDir, rig.Platform.Starts[1].Dir);
    }

    [Fact]
    public void Eintrag_kommt_nach_Schritt_9_wird_geoeffnet()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1));
        // nach dem ersten Start (also nach dem Lesen in Schritt 9) kommt ein weiterer Eintrag
        rig.Platform.OnStart = n =>
        {
            if (n == 1) rig.AppendRestore(new UpdateRestoreEntry("start-2", UpdateRestoreKind.Start, NewDir,
                StartArgs: ["--cockpit-cwd", NewDir]));
        };
        Assert.Equal(UpdateHelperExit.Done, rig.Run());
        Assert.Equal(2, rig.Platform.Starts.Count);
        Assert.Equal(NewDir, rig.Platform.Starts[1].Dir);
        Assert.False(File.Exists(rig.Paths.RestoreFile));
        // der erste Eintrag wurde nicht zweimal geöffnet
        Assert.Single(rig.Platform.Starts, s => s.Args.Contains("--resume"));
    }

    [Fact]
    public void Ohne_Zentrale_zeigt_erstes_Cockpit()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1), HelperRig.Session(2, "Beta"));
        rig.Run();
        Assert.Equal(rig.Platform.Starts[0].Ref, rig.LastInstall!.ShowBy);
        Assert.False(rig.LastInstall.Shown);
        Assert.False(rig.LastInstall.Reopening);
    }

    [Fact]
    public void Kein_Fenster_gestartet_MessageBox_und_shown()
    {
        // Erfolg: Information
        using (var rig = new HelperRig())
        {
            Assert.Equal(UpdateHelperExit.Done, rig.Run());
            var m = Assert.Single(rig.Platform.Messages);
            Assert.False(m.IsError);
            Assert.Equal(UpdateTexts.Current.InstalledMessage("1.6.1"), m.Text);
            Assert.True(rig.LastInstall!.Shown);
            Assert.False(rig.LastInstall.Reopening);
            Assert.Null(rig.LastInstall.ShowBy);
        }
        // Fehlschlag: Fehler mit Grund und Protokollpfad
        using (var rig = new HelperRig())
        {
            rig.Platform.OnRunAndWait = _ => 2;
            Assert.Equal(UpdateHelperExit.Failed, rig.Run());
            var m = Assert.Single(rig.Platform.Messages);
            Assert.True(m.IsError);
            var log = Path.Combine(rig.Platform.LogsFolder, "cockpit-update-2026-12-17.log");
            Assert.Equal(UpdateTexts.Current.NothingStarted(UpdateTexts.Current.Reason(UpdateInstallReason.SetupCanceled, null), log), m.Text);
            Assert.True(rig.LastInstall!.Shown);
        }
        // Start schlägt fehl: gilt als kein Fenster
        using (var rig = new HelperRig())
        {
            rig.WriteRestore(HelperRig.Session(1));
            rig.Platform.StartReturnsNull = true;
            rig.Run();
            Assert.Single(rig.Platform.Messages);
            Assert.True(rig.LastInstall!.Shown);
        }
    }

    [Fact]
    public void Zentrale_wartet_hoechstens_20_s()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1), HelperRig.Central(2));
        rig.Platform.StatusChecksUntilPresent = int.MaxValue;
        Assert.Equal(UpdateHelperExit.Done, rig.Run());
        Assert.Equal(40, rig.Platform.Sleeps.Count(s => s == UpdateHelperRun.ClosePoll));
        Assert.Equal(2, rig.Platform.Starts.Count);
        Assert.Equal(rig.Platform.Starts[1].Ref, rig.LastInstall!.ShowBy);
    }

    [Fact]
    public void Beendete_Sitzung_wird_nicht_geoeffnet()
    {
        using var rig = new HelperRig();
        rig.WriteRestore(HelperRig.Session(1) with { Ended = true }, HelperRig.Session(2, "Beta"));
        rig.Run();
        Assert.Single(rig.Platform.Starts);
        Assert.Contains(rig.Platform.LogLines, l => l.Contains("öffnet nicht wieder", StringComparison.Ordinal));
    }

    [Fact]
    public void Ausnahme_vor_dem_Setup_oeffnet_trotzdem_wieder()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.ThrowOnOpen = new InvalidOperationException("kaputt");
        p.RunningChecks = 2;
        rig.WriteRestore(HelperRig.Session(1));
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.Equal(0, p.SetupRuns);
        Assert.Equal(UpdateInstallReason.Unknown, rig.LastInstall!.Reason);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        Assert.Equal(3, p.Calls.Count(c => c == "MutexExists"));
        Assert.True(p.IndexOf("MutexExists") < p.IndexOf("Start"));
        Assert.Single(p.Starts);
        Assert.DoesNotContain(p.LogLines, l => l.Contains("kaputt", StringComparison.Ordinal));   // nie Inhalte
    }

    [Fact]
    public void Unlesbare_Dateiversion_loescht_nicht()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        p.InstalledVersion = null;
        rig.WriteRestore(HelperRig.Session(1));
        Assert.Equal(UpdateHelperExit.Failed, rig.Run());
        Assert.True(File.Exists(rig.SetupFile));
        Assert.Equal(0, p.SetupRuns);
        Assert.DoesNotContain("DeleteFile", p.Calls);
        Assert.Equal(UpdatePhase.Ready, rig.State.Phase);
        var li = rig.LastInstall!;
        Assert.Equal(UpdateInstallOutcome.Failed, li.Outcome);
        Assert.Equal(UpdateInstallReason.Unknown, li.Reason);
        Assert.Single(p.Starts);
        Assert.Contains(p.LogLines, l => l.Contains("Dateiversion der App unlesbar", StringComparison.Ordinal));
    }

    [Fact]
    public void Ausnahme_in_Reopen_Schritt_11_und_Loeschen_laufen_trotzdem()
    {
        using var rig = new HelperRig();
        var p = rig.Platform;
        rig.WriteRestore(HelperRig.Session(1), HelperRig.Session(2, "Beta"));
        p.OnSleep = _ => throw new InvalidOperationException("kaputt");   // erster Schlaf: der 2-s-Abstand in Schritt 10
        Assert.Equal(UpdateHelperExit.Done, rig.Run());
        Assert.Single(p.Starts);
        var li = rig.LastInstall!;
        Assert.False(li.Reopening);
        Assert.Equal(p.Starts[0].Ref, li.ShowBy);
        Assert.False(li.Shown);
        Assert.False(File.Exists(rig.Paths.RestoreFile));
        Assert.DoesNotContain(p.LogLines, l => l.Contains("kaputt", StringComparison.Ordinal));
    }

    [Fact]
    public void Running_Name_gleich_CockpitMutex()
    {
        var source = File.ReadAllText(Path.Combine(Repository.Root(), "src/ClaudeCockpit.App/Platform/CockpitMutex.cs"));
        Assert.Contains($"public const string Name = \"{UpdateHelperRun.RunningMutexName}\";", source, StringComparison.Ordinal);
    }
}
