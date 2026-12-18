// UpdateCheckerTests.cs – Tests zu UpdateChecker.Run: Mutex, Stand lesen und
//                         normalisieren, Aufräumen, Abruf, Bewertung, Laden und Schreiben des Stands je Ausgang.
//                         Alles unter einem Temp-Ordner und ohne Netz: FakeTransport statt UpdateHttp, ManualTime
//                         statt der Systemuhr, erfundene Release-JSON mit einem im Test erzeugten Schlüssel.
// Stand: 2026-12-17
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateCheckerTests : IDisposable
{
    private const long Size = 2_000_000;

    private static readonly UpdateVersion Installed = new(1, 5, 0);
    private static readonly UpdateVersion V151 = new(1, 5, 1);
    private static readonly UpdateVersion V152 = new(1, 5, 2);
    private static readonly string HashLower = Convert.ToHexStringLower(SHA256.HashData([1, 2, 3]));
    private static readonly UpdateDownloader Self = new(4242, 99);

    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeTransport : IUpdateTransport
    {
        public string? Json;
        public UpdateFetchResult? FetchOverride;
        public UpdateDownloadStatus DownloadStatus = UpdateDownloadStatus.Ok;
        public Action<string, CancellationToken>? OnDownload;
        public Action? OnFetch;
        public int FetchCount;
        public int DownloadCount;

        public Task<UpdateFetchResult> FetchLatestAsync(CancellationToken cancellationToken)
        {
            FetchCount++;
            OnFetch?.Invoke();
            return Task.FromResult(FetchOverride ?? new UpdateFetchResult(UpdateFetchStatus.Ok, 200, Json));
        }

        public Task<UpdateDownloadResult> DownloadAsync(Uri uri, UpdateManifest manifest, string partPath, CancellationToken cancellationToken)
        {
            DownloadCount++;
            OnDownload?.Invoke(partPath, cancellationToken);
            if (DownloadStatus == UpdateDownloadStatus.Ok) File.WriteAllBytes(partPath, [1, 2, 3]);
            return Task.FromResult(new UpdateDownloadResult(DownloadStatus, UpdateUrlPolicy.Redact(uri)));
        }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-upchk-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly UpdateKey _key;
    private readonly UpdatePaths _paths;
    private readonly UpdateSetup _setup;
    private readonly FakeTransport _net = new();
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly List<string> _info = [];
    private readonly List<string> _warn = [];

    public UpdateCheckerTests()
    {
        Directory.CreateDirectory(_dir);
        _key = new UpdateKey("test", _ecdsa.ExportSubjectPublicKeyInfo());
        _paths = UpdatePaths.ForTestData(_dir);
        _setup = new UpdateSetup(UpdateDisabledReason.None, UpdateUrlPolicy.GitHub, [_key], _paths);
        _net.Json = Release(V151);
    }

    public void Dispose()
    {
        _ecdsa.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private DateTimeOffset ProcessStart => _time.GetUtcNow() - TimeSpan.FromMinutes(10);

    private string Release(UpdateVersion v, bool badSignature = false, string? tag = null)
    {
        var file = UpdateManifest.ExpectedFileName(v);
        var manifest = new UpdateManifest(v, file, Size, HashLower);
        var signed = badSignature ? new UpdateManifest(v, file, Size + 1, HashLower) : manifest;
        var sig = Convert.ToBase64String(_ecdsa.SignData(signed.ToBytes(), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        var body = "Neue Funktionen.\n\nSHA-256 " + file + ": " + HashLower.ToUpperInvariant()
                 + "\nSignatur " + file + ": " + _key.Id + " " + sig + "\n";
        var root = new JsonObject
        {
            ["tag_name"] = tag ?? "v" + v,
            ["draft"] = false,
            ["prerelease"] = false,
            ["html_url"] = "https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v" + v,
            ["body"] = body,
            ["assets"] = new JsonArray(new JsonObject
            {
                ["name"] = file,
                ["size"] = Size,
                ["browser_download_url"] = "https://github.com/SpecialT131/ClaudeCockpit/releases/download/v" + v + "/" + file,
                ["digest"] = "sha256:" + HashLower,
            }),
        };
        return root.ToJsonString();
    }

    private UpdateChecker NewChecker(IUpdateTransport? transport = null, bool alive = false)
        => new(_setup, Installed, transport ?? _net, _time, Self, (_, _) => alive, _info.Add, _warn.Add);

    private UpdateRunResult Run(UpdateChecker c, UpdateRunKind kind = UpdateRunKind.Manual, bool auto = true,
        DateTimeOffset? start = null, CancellationToken ct = default)
        => c.Run(kind, start ?? ProcessStart, auto, ct);

    private UpdateState Stored => UpdateStateStore.Read(_paths).State;

    private string Setup(UpdateVersion v) => _paths.SetupFile(v);

    private void Touch(string path, DateTimeOffset? written = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [9]);
        if (written is { } w) File.SetLastWriteTimeUtc(path, w.UtcDateTime);
    }

    [Fact]
    public void Gueltig_ergibt_Available_Lines_stehen_im_Ergebnis()
    {
        // Gegenprobe zu UpdateReleaseTests: die Zeilen kommen im Ablauf bis in den Stand.
        var r = Run(NewChecker());
        Assert.Equal(_key.Id, r.State.Offer!.KeyId);
    }

    [Fact]
    public void Aktuell_schreibt_LastCheck_Current()
    {
        _net.Json = Release(Installed);
        var r = Run(NewChecker());
        Assert.Equal(UpdateRunStatus.Done, r.Status);
        Assert.Equal(UpdateCheckOutcome.Current, r.State.LastCheck!.Outcome);
        Assert.Equal(_time.GetUtcNow(), r.State.LastCheck.At);
        Assert.Equal(UpdatePhase.None, r.State.Phase);
        Assert.Null(r.Notice);
        Assert.Equal(0, _net.DownloadCount);
        Assert.Equal(r.State, Stored);
    }

    [Fact]
    public void Neue_Version_wird_bereit()
    {
        var r = Run(NewChecker(), UpdateRunKind.Auto);
        Assert.Equal(UpdateRunStatus.Done, r.Status);
        Assert.Equal(UpdatePhase.Ready, r.State.Phase);
        Assert.True(File.Exists(Setup(V151)));
        Assert.False(File.Exists(_paths.PartFile(V151)));
        Assert.Equal(new UpdateNotice(UpdateNoticeKind.Ready, V151), r.Notice);
        Assert.Equal(V151, r.State.NotifiedVersion);
        Assert.Equal(_key.Id, r.State.Offer!.KeyId);
        Assert.Equal(V151, r.State.Offer.Manifest.Version);
        Assert.Null(r.State.Downloader);
        Assert.Null(r.State.Failures);
        Assert.Equal(UpdateCheckOutcome.Ready, r.State.LastCheck!.Outcome);
        Assert.Equal(r.State, Stored);
        Assert.Contains(_info, l => l.Contains(_key.Id));
    }

    [Fact]
    public void Zweiter_Lauf_ohne_Hinweis_und_ohne_neues_Laden()
    {
        var c = NewChecker();
        Run(c);
        var r = Run(c);
        Assert.Equal(1, _net.DownloadCount);
        Assert.Equal(2, _net.FetchCount);
        Assert.Null(r.Notice);
        Assert.Equal(UpdatePhase.Ready, r.State.Phase);
        Assert.Equal(UpdateCheckOutcome.Current, r.State.LastCheck!.Outcome);
    }

    [Fact]
    public void Hoehere_Version_ersetzt_bereite_und_raeumt_alte_weg()
    {
        var c = NewChecker();
        Run(c);
        _net.Json = Release(V152);
        var r = Run(c);
        Assert.Equal(UpdatePhase.Ready, r.State.Phase);
        Assert.Equal(V152, r.State.Offer!.Manifest.Version);
        Assert.True(File.Exists(Setup(V152)));
        Assert.False(File.Exists(Setup(V151)));
        Assert.Equal(new UpdateNotice(UpdateNoticeKind.Ready, V152), r.Notice);
        Assert.Equal(V152, r.State.NotifiedVersion);
    }

    [Fact]
    public void Falsche_Signatur_untrusted_ohne_Laden()
    {
        _net.Json = Release(V151, badSignature: true);
        var r = Run(NewChecker());
        Assert.Equal(0, _net.DownloadCount);
        Assert.Equal(UpdatePhase.Untrusted, r.State.Phase);
        Assert.Equal(new UpdateUntrusted(V151, UpdateOfferReason.BadSignature), r.State.Untrusted);
        Assert.Null(r.State.Offer);
        Assert.Equal(UpdateCheckOutcome.Untrusted, r.State.LastCheck!.Outcome);
        Assert.Equal(new UpdateNotice(UpdateNoticeKind.Untrusted, V151), r.Notice);
        Assert.Equal(V151, r.State.NotifiedVersion);
        Assert.Equal(r.State, Stored);
    }

    [Fact]
    public void Gleiche_untrusted_Version_bleibt_still()
    {
        _net.Json = Release(V151, badSignature: true);
        var c = NewChecker();
        Run(c);
        var r = Run(c);
        Assert.Null(r.Notice);
        Assert.Equal(UpdatePhase.Untrusted, r.State.Phase);
        Assert.Equal(V151, r.State.Untrusted!.Version);
        Assert.Equal(UpdateCheckOutcome.Current, r.State.LastCheck!.Outcome);
        Assert.Equal(0, _net.DownloadCount);
    }

    [Fact]
    public void Corrupt_zaehlt_bis_drei()
    {
        _net.DownloadStatus = UpdateDownloadStatus.Corrupt;
        var c = NewChecker();
        for (var i = 1; i <= 2; i++)
        {
            var r = Run(c);
            Assert.Equal(UpdateCheckOutcome.Corrupt, r.State.LastCheck!.Outcome);
            Assert.Null(r.Notice);
            Assert.Equal(UpdatePhase.None, r.State.Phase);
            Assert.Equal(new UpdateFailures(V151, i), r.State.Failures);
        }
        var third = Run(c);
        Assert.Equal(UpdatePhase.Untrusted, third.State.Phase);
        Assert.Equal(new UpdateUntrusted(V151, UpdateOfferReason.DownloadCorrupt), third.State.Untrusted);
        Assert.Equal(new UpdateNotice(UpdateNoticeKind.Untrusted, V151), third.Notice);
        Assert.Equal(V151, third.State.NotifiedVersion);
        Assert.Equal(3, _net.DownloadCount);
    }

    [Fact]
    public void Rejected_sofort_untrusted()
    {
        _net.DownloadStatus = UpdateDownloadStatus.Rejected;
        var r = Run(NewChecker());
        Assert.Equal(UpdatePhase.Untrusted, r.State.Phase);
        Assert.Equal(new UpdateUntrusted(V151, UpdateOfferReason.DownloadRejected), r.State.Untrusted);
        Assert.Null(r.State.Offer);
        Assert.Equal(new UpdateNotice(UpdateNoticeKind.Untrusted, V151), r.Notice);
    }

    [Fact]
    public void Failed_behaelt_aeltere_bereite_Version()
    {
        var c = NewChecker();
        Run(c);
        _net.Json = Release(V152);
        _net.DownloadStatus = UpdateDownloadStatus.Failed;
        var r = Run(c);
        Assert.Equal(UpdatePhase.Ready, r.State.Phase);
        Assert.Equal(V151, r.State.Offer!.Manifest.Version);
        Assert.Null(r.State.Downloader);
        Assert.Equal(UpdateCheckOutcome.DownloadFailed, r.State.LastCheck!.Outcome);
        Assert.True(File.Exists(Setup(V151)));
        Assert.Null(r.Notice);
    }

    [Fact]
    public void NoResponse_ohne_Laden()
    {
        _net.FetchOverride = new UpdateFetchResult(UpdateFetchStatus.NoResponse);
        var r = Run(NewChecker());
        Assert.Equal(UpdateCheckOutcome.NoResponse, r.State.LastCheck!.Outcome);
        Assert.Equal(0, _net.DownloadCount);
    }

    [Fact]
    public void HttpError_429_ohne_Laden()
    {
        _net.FetchOverride = new UpdateFetchResult(UpdateFetchStatus.HttpError, 429);
        var r = Run(NewChecker());
        Assert.Equal(new UpdateCheckInfo(_time.GetUtcNow(), UpdateCheckOutcome.HttpError, 429), r.State.LastCheck);
        Assert.Equal(0, _net.DownloadCount);
    }

    [Fact]
    public void TooLarge_wird_Ignored()
    {
        _net.FetchOverride = new UpdateFetchResult(UpdateFetchStatus.TooLarge);
        var r = Run(NewChecker());
        Assert.Equal(UpdateCheckOutcome.Ignored, r.State.LastCheck!.Outcome);
    }

    [Fact]
    public void Unbrauchbare_Antwort_wird_Ignored()
    {
        _net.Json = "{";
        var r = Run(NewChecker());
        Assert.Equal(UpdateCheckOutcome.Ignored, r.State.LastCheck!.Outcome);
        Assert.Equal(0, _net.DownloadCount);
    }

    [Fact]
    public void Waehrend_des_Ladens_steht_Downloading()
    {
        UpdateState? seen = null;
        _net.OnDownload = (_, _) => seen = Stored;
        Run(NewChecker());
        Assert.Equal(UpdatePhase.Downloading, seen!.Phase);
        Assert.Equal(Self, seen.Downloader);
        Assert.Equal(V151, seen.Offer!.Manifest.Version);
    }

    [Fact]
    public async Task Abbruch_stellt_vorherigen_Stand_her()
    {
        using var cts = new CancellationTokenSource();
        _net.OnDownload = (part, ct) =>
        {
            File.WriteAllBytes(part, [1]);
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Run(NewChecker(), ct: cts.Token));
        var s = Stored;
        Assert.Equal(UpdatePhase.None, s.Phase);
        Assert.Null(s.Offer);
        Assert.Null(s.Downloader);
        Assert.Null(s.LastCheck);
        Assert.False(File.Exists(_paths.PartFile(V151)));
        var free = await Task.Run(() =>
        {
            using var m = new Mutex(false, _paths.CheckMutexName);
            if (!m.WaitOne(0)) return false;
            m.ReleaseMutex();
            return true;
        });
        Assert.True(free);
    }

    [Fact]
    public void Zwei_Pruefende_eine_Anfrage()
    {
        var first = Run(NewChecker(), UpdateRunKind.Auto);
        var second = Run(NewChecker(), UpdateRunKind.Auto);
        Assert.Equal(UpdateRunStatus.Done, first.Status);
        Assert.Equal(UpdateRunStatus.NotDue, second.Status);
        Assert.Equal(1, _net.FetchCount);
    }

    [Fact]
    public async Task Busy_wenn_Mutex_belegt()
    {
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = Task.Run(() =>
        {
            using var m = new Mutex(false, _paths.CheckMutexName);
            m.WaitOne();
            held.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        try
        {
            Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
            var r = Run(NewChecker());
            Assert.Equal(UpdateRunStatus.Busy, r.Status);
            Assert.Equal(0, _net.FetchCount);
        }
        finally
        {
            release.Set();
            await holder;
        }
    }

    [Fact]
    public void Hoehere_Fassung_ReadOnly()
    {
        Directory.CreateDirectory(_dir);
        var bytes = Encoding.UTF8.GetBytes("{\"schema\":2,\"phase\":\"ready\"}");
        File.WriteAllBytes(_paths.StateFile, bytes);
        Touch(Setup(new UpdateVersion(1, 4, 0)));
        var r = Run(NewChecker());
        Assert.Equal(UpdateRunStatus.ReadOnly, r.Status);
        Assert.Equal(0, _net.FetchCount);
        Assert.Equal(bytes, File.ReadAllBytes(_paths.StateFile));
        Assert.True(File.Exists(Setup(new UpdateVersion(1, 4, 0))));   // ReadOnly löscht nichts
    }

    [Fact]
    public void Manual_prueft_auch_ohne_autoCheck_und_vor_2_Minuten()
    {
        var r = Run(NewChecker(), UpdateRunKind.Manual, auto: false, start: _time.GetUtcNow() - TimeSpan.FromSeconds(10));
        Assert.Equal(UpdateRunStatus.Done, r.Status);
        Assert.Equal(1, _net.FetchCount);
    }

    [Fact]
    public void Auto_ohne_autoCheck_ist_NotDue()
    {
        var r = Run(NewChecker(), UpdateRunKind.Auto, auto: false);
        Assert.Equal(UpdateRunStatus.NotDue, r.Status);
        Assert.Equal(0, _net.FetchCount);
    }

    [Fact]
    public void Auto_vor_2_Minuten_NotDue_raeumt_trotzdem_auf()
    {
        var old = new UpdateVersion(1, 4, 0);
        Touch(Setup(old));
        var r = Run(NewChecker(), UpdateRunKind.Auto, start: _time.GetUtcNow());
        Assert.Equal(UpdateRunStatus.NotDue, r.Status);
        Assert.Equal(0, _net.FetchCount);
        Assert.False(File.Exists(Setup(old)));
    }

    [Fact]
    public void Aufraeumen()
    {
        var now = _time.GetUtcNow();
        Touch(_paths.PartFile(V151), now - TimeSpan.FromHours(25));
        Touch(_paths.PartFile(V152), now - TimeSpan.FromHours(1));
        var helper = Path.Combine(_paths.Folder, "helper", "cockpit-update-1.5.0.exe");
        Touch(helper);
        Run(NewChecker(), UpdateRunKind.Auto, start: now);
        Assert.False(File.Exists(_paths.PartFile(V151)));
        Assert.True(File.Exists(_paths.PartFile(V152)));
        Assert.False(File.Exists(helper));
    }

    private UpdateOfferInfo OfferInfo(UpdateVersion v)
        => new(new UpdateManifest(v, UpdateManifest.ExpectedFileName(v), Size, HashLower), "0123456789abcdef", "c2ln", "x", null);

    private void Store(UpdateState s)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(_paths.StateFile, UpdateStateStore.Serialize(s));
    }

    private UpdateState Installing(UpdateVersion v)
        => new(UpdatePhase.Installing, Offer: OfferInfo(v), Installer: new UpdateProcessRef(4711, 1));

    [Theory]
    [InlineData(UpdatePhase.WaitingIdle)]
    [InlineData(UpdatePhase.Installing)]
    public void Ruht_bei_waitingIdle_und_installing(UpdatePhase phase)
    {
        var s = Installing(V151) with { Phase = phase };
        Store(s);
        var other = new UpdateVersion(1, 4, 0);
        Touch(Setup(V151));
        Touch(Setup(other));
        var helper = _paths.HelperFile(Installed);
        Touch(helper);
        var r = Run(NewChecker(alive: true), UpdateRunKind.Auto);
        Assert.Equal(UpdateRunStatus.Held, r.Status);
        Assert.Equal(phase, r.State.Phase);
        Assert.Equal(0, _net.FetchCount);
        Assert.True(File.Exists(Setup(V151)));
        Assert.True(File.Exists(Setup(other)));
        Assert.True(File.Exists(helper));
        Assert.Equal(s, Stored);
    }

    [Fact]
    public void Haengendes_installing_mit_totem_Helfer_ruht_nicht_fuer_immer()
    {
        Store(Installing(V151));
        Touch(Setup(V151));
        var r = Run(NewChecker(alive: false));
        Assert.Equal(UpdateRunStatus.Done, r.Status);
        Assert.Equal(1, _net.FetchCount);
        Assert.Equal(UpdatePhase.Ready, Stored.Phase);
        Assert.Null(Stored.Installer);
        Assert.Equal(UpdateInstallReason.HelperGone, Stored.LastInstall!.Reason);
        Assert.Equal(UpdateInstallOutcome.Failed, Stored.LastInstall.Outcome);
    }

    [Fact]
    public void Aufraeumen_loescht_Helfer_anderer_Versionen_und_alte_Laufprotokolle_bei_ready()
    {
        var now = _time.GetUtcNow();
        Store(new UpdateState(UpdatePhase.Ready, Offer: OfferInfo(V151)));
        Touch(Setup(V151));
        var current = _paths.HelperFile(Installed);
        var otherVersion = Path.Combine(_paths.HelperFolder, "cockpit-update-1.0.0.exe");
        var oldOut = Path.Combine(_paths.HelperFolder, "run-1000.out");
        var oldErr = Path.Combine(_paths.HelperFolder, "run-1000.err");
        var freshOut = Path.Combine(_paths.HelperFolder, "run-2000.out");
        var foreign = Path.Combine(_paths.HelperFolder, "notiz.txt");
        Touch(current);
        Touch(otherVersion);
        Touch(oldOut, now - TimeSpan.FromDays(8));
        Touch(oldErr, now - TimeSpan.FromDays(8));
        Touch(freshOut, now - TimeSpan.FromHours(1));
        Touch(foreign, now - TimeSpan.FromDays(30));
        Run(NewChecker(), UpdateRunKind.Auto, auto: false);
        Assert.True(File.Exists(current));
        Assert.False(File.Exists(otherVersion));
        Assert.False(File.Exists(oldOut));
        Assert.False(File.Exists(oldErr));
        Assert.True(File.Exists(freshOut));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void Aufraeumen_behaelt_Setup_und_Helfer_bei_ready()
    {
        Store(new UpdateState(UpdatePhase.Ready, Offer: OfferInfo(V151)));
        Touch(Setup(V151));
        Touch(Setup(V152));
        var helper = _paths.HelperFile(Installed);
        Touch(helper);
        Run(NewChecker(), UpdateRunKind.Auto, auto: false);
        Assert.True(File.Exists(Setup(V151)));
        Assert.False(File.Exists(Setup(V152)));
        Assert.True(File.Exists(helper));
    }

    [Fact]
    public void Aufraeumen_loescht_Helfer_bei_none()
    {
        var helper = _paths.HelperFile(Installed);
        Touch(helper);
        Run(NewChecker(), UpdateRunKind.Auto, auto: false);
        Assert.False(File.Exists(helper));
    }

    [Fact]
    public void Pruefgang_ueberschreibt_kein_installing()
    {
        _net.OnFetch = () => Assert.True(UpdateStateStore.TryChange(_paths, _ => Installing(V151), out _));
        var r = Run(NewChecker(alive: true));
        Assert.Equal(UpdatePhase.Installing, Stored.Phase);
        Assert.Equal(UpdateRunStatus.Held, r.Status);
        Assert.Equal(0, _net.DownloadCount);
    }

    [Fact]
    public void Download_ueberschreibt_kein_installing()
    {
        _net.OnDownload = (_, _) => Assert.True(UpdateStateStore.TryChange(_paths, _ => Installing(V151), out _));
        Run(NewChecker(alive: true));
        Assert.Equal(UpdatePhase.Installing, Stored.Phase);
        Assert.Null(Stored.LastCheck);
    }
}