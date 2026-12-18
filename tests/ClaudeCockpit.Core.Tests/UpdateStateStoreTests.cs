// UpdateStateStoreTests.cs – Tests für UpdateStateStore (state.json: Serialize, Parse, Normalize, TryChange)
// Stand: 2026-12-17
using System.Text;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateStateStoreTests
{
    private static readonly UpdateVersion V161 = new(1, 6, 1);
    private static readonly string Hex64 = new('a', 64);
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static UpdateOfferInfo Offer(UpdateVersion? v = null)
    {
        var ver = v ?? V161;
        return new UpdateOfferInfo(new UpdateManifest(ver, UpdateManifest.ExpectedFileName(ver), 55_603_427, Hex64),
            "0123456789abcdef", "c2lnbmF0dXJl", "Auszug \"mit\" Sonderzeichen ä", new Uri("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.6.1"));
    }

    private static UpdateState Full() => new(UpdatePhase.Downloading,
        new UpdateCheckInfo(new DateTimeOffset(2026, 12, 17, 9, 12, 0, TimeSpan.Zero), UpdateCheckOutcome.HttpError, 403),
        Offer(), new UpdateUntrusted(V161, UpdateOfferReason.BadSignature), new UpdateDownloader(1234, 1734420000000),
        new UpdateFailures(V161, 1), V161);

    private static string OfferJson(string file = "ClaudeCockpit-Setup-1.6.1.exe", string size = "55603427", string sha = null!)
        => $"{{\"version\":\"1.6.1\",\"file\":\"{file}\",\"size\":{size},\"sha256\":\"{sha ?? Hex64}\",\"keyId\":\"0123456789abcdef\",\"signature\":\"c2ln\",\"excerpt\":\"x\"}}";

    [Fact]
    public void Rundreise_aller_Felder()
    {
        var s = Full();
        var json = UpdateStateStore.Serialize(s);
        Assert.Contains("\"schema\":1", json);
        var r = UpdateStateStore.Parse(json);
        Assert.False(r.ReadOnly);
        Assert.Equal(s, r.State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"schema\":\"1\"}")]
    [InlineData("{\"schema\":0}")]
    [InlineData("{\"schema\":1,\"phase\":7}")]
    public void Kaputte_Dateien(string json)
    {
        var r = UpdateStateStore.Parse(json);
        Assert.False(r.ReadOnly);
        Assert.Equal(UpdateState.Empty, r.State);
    }

    [Fact]
    public void Bom_wird_ueberlesen()
    {
        var r = UpdateStateStore.Parse("\uFEFF{\"schema\":1,\"phase\":\"none\"}");
        Assert.Equal(UpdatePhase.None, r.State.Phase);
        Assert.False(r.ReadOnly);
    }

    [Fact]
    public void Hoehere_Fassung_nur_lesen()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        var json = $"{{\"schema\":2,\"phase\":\"ready\",\"offer\":{OfferJson()}}}";
        Directory.CreateDirectory(dir.Root);
        File.WriteAllText(paths.StateFile, json);
        var before = File.ReadAllBytes(paths.StateFile);
        var r = UpdateStateStore.Read(paths);
        Assert.True(r.ReadOnly);
        Assert.Equal(UpdatePhase.Ready, r.State.Phase);
        Assert.Equal(V161, r.State.Offer!.Manifest.Version);
        Assert.False(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out _));
        Assert.Equal(before, File.ReadAllBytes(paths.StateFile));
    }

    [Theory]
    [InlineData("ClaudeCockpit-Setup-1.6.2.exe", "55603427", null)]
    [InlineData("ClaudeCockpit-Setup-1.6.1.exe", "10", null)]
    [InlineData("ClaudeCockpit-Setup-1.6.1.exe", "55603427", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Ungueltiges_offer_faellt_weg(string file, string size, string? sha)
    {
        var json = $"{{\"schema\":1,\"phase\":\"ready\",\"lastCheck\":{{\"at\":\"2026-12-17T09:12:00.0000000+00:00\",\"outcome\":\"current\"}},\"offer\":{OfferJson(file, size, sha!)}}}";
        var r = UpdateStateStore.Parse(json);
        Assert.Null(r.State.Offer);
        Assert.Equal(UpdatePhase.None, r.State.Phase);
        Assert.NotNull(r.State.LastCheck);
    }

    private static UpdateState Norm(UpdateState s, UpdateVersion installed, bool alive = true, bool exists = true)
        => UpdateStateStore.Normalize(s, installed, (_, _) => alive, _ => exists, UpdatePaths.Default(@"C:\x"), Now);

    [Fact]
    public void Normalize_Offer_nicht_neuer_wird_None()
    {
        var s = Full() with { Phase = UpdatePhase.Ready };
        var n = Norm(s, V161);
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Offer);
        Assert.Null(n.Downloader);
        Assert.NotNull(n.LastCheck);
        Assert.Equal(V161, n.NotifiedVersion);
    }

    [Fact]
    public void Normalize_Untrusted_nicht_neuer()
    {
        var s = new UpdateState(UpdatePhase.Untrusted, Untrusted: new UpdateUntrusted(V161, UpdateOfferReason.BadSignature));
        var n = Norm(s, new UpdateVersion(1, 7, 0));
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Untrusted);
    }

    [Fact]
    public void Normalize_Ready_ohne_Datei()
    {
        var s = new UpdateState(UpdatePhase.Ready, Offer: Offer());
        var n = Norm(s, new UpdateVersion(1, 5, 0), exists: false);
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Offer);
    }

    [Fact]
    public void Downloading_mit_totem_Lader_wird_None()
    {
        var s = new UpdateState(UpdatePhase.Downloading, Offer: Offer(), Downloader: new UpdateDownloader(1, 2));
        var n = Norm(s, new UpdateVersion(1, 5, 0), alive: false);
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Offer);
        Assert.Null(n.Downloader);
    }

    [Fact]
    public void Downloading_mit_lebendem_Lader_bleibt()
    {
        var s = new UpdateState(UpdatePhase.Downloading, Offer: Offer(), Downloader: new UpdateDownloader(1, 2));
        Assert.Equal(s, Norm(s, new UpdateVersion(1, 5, 0)));
    }

    [Fact]
    public void Normalize_Failures_nicht_neuer()
    {
        var s = new UpdateState(UpdatePhase.None, Failures: new UpdateFailures(V161, 2));
        Assert.Null(Norm(s, V161).Failures);
        Assert.NotNull(Norm(s, new UpdateVersion(1, 6, 0)).Failures);
    }

    [Fact]
    public void Ready_mit_hoeherer_Version_bleibt()
    {
        var s = new UpdateState(UpdatePhase.Ready, Offer: Offer());
        Assert.Equal(s, Norm(s, new UpdateVersion(1, 5, 0)));
    }

    private static UpdateInstallResult Result() => new(V161, UpdateInstallOutcome.Failed, UpdateInstallReason.WindowsDidNotClose,
        null, new DateTimeOffset(2026, 12, 17, 9, 12, 0, TimeSpan.Zero), "Mein Ordner", new Uri("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.6.1"),
        true, new UpdateProcessRef(4800, 1766000001000), new UpdateProcessRef(4900, 1766000030000), true);

    [Fact]
    public void Neue_Felder_rundum()
    {
        var s = new UpdateState(UpdatePhase.Installing, Offer: Offer(), Installer: new UpdateProcessRef(4711, 1766000000000),
            LastInstall: Result());
        var json = UpdateStateStore.Serialize(s);
        Assert.Contains("\"phase\":\"installing\"", json);
        Assert.Contains("\"installer\":{\"pid\":4711,\"startedMs\":1766000000000}", json);
        Assert.Contains("\"reason\":\"windowsDidNotClose\"", json);
        Assert.Contains("\"exitCode\":null", json);
        Assert.Equal(s, UpdateStateStore.Parse(json).State);
        var waiting = s with { Phase = UpdatePhase.WaitingIdle, Installer = null, LastInstall = Result() with { ExitCode = 5, Detail = null, ReleasePage = null } };
        Assert.Equal(waiting, UpdateStateStore.Parse(UpdateStateStore.Serialize(waiting)).State);
    }

    [Fact]
    public void WaitingIdle_ohne_Angebot_wird_none()
    {
        Assert.Equal(UpdatePhase.None, UpdateStateStore.Parse("{\"schema\":1,\"phase\":\"waitingIdle\"}").State.Phase);
        Assert.Equal(UpdatePhase.None, UpdateStateStore.Parse("{\"schema\":1,\"phase\":\"installing\",\"installer\":{\"pid\":1,\"startedMs\":2}}").State.Phase);
    }

    [Fact]
    public void Installing_ohne_installer_wird_ready()
    {
        var json = $"{{\"schema\":1,\"phase\":\"installing\",\"offer\":{OfferJson()}}}";
        Assert.Equal(UpdatePhase.Ready, UpdateStateStore.Parse(json).State.Phase);
    }

    [Fact]
    public void Normalize_installing_mit_totem_Prozess_wird_ready_mit_HelperGone()
    {
        var s = new UpdateState(UpdatePhase.Installing, Offer: Offer(), Installer: new UpdateProcessRef(1, 2), LastInstall: Result());
        var n = Norm(s, new UpdateVersion(1, 5, 0), alive: false);
        Assert.Equal(UpdatePhase.Ready, n.Phase);
        Assert.Null(n.Installer);
        Assert.Equal(new UpdateInstallResult(V161, UpdateInstallOutcome.Failed, UpdateInstallReason.HelperGone, null, Now,
            ReleasePage: Offer().ReleasePage), n.LastInstall);
    }

    [Fact]
    public void Normalize_installing_mit_lebendem_Prozess_bleibt()
    {
        var s = new UpdateState(UpdatePhase.Installing, Offer: Offer(), Installer: new UpdateProcessRef(1, 2), LastInstall: Result());
        Assert.Equal(s, Norm(s, new UpdateVersion(1, 5, 0)));
    }

    [Fact]
    public void Normalize_waitingIdle_ohne_Setup_wird_none()
    {
        var s = new UpdateState(UpdatePhase.WaitingIdle, Offer: Offer(), LastInstall: Result());
        var n = Norm(s, new UpdateVersion(1, 5, 0), exists: false);
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Offer);
        Assert.NotNull(n.LastInstall);
        Assert.Equal(s, Norm(s, new UpdateVersion(1, 5, 0)));
    }

    [Fact]
    public void Normalize_Angebot_installiert_beendet_installing()
    {
        var s = new UpdateState(UpdatePhase.Installing, Offer: Offer(), Installer: new UpdateProcessRef(1, 2), LastInstall: Result());
        var n = Norm(s, V161);
        Assert.Equal(UpdatePhase.None, n.Phase);
        Assert.Null(n.Offer);
        Assert.Null(n.Installer);
        Assert.Equal(Result(), n.LastInstall);
        Assert.Equal(UpdatePhase.None, Norm(s with { Phase = UpdatePhase.WaitingIdle, Installer = null }, V161).Phase);
    }

    [Fact]
    public void TryChange_schreibt_atomar_und_haelt_Mutex()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(Path.Combine(dir.Root, "neu"));   // Ordner fehlt, wird angelegt
        using var held = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var m = new Mutex(false, paths.StateMutexName);
            m.WaitOne();
            held.Set();
            Thread.Sleep(3000);
            m.ReleaseMutex();
        });
        holder.Start();
        held.Wait();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out _));
        Assert.InRange(sw.ElapsedMilliseconds, 1800, 2900);
        Assert.False(File.Exists(paths.StateFile));
        holder.Join();

        Assert.True(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out var result));
        Assert.Equal(V161, result.NotifiedVersion);
        Assert.Equal(V161, UpdateStateStore.Read(paths).State.NotifiedVersion);

        var time = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(paths.StateFile, time);
        Assert.True(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out _));
        Assert.Equal(time, File.GetLastWriteTimeUtc(paths.StateFile));
    }

    [Fact]
    public void Read_ohne_Datei_ist_Empty()
    {
        using var dir = new TempDir();
        var r = UpdateStateStore.Read(UpdatePaths.ForTestData(dir.Root));
        Assert.Equal(UpdateState.Empty, r.State);
        Assert.False(r.ReadOnly);
    }

    [Fact]
    public void Zu_grosse_Datei_wird_nicht_ueberschrieben()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        File.WriteAllText(paths.StateFile, "{\"schema\":2,\"pad\":\"" + new string('x', 70_000) + "\"}");
        var before = File.ReadAllBytes(paths.StateFile);
        var r = UpdateStateStore.Read(paths);
        Assert.True(r.ReadOnly);
        Assert.Equal(UpdateState.Empty, r.State);
        Assert.False(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out _));
        Assert.Equal(before, File.ReadAllBytes(paths.StateFile));
    }

    [Fact]
    public void Gesperrte_Datei_ist_ReadOnly()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        File.WriteAllText(paths.StateFile, "{\"schema\":1,\"phase\":\"none\"}");
        using var lockStream = new FileStream(paths.StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(UpdateStateStore.Read(paths).ReadOnly);
        Assert.False(UpdateStateStore.TryChange(paths, s => s with { NotifiedVersion = V161 }, out _));
    }
}
