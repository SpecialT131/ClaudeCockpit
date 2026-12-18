// UpdateChecker.cs – Ablauf eines Prüfgangs der Update-Funktion
// Stand: 2026-12-17

namespace ClaudeCockpit.Core.Update;

public enum UpdateRunKind { Auto, Manual }

public enum UpdateRunStatus { Busy, ReadOnly, NotDue, Done, Held }

public enum UpdateNoticeKind { Ready, Untrusted }

public sealed record UpdateNotice(UpdateNoticeKind Kind, UpdateVersion Version);

public sealed record UpdateRunResult(UpdateRunStatus Status, UpdateState State, UpdateNotice? Notice);

public sealed class UpdateChecker
{
    private static readonly TimeSpan PartMaxAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan RunLogMaxAge = TimeSpan.FromDays(7);
    private const int MaxCorrupt = 3;

    private readonly UpdateSetup _setup;
    private readonly UpdateVersion _installed;
    private readonly IUpdateTransport _transport;
    private readonly TimeProvider _time;
    private readonly UpdateDownloader _self;
    private readonly Func<int, long, bool> _isAlive;
    private readonly Action<string> _logInfo;
    private readonly Action<string> _logWarn;
    private bool _cleanedOnce;

    public UpdateChecker(UpdateSetup setup, UpdateVersion installed, IUpdateTransport transport, TimeProvider time,
        UpdateDownloader self, Func<int, long, bool> isAlive, Action<string> logInfo, Action<string> logWarn)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(isAlive);
        ArgumentNullException.ThrowIfNull(logInfo);
        ArgumentNullException.ThrowIfNull(logWarn);
        if (setup.Policy is null || setup.Paths is null) throw new ArgumentException("Update ist nicht aktiv.", nameof(setup));
        _setup = setup;
        _installed = installed;
        _transport = transport;
        _time = time;
        _self = self;
        _isAlive = isAlive;
        _logInfo = logInfo;
        _logWarn = logWarn;
    }

    private UpdatePaths Paths => _setup.Paths!;

    /// <summary>Ein Prüfgang, synchron. Erwirbt und gibt den Prüf-Mutex auf dem aufrufenden Thread frei.</summary>
    public UpdateRunResult Run(UpdateRunKind kind, DateTimeOffset processStart, bool autoCheck, CancellationToken cancellationToken)
    {
        Mutex? mutex = null;
        var acquired = false;
        try
        {
            try
            {
                mutex = new Mutex(false, Paths.CheckMutexName);
                acquired = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;   // der frühere Besitzer ist gestorben: der Mutex gehört jetzt uns
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                _logWarn("Update: Prüf-Mutex nicht zu öffnen, kein Prüfgang."); // de: Protokoll
                return new UpdateRunResult(UpdateRunStatus.Busy, UpdateState.Empty, null);
            }
            if (!acquired) return new UpdateRunResult(UpdateRunStatus.Busy, UpdateState.Empty, null);
            return RunLocked(kind, processStart, autoCheck, cancellationToken);
        }
        finally
        {
            if (acquired) mutex!.ReleaseMutex();
            mutex?.Dispose();
        }
    }

    private UpdateRunResult RunLocked(UpdateRunKind kind, DateTimeOffset processStart, bool autoCheck, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var read = UpdateStateStore.Read(Paths);
        if (read.ReadOnly)
        {
            _logWarn("Update: state.json ist nur lesbar (höhere Fassung oder nicht lesbar), kein Prüfgang."); // de: Protokoll
            return new UpdateRunResult(UpdateRunStatus.ReadOnly, read.State, null);
        }

        var state = Normalize(read.State);
        if (IsHeld(state)) return Held(state);   // der Prüfgang ruht (nach Normalize, damit ein totes installing heilt)
        if (!_cleanedOnce) CleanUp(state);

        if (kind == UpdateRunKind.Auto
            && !UpdateSchedule.IsDue(_time.GetUtcNow(), processStart, state.LastCheck, autoCheck))
            return new UpdateRunResult(UpdateRunStatus.NotDue, state, null);

        var result = Check(state, ct);
        CleanUp(result.State);
        return result;
    }

    private UpdateState Normalize(UpdateState read)
    {
        var normalized = UpdateStateStore.Normalize(read, _installed, _isAlive, File.Exists, Paths, _time.GetUtcNow());
        if (normalized == read) return read;
        // Nur schreiben, wenn der Stand noch der gelesene ist; sonst hat jemand dazwischen geändert (nächster Prüfgang heilt).
        if (UpdateStateStore.TryChange(Paths, cur => cur == read ? normalized : cur, out var written)) return written;
        _logWarn("Update: state.json konnte nicht geschrieben werden."); // de: Protokoll
        return read;
    }

    private static bool IsHeld(UpdateState s) => s.Phase is UpdatePhase.WaitingIdle or UpdatePhase.Installing;

    private static UpdateRunResult Held(UpdateState s) => new(UpdateRunStatus.Held, s, null);

    /// <summary>Schreibt <paramref name="next"/>, lässt aber einen Stand in waitingIdle/installing unverändert.</summary>
    private UpdateState Write(UpdateState next, UpdateState fallback)
    {
        if (UpdateStateStore.TryChange(Paths, cur => IsHeld(cur) ? cur : next, out var written)) return written;
        _logWarn("Update: state.json konnte nicht geschrieben werden."); // de: Protokoll
        return fallback;
    }

    private UpdateRunResult Check(UpdateState before, CancellationToken ct)
    {
        var fetch = _transport.FetchLatestAsync(ct).GetAwaiter().GetResult();   // Abbruch: nichts geschrieben, nichts zu tun
        if (IsHeld(UpdateStateStore.Read(Paths).State)) return Held(UpdateStateStore.Read(Paths).State);   // während des Abrufs gestartet
        var at = _time.GetUtcNow();
        UpdateRunResult Done(UpdateState s, UpdateNotice? n = null) => new(UpdateRunStatus.Done, s, n);
        UpdateRunResult Last(UpdateCheckOutcome outcome, int? http = null)
            => Done(Write(before with { LastCheck = new UpdateCheckInfo(at, outcome, http) }, before));

        switch (fetch.Status)
        {
            case UpdateFetchStatus.NoResponse:
                _logWarn("Update: Prüfung ohne Antwort."); // de: Protokoll
                return Last(UpdateCheckOutcome.NoResponse);
            case UpdateFetchStatus.HttpError:
                _logWarn($"Update: Prüfung mit HTTP-Fehler {fetch.HttpStatus}."); // de: Protokoll
                return Last(UpdateCheckOutcome.HttpError, fetch.HttpStatus);
            case UpdateFetchStatus.TooLarge:
                _logWarn("Update: Antwort zu groß, ignoriert."); // de: Protokoll
                return Last(UpdateCheckOutcome.Ignored);
        }

        var offer = UpdateRelease.Evaluate(fetch.Json ?? "", _installed, _setup.Keys, _setup.Policy!);
        if (offer.Kind == UpdateOfferKind.None)
        {
            var current = offer.Reason == UpdateOfferReason.NotNewer;
            _logInfo(current
                ? $"Update: Prüfung ergibt „aktuell“ (neueste Version {offer.Version})." // de: Protokoll
                : $"Update: Antwort ignoriert, Grund {offer.Reason}."); // de: Protokoll
            return Last(current ? UpdateCheckOutcome.Current : UpdateCheckOutcome.Ignored);
        }

        var version = offer.Version!.Value;
        var keyId = offer.Lines?.KeyId ?? "?";
        if ((before.Phase == UpdatePhase.Ready && before.Offer is { } ready && version <= ready.Manifest.Version)
            || (before.Untrusted is { } known && version <= known.Version))
        {
            _logInfo($"Update: Version {version} ist schon bekannt, nichts zu tun."); // de: Protokoll
            return Last(UpdateCheckOutcome.Current);
        }

        if (offer.Kind == UpdateOfferKind.Untrusted)
        {
            _logWarn($"Update: Version {version} nicht belegt echt (Schlüssel {keyId}, Grund {offer.Reason}), nicht geladen."); // de: Protokoll
            return Done(MarkUntrusted(before, version, offer.Reason, UpdateCheckOutcome.Untrusted, at, before.Failures,
                out var notice), notice);
        }

        _logInfo($"Update: Version {version} verfügbar (Signatur Schlüssel {keyId}: gültig)."); // de: Protokoll
        return Download(before, offer, at, ct);
    }

    private UpdateState MarkUntrusted(UpdateState before, UpdateVersion version, UpdateOfferReason reason,
        UpdateCheckOutcome outcome, DateTimeOffset at, UpdateFailures? failures, out UpdateNotice? notice)
    {
        notice = before.NotifiedVersion == version ? null : new UpdateNotice(UpdateNoticeKind.Untrusted, version);
        var next = before with
        {
            Phase = UpdatePhase.Untrusted,
            Untrusted = new UpdateUntrusted(version, reason),
            Offer = null,
            Downloader = null,
            Failures = failures,
            LastCheck = new UpdateCheckInfo(at, outcome),
            NotifiedVersion = notice is null ? before.NotifiedVersion : version,
        };
        return Write(next, before);
    }

    private UpdateRunResult Download(UpdateState before, UpdateOffer offer, DateTimeOffset at, CancellationToken ct)
    {
        var version = offer.Version!.Value;
        var lines = offer.Lines!;
        var info = new UpdateOfferInfo(offer.Manifest!, lines.KeyId, lines.SignatureBase64, offer.Excerpt, offer.ReleasePage);
        var part = Paths.PartFile(version);

        var downloading = Write(before with { Phase = UpdatePhase.Downloading, Offer = info, Downloader = _self }, before);
        if (IsHeld(downloading)) return Held(downloading);        var started = _time.GetTimestamp();
        UpdateDownloadResult loaded;
        try
        {
            loaded = _transport.DownloadAsync(offer.DownloadUri!, offer.Manifest!, part, ct).GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
        }
        catch
        {
            // Abbruch oder Ausnahme: Stand von vorher ohne neues LastCheck, .part weg, Ausnahme weiter.
            Write(before, downloading);
            TryDelete(part);
            throw;
        }
        var seconds = _time.GetElapsedTime(started).TotalSeconds;

        UpdateRunResult Done(UpdateState s, UpdateNotice? n = null) => new(UpdateRunStatus.Done, s, n);
        UpdateRunResult Back(UpdateCheckOutcome outcome, UpdateFailures? failures)
            => Done(Write(before with { Failures = failures, LastCheck = new UpdateCheckInfo(at, outcome) }, downloading));

        switch (loaded.Status)
        {
            case UpdateDownloadStatus.Ok:
                var size = SafeLength(part);
                try
                {
                    File.Move(part, Paths.SetupFile(version), overwrite: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    TryDelete(part);
                    _logWarn($"Update: Umbenennen von „{Path.GetFileName(part)}“ nicht möglich."); // de: Protokoll
                    return Back(UpdateCheckOutcome.DownloadFailed, before.Failures);
                }
                _logInfo($"Update: Version {version} geladen ({size} Byte in {seconds:0.0} s) von {loaded.Detail}."); // de: Protokoll
                var notice = before.NotifiedVersion == version ? null : new UpdateNotice(UpdateNoticeKind.Ready, version);
                var ready = before with
                {
                    Phase = UpdatePhase.Ready,
                    Offer = info,
                    Downloader = null,
                    Failures = null,
                    Untrusted = null,
                    LastCheck = new UpdateCheckInfo(at, UpdateCheckOutcome.Ready),
                    NotifiedVersion = notice is null ? before.NotifiedVersion : version,
                };
                return Done(Write(ready, downloading), notice);

            case UpdateDownloadStatus.Corrupt:
                var count = (before.Failures is { } f && f.Version == version ? f.Count : 0) + 1;
                var failures = new UpdateFailures(version, count);
                _logWarn($"Update: geladene Datei von Version {version} beschädigt (Versuch {count} von {MaxCorrupt}): {loaded.Detail}"); // de: Protokoll
                if (count < MaxCorrupt) return Back(UpdateCheckOutcome.Corrupt, failures);
                return Done(MarkUntrusted(before, version, UpdateOfferReason.DownloadCorrupt, UpdateCheckOutcome.Untrusted, at,
                    failures, out var corruptNotice), corruptNotice);

            case UpdateDownloadStatus.Rejected:
                _logWarn($"Update: geladene Datei von Version {version} abgelehnt: {loaded.Detail}"); // de: Protokoll
                return Done(MarkUntrusted(before, version, UpdateOfferReason.DownloadRejected, UpdateCheckOutcome.Untrusted, at,
                    before.Failures, out var rejectedNotice), rejectedNotice);

            default:
                _logWarn($"Update: Laden von Version {version} fehlgeschlagen: {loaded.Detail}"); // de: Protokoll
                return Back(UpdateCheckOutcome.DownloadFailed, before.Failures);
        }
    }

    /// <summary>Aufräumen: alte .part, Setups außer dem der bereiten Version, helper\*.exe. Fehler still.</summary>
    private void CleanUp(UpdateState state)
    {
        _cleanedOnce = true;
        try
        {
            if (!Directory.Exists(Paths.Folder)) return;
            var keepsSetup = state.Phase is UpdatePhase.Ready or UpdatePhase.WaitingIdle or UpdatePhase.Installing;
            var keep = keepsSetup && state.Offer is { } o ? Paths.SetupFile(o.Manifest.Version) : null;
            var limit = _time.GetUtcNow().UtcDateTime - PartMaxAge;
            foreach (var file in Directory.EnumerateFiles(Paths.Folder))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("ClaudeCockpit-Setup-", StringComparison.Ordinal))
                {
                    if (name.EndsWith(".exe.part", StringComparison.Ordinal))
                    {
                        if (File.GetLastWriteTimeUtc(file) < limit) TryDelete(file);
                    }
                    else if (name.EndsWith(".exe", StringComparison.Ordinal)
                             && !string.Equals(file, keep, StringComparison.OrdinalIgnoreCase))
                        TryDelete(file);
                }
            }
            // Der Helfer gehört zu einem bereiten Angebot (die Kopie liegt dort schon vor dem Klick): nur sonst alle löschen, sonst nur
            // Kopien anderer Versionen. Die Kopie zur installierten Version (auch die laufende) bleibt bei einem Angebot immer.
            if (Directory.Exists(Paths.HelperFolder))
            {
                var keepHelper = keepsSetup ? Paths.HelperFile(_installed) : null;
                foreach (var file in Directory.EnumerateFiles(Paths.HelperFolder, "*.exe"))
                    if (!string.Equals(file, keepHelper, StringComparison.OrdinalIgnoreCase)) TryDelete(file);
                // Ausgaben früherer Läufe des Helfers (run-‹Unix-ms›.out/.err) nach 7 Tagen.
                var runLimit = _time.GetUtcNow().UtcDateTime - RunLogMaxAge;
                foreach (var file in Directory.EnumerateFiles(Paths.HelperFolder, "run-*"))
                {
                    var ext = Path.GetExtension(file);
                    if ((ext.Equals(".out", StringComparison.Ordinal) || ext.Equals(".err", StringComparison.Ordinal))
                        && File.GetLastWriteTimeUtc(file) < runLimit) TryDelete(file);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Aufräumen ist nie ein Fehler des Prüfgangs.
        }
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
