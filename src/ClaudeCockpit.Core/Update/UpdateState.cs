// UpdateState.cs – Modell des gemeinsamen Stands state.json der Update-Funktion
// Zweck: Phase, letzte Prüfung, Angebot, nicht belegtes Angebot, Lader, Fehlversuche und
//        zuletzt gemeldete Version; Warten/Installieren (Phasen WaitingIdle, Installing), Installer, LastInstall. Reine Werte (Records); Lesen, Schreiben und Bereinigen in UpdateStateStore.
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public enum UpdatePhase { None, Downloading, Ready, Untrusted, WaitingIdle, Installing }

public enum UpdateInstallOutcome { Succeeded, Failed }

public enum UpdateInstallReason
{
    None, WindowsDidNotClose, SetupBlocked, SetupCanceled, SetupFailed, McpServerRunning, RestartNeeded, OtherLocation,
    SignatureInvalid, SetupMissing, SetupTimeout, HelperGone, HelperNotStarted, Unknown,
}

/// <summary>Ein Prozess mit Kennung und Startzeit (Unix-ms), damit eine wiederverwendete PID nicht täuscht.</summary>
public sealed record UpdateProcessRef(int Pid, long StartedMs)
{
    /// <summary>Ist es derselbe Prozess: gleiche Pid, Startzeit höchstens 1 s auseinander (wie <c>CockpitStatusStore.IsAlive</c>)?</summary>
    public bool IsSame(int pid, long startedMs) =>
        Pid == pid && Math.Abs(StartedMs - startedMs) <= ClaudeCockpit.Core.Central.CockpitStatusStore.StartTolerance.TotalMilliseconds;
}

/// <summary>Ausgang des letzten Installationsversuchs; <c>Detail</c> ist nur ein Ordnername, nie ein Pfad.</summary>
public sealed record UpdateInstallResult(UpdateVersion Version, UpdateInstallOutcome Outcome, UpdateInstallReason Reason,
    int? ExitCode, DateTimeOffset At, string? Detail = null, Uri? ReleasePage = null, bool Reopening = false,
    UpdateProcessRef? Helper = null, UpdateProcessRef? ShowBy = null, bool Shown = false);

public enum UpdateCheckOutcome { Current, Ignored, Ready, Untrusted, HttpError, NoResponse, DownloadFailed, Corrupt }

public sealed record UpdateCheckInfo(DateTimeOffset At, UpdateCheckOutcome Outcome, int? HttpStatus = null);

public sealed record UpdateOfferInfo(UpdateManifest Manifest, string KeyId, string SignatureBase64, string Excerpt, Uri? ReleasePage);

public sealed record UpdateUntrusted(UpdateVersion Version, UpdateOfferReason Reason);

public sealed record UpdateDownloader(int Pid, long StartedMs);

public sealed record UpdateFailures(UpdateVersion Version, int Count);

public sealed record UpdateState(UpdatePhase Phase, UpdateCheckInfo? LastCheck = null, UpdateOfferInfo? Offer = null,
    UpdateUntrusted? Untrusted = null, UpdateDownloader? Downloader = null, UpdateFailures? Failures = null,
    UpdateVersion? NotifiedVersion = null, UpdateProcessRef? Installer = null, UpdateInstallResult? LastInstall = null)
{
    public static UpdateState Empty { get; } = new(UpdatePhase.None);
}

public sealed record UpdateStateRead(UpdateState State, bool ReadOnly);
