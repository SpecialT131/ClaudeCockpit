// UpdateHelperRun.cs – der ganze Ablauf des Hilfsprogramms cockpit-update.exe als reine Core-Logik
// Stand: 2026-12-17
using System.Globalization;
using System.Security.Cryptography;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Update;

public enum UpdateHelperExit { Done = 0, Failed = 1, BadArguments = 2, AlreadyRunning = 3 }

public static class UpdateHelperRun
{
    public static readonly TimeSpan CloseWait = TimeSpan.FromSeconds(120), ClosePoll = TimeSpan.FromMilliseconds(500),
        CloseResend = TimeSpan.FromSeconds(2), SetupWait = TimeSpan.FromMinutes(10), StartGap = TimeSpan.FromSeconds(2), CentralWait = TimeSpan.FromSeconds(20);

    /// <summary>Gleich <c>CockpitMutex.Name</c> der App (Test <c>Running_Name_gleich_CockpitMutex</c>).</summary>
    public const string RunningMutexName = "ClaudeCockpit.Running";

    private const int HashBuffer = 64 * 1024;

    public static UpdateInstallReason ReasonFor(int exitCode) => exitCode switch
    {
        0 => UpdateInstallReason.None,
        1 or 5 => UpdateInstallReason.SetupBlocked,
        2 => UpdateInstallReason.SetupCanceled,
        3 or 4 => UpdateInstallReason.SetupFailed,
        7 => UpdateInstallReason.McpServerRunning,
        8 => UpdateInstallReason.RestartNeeded,
        _ => UpdateInstallReason.Unknown,
    };

    public static UpdateHelperExit Run(UpdateHelperArgs args, IUpdateHelperPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(platform);
        var paths = UpdatePaths.For(args.Data, platform.LocalAppData);
        var cockpits = args.CockpitsDir ?? CockpitStatusPaths.Default(platform.LocalAppData);
        var updating = platform.TryHoldMutex(paths.UpdatingMutexName);
        if (updating is null)
        {
            platform.Log("Ein anderer Helfer läuft schon; Ende.");
            return UpdateHelperExit.AlreadyRunning;
        }
        var c = new Ctx(args, platform, paths, cockpits, updating);
        try
        {
            c.Log($"Helfer gestartet: Version {args.Version}, PID {platform.Self.Pid}.");
            var stateWritten = false;
            try
            {
                InstallPhase(c);
                stateWritten = WriteResult(c);
            }
            catch (Exception e)
            {
                c.Log("Ausnahme in Schritt 4 bis 8: " + e.GetType().Name);
            }
            finally
            {
                CloseStream(c);
            }
            if (c.Outcome == UpdateInstallOutcome.Succeeded || c.UntrustedReason is not null) DeleteSetup(c);

            // Schritte 9 bis 12 laufen immer: je Schritt ein eigenes try/catch.
            try
            {
                Reopen(c);
            }
            catch (Exception e)
            {
                c.Log("Ausnahme in Schritt 9 und 10: " + e.GetType().Name);
            }
            try
            {
                ShowResult(c);
            }
            catch (Exception e)
            {
                c.Log("Ausnahme in Schritt 11: " + e.GetType().Name);
            }
            try
            {
                UpdateRestoreStore.Delete(c.Paths);
            }
            catch (Exception e)
            {
                c.Log("Ausnahme in Schritt 12: " + e.GetType().Name);
            }
            c.ReleaseUpdating();
            return c.Outcome == UpdateInstallOutcome.Succeeded && stateWritten ? UpdateHelperExit.Done : UpdateHelperExit.Failed;
        }
        finally
        {
            c.ReleaseUpdating();
        }
    }

    // ---- Schritte 4 bis 7 ----

    private static void InstallPhase(Ctx c)
    {
        var p = c.P;
        try
        {
            Verify(c);
            if (c.Failed) return;
            for (var attempt = 0; ; attempt++)
            {
                c.Waited = true;
                if (!WaitForClose(c))
                {
                    Fail(c, UpdateInstallReason.WindowsDidNotClose, LivingFolder(c));
                    return;
                }
                c.Log($"Setup {c.Args.Version} startet (Versuch {attempt + 1}).");
                var exit = p.RunAndWait(c.Args.Setup, SetupArguments(c), SetupWait);
                if (exit is null)
                {
                    c.Exit = null;
                    c.Log("Setup: Zeitgrenze.");
                    Fail(c, UpdateInstallReason.SetupTimeout);
                    return;
                }
                c.Exit = exit;
                c.Log($"Setup: Exit-Code {exit}.");
                if (exit is 1 or 5 && attempt == 0) continue;
                if (exit != 0)
                {
                    Fail(c, ReasonFor(exit.Value));
                    return;
                }
                var now = p.FileVersion(c.Args.App);
                if (now == c.Args.Version)
                {
                    c.Outcome = UpdateInstallOutcome.Succeeded;
                    c.Reason = UpdateInstallReason.None;
                    c.Log($"Dateiversion {now}: Erfolg.");
                }
                else
                {
                    c.Log($"Dateiversion {(now is { } v ? v.ToString() : "unbekannt")}, erwartet {c.Args.Version}.");
                    Fail(c, UpdateInstallReason.OtherLocation);
                }
                return;
            }
        }
        catch (Exception e)
        {
            c.Log("Ausnahme: " + e.GetType().Name);
            if (c.Outcome != UpdateInstallOutcome.Succeeded) Fail(c, UpdateInstallReason.Unknown);
        }
        finally
        {
            // Scheiterte Schritt 4 (oder eine Ausnahme vor dem Warten), wartet der Helfer trotzdem; der Grund bleibt.
            if (!c.Waited)
            {
                c.Waited = true;
                try
                {
                    var closed = WaitForClose(c);
                    c.Log(closed ? "Fenster sind geschlossen." : "Zeitgrenze beim Warten auf die Fenster; der Grund bleibt.");
                }
                catch (Exception e)
                {
                    c.Log("Ausnahme beim Warten: " + e.GetType().Name);
                }
            }
        }
    }

    private static void Verify(Ctx c)
    {
        var state = UpdateStateStore.Read(c.Paths).State;
        var offer = state.Offer;
        var version = c.Args.Version;
        if (state.Phase != UpdatePhase.Installing || offer is null || offer.Manifest.Version != version
            || !string.Equals(c.Args.Setup, c.Paths.SetupFile(version), StringComparison.OrdinalIgnoreCase))
        {
            c.Log("state.json passt nicht zum Auftrag (Phase, Angebot oder Setup).");
            Fail(c, UpdateInstallReason.SetupMissing);
            return;
        }
        c.ReleasePage = offer.ReleasePage;
        c.Stream = c.P.OpenShared(c.Args.Setup);
        if (c.Stream is null)
        {
            c.Log("Setup lässt sich nicht öffnen.");
            Fail(c, UpdateInstallReason.SetupMissing);
            return;
        }
        var m = offer.Manifest;
        if (!string.Equals(Path.GetFileName(c.Args.Setup), m.FileName, StringComparison.OrdinalIgnoreCase))
            Untrusted(c, UpdateOfferReason.AssetName, "Dateiname");
        else if (c.Stream.Length != m.Size)
            Untrusted(c, UpdateOfferReason.DigestMismatch, "Größe"); // de: Protokoll
        else if (!string.Equals(Sha256Hex(c.Stream), m.Sha256Hex, StringComparison.OrdinalIgnoreCase))
            Untrusted(c, UpdateOfferReason.DigestMismatch, "SHA-256");
        else
        {
            var keys = c.Args.Key is { } k ? new[] { new UpdateKey("test", k) } : UpdateKeys.BuiltIn;
            var sig = UpdateSignature.Verify(m, offer.KeyId, offer.SignatureBase64, keys);
            if (sig != UpdateSignatureResult.Valid)
                Untrusted(c, sig == UpdateSignatureResult.UnknownKey ? UpdateOfferReason.UnknownKey : UpdateOfferReason.BadSignature, "Signatur");
            else
            {
                var installed = c.P.FileVersion(c.Args.App);
                if (installed is null)
                {
                    // Unlesbare Dateiversion ist kein Beleg für „nicht neuer“: kein Löschen, kein untrusted.
                    c.Log("Dateiversion der App unlesbar."); // de: Protokoll
                    Fail(c, UpdateInstallReason.Unknown);
                }
                else if (!(version > installed))
                    Untrusted(c, UpdateOfferReason.NotNewer, "Version nicht höher"); // de: Protokoll
            }
        }
    }

    private static void Untrusted(Ctx c, UpdateOfferReason offerReason, string what)
    {
        c.Log($"Setup {c.Args.Version} nicht vertrauenswürdig ({what}); es wird nicht installiert.");
        c.UntrustedReason = offerReason;
        Fail(c, UpdateInstallReason.SignatureInvalid);
    }

    private static string Sha256Hex(Stream stream)
    {
        if (stream.CanSeek) stream.Position = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[HashBuffer];
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) hash.AppendData(buffer, 0, n);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static IReadOnlyList<string> SetupArguments(Ctx c) =>
    [
        "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/NOCANCEL",
        "/LOG=" + Path.Combine(c.P.LogsFolder, "setup-" + c.Args.Version + ".log"),
    ];

    private static void Fail(Ctx c, UpdateInstallReason reason, string? detail = null)
    {
        c.Outcome = UpdateInstallOutcome.Failed;
        c.Reason = reason;
        c.Detail = detail;
        c.Failed = true;
        c.Log($"Fehlschlag: {reason}.");
    }

    // ---- Schritt 5 ----

    private static bool WaitForClose(Ctx c)
    {
        var waited = TimeSpan.Zero;
        while (c.P.MutexExists(RunningMutexName))
        {
            if (waited >= CloseWait)
            {
                c.Log("Zeitgrenze: ClaudeCockpit.Running existiert noch.");
                return false;
            }
            c.P.Sleep(ClosePoll);
            waited += ClosePoll;
            if (waited.Ticks % CloseResend.Ticks == 0) ResendClose(c);
        }
        return true;
    }

    /// <summary>Jedem lebenden Fenster mit Fensternummer, das der Helfer noch nicht angeschrieben hat, einmal den Schließ-Befehl
    /// schicken (ein Fenster, dessen Statusdatei erst nach dem Lesen durch die Installation erschien, bekäme sonst keinen). Wirft nie.</summary>
    private static void ResendClose(Ctx c)
    {
        try
        {
            int sent = 0, failed = 0;
            foreach (var status in UpdateHelperStatusReader.ReadLiving(c.Cockpits, c.P.IsAlive))   // ohne Reflection (AOT, F6)
            {
                if (status.Hwnd == 0 || !c.Closed.Add((status.Pid, status.Started))) continue;
                if (c.P.SendClose(status.Hwnd, status.Pid, status.Central)) sent++; else failed++;
            }
            if (sent + failed > 0) c.Log($"Schließ-Befehl wiederholt: {sent} Fenster, {failed} fehlgeschlagen.");   // de: Protokoll
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            c.Log("Ausnahme beim Wiederholen des Schließ-Befehls: " + e.GetType().Name);   // de: Protokoll
        }
    }

    /// <summary>Ordnername des ersten Eintrags aus <c>restore.json</c>, dessen Fenster noch lebt; null bei der Zentrale.</summary>
    private static string? LivingFolder(Ctx c)
    {
        var file = UpdateRestoreStore.Read(c.Paths);
        if (file is null) return null;
        foreach (var e in file.Entries)
        {
            if (!IsAlive(c, e.Key)) continue;
            if (e.Kind == UpdateRestoreKind.Central || string.IsNullOrEmpty(e.Cwd)) return null;
            var name = Path.GetFileName(e.Cwd.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(name) ? null : name;
        }
        return null;
    }

    private static bool IsAlive(Ctx c, string key)
    {
        if (!CockpitStatusPaths.TryParseFileName(key + ".json", out var pid, out var started)) return false;
        return c.P.IsAlive(pid, started);
    }

    // ---- Schritt 8 ----

    private static bool WriteResult(Ctx c)
    {
        var succeeded = c.Outcome == UpdateInstallOutcome.Succeeded;
        var version = c.Args.Version;
        c.Result = new UpdateInstallResult(version, c.Outcome, c.Reason, c.Exit, c.P.Now, c.Detail, c.ReleasePage, Reopening: true, Helper: c.P.Self);
        var ok = UpdateStateStore.TryChange(c.Paths, s =>
        {
            var li = c.Result with { ReleasePage = s.Offer?.ReleasePage ?? c.ReleasePage };
            if (succeeded) return s with { Phase = UpdatePhase.None, Offer = null, Installer = null, LastInstall = li };
            if (c.UntrustedReason is { } r)
                return s with { Phase = UpdatePhase.Untrusted, Untrusted = new UpdateUntrusted(version, r), Offer = null, Installer = null, LastInstall = li };
            return s with { Phase = s.Offer is null ? UpdatePhase.None : UpdatePhase.Ready, Installer = null, LastInstall = li };
        }, out _);
        c.Log(ok ? "Ergebnis in state.json geschrieben." : "state.json ließ sich nicht schreiben.");
        return ok;
    }

    private static void CloseStream(Ctx c)
    {
        try
        {
            c.Stream?.Dispose();
        }
        catch (Exception e)
        {
            c.Log("Ausnahme beim Schließen des Setups: " + e.GetType().Name);
        }
        c.Stream = null;
    }

    private static void DeleteSetup(Ctx c)
    {
        try
        {
            c.P.DeleteFile(c.Args.Setup);
        }
        catch (Exception e)
        {
            c.Log("Ausnahme beim Löschen des Setups: " + e.GetType().Name);
        }
    }

    // ---- Schritte 9 und 10 ----

    private static void Reopen(Ctx c)
    {
        c.ReleaseUpdating();
        var file = UpdateRestoreStore.Read(c.Paths);
        c.Log($"Wiederöffnen: {(file is null ? "keine Liste" : file.Entries.Count + " Einträge")}.");
        if (file is not null) StartEntries(c, file);
        var late = UpdateRestoreStore.TakeAndDelete(c.Paths);
        if (late is null) UpdateRestoreStore.Delete(c.Paths);
        else if (late.Entries.Any(e => !c.Seen.Contains(e.Key)))
        {
            c.Log("Späte Einträge in restore.json.");
            StartEntries(c, late);
        }
    }

    private static void StartEntries(Ctx c, UpdateRestoreFile file)
    {
        var programDirectory = Path.GetDirectoryName(c.Args.App)!;
        var fresh = file.Entries.Where(e => !c.Seen.Contains(e.Key)).ToList();
        foreach (var e in fresh) c.Seen.Add(e.Key);
        foreach (var e in UpdateReopen.Order(fresh))
        {
            var args = UpdateReopen.Arguments(e, file.TriggerTestArgs);
            if (args is null)
            {
                c.Log($"Fenster {e.Kind} öffnet nicht wieder ({(e.Ended ? "beendet" : "keine gültigen Argumente")}).");
                continue;
            }
            if (IsAlive(c, e.Key))
            {
                c.Log($"Fenster {e.Kind} öffnet nicht wieder (läuft noch).");
                continue;
            }
            if (e.Kind == UpdateRestoreKind.Central) WaitForStatusFiles(c);
            if (c.Started.Count > 0) c.P.Sleep(StartGap);
            UpdateProcessRef? started = null;
            try
            {
                started = c.P.Start(c.Args.App, args, UpdateReopen.WorkingDirectory(e, args, programDirectory));
            }
            catch (Exception ex)
            {
                c.Log($"Start von {e.Kind} scheiterte: " + ex.GetType().Name);
            }
            if (started is null)
            {
                c.Log($"Fenster {e.Kind} startete nicht.");
                continue;
            }
            c.Started.Add((e.Kind, started));
            c.Log($"Fenster {e.Kind} gestartet: PID {started.Pid}.");
        }
    }

    private static void WaitForStatusFiles(Ctx c)
    {
        foreach (var (kind, r) in c.Started.ToList())
        {
            if (kind == UpdateRestoreKind.Central || !c.Confirmed.Add(r.Pid)) continue;
            while (!c.P.StatusFileExists(c.Cockpits, r.Pid))
            {
                if (c.CentralWaited >= CentralWait)
                {
                    c.Log($"Statusdatei von PID {r.Pid} fehlt nach der Wartezeit.");
                    break;
                }
                c.P.Sleep(ClosePoll);
                c.CentralWaited += ClosePoll;
            }
        }
    }

    // ---- Schritte 11 und 12 ----

    private static void ShowResult(Ctx c)
    {
        var none = c.Started.Count == 0;
        var show = c.Started.FirstOrDefault(s => s.Kind == UpdateRestoreKind.Central).Ref
                   ?? c.Started.FirstOrDefault().Ref;
        var result = c.Result ?? new UpdateInstallResult(c.Args.Version, c.Outcome, c.Reason, c.Exit, c.P.Now, c.Detail, c.ReleasePage, Helper: c.P.Self);
        var ok = UpdateStateStore.TryChange(c.Paths, s =>
        {
            var li = s.LastInstall is { } cur && cur.Version == c.Args.Version ? cur : result;
            return s with { LastInstall = li with { ShowBy = show, Reopening = false, Shown = none } };
        }, out _);
        c.Log(ok ? "lastInstall abgeschlossen." : "lastInstall ließ sich nicht abschließen.");
        if (!none) return;
        var texts = UpdateTexts.Current;
        var succeeded = c.Outcome == UpdateInstallOutcome.Succeeded;
        var logPath = Path.Combine(c.P.LogsFolder, LogFiles.UpdateFileName(DateOnly.FromDateTime(c.P.Now.DateTime)));
        c.Log("Kein Fenster gestartet; MessageBox.");
        c.P.ShowMessage(succeeded
            ? texts.InstalledMessage(c.Args.Version.ToString())
            : texts.NothingStarted(texts.Reason(c.Reason, c.Detail), logPath), !succeeded);
    }

    private sealed class Ctx(UpdateHelperArgs args, IUpdateHelperPlatform platform, UpdatePaths paths, string cockpits, IDisposable updating)
    {
        private IDisposable? _updating = updating;

        public UpdateHelperArgs Args { get; } = args;
        public IUpdateHelperPlatform P { get; } = platform;
        public UpdatePaths Paths { get; } = paths;
        public string Cockpits { get; } = cockpits;

        public UpdateInstallOutcome Outcome { get; set; } = UpdateInstallOutcome.Failed;
        public UpdateInstallReason Reason { get; set; } = UpdateInstallReason.Unknown;
        public int? Exit { get; set; }
        public string? Detail { get; set; }
        public bool Failed { get; set; }
        public bool Waited { get; set; }
        public UpdateOfferReason? UntrustedReason { get; set; }
        public Uri? ReleasePage { get; set; }
        public Stream? Stream { get; set; }
        public UpdateInstallResult? Result { get; set; }

        public HashSet<string> Seen { get; } = [];
        public HashSet<int> Confirmed { get; } = [];
        public HashSet<(int Pid, long Started)> Closed { get; } = [];   // Fenster, denen der Helfer den Schließ-Befehl schon schickte
        public List<(UpdateRestoreKind Kind, UpdateProcessRef Ref)> Started { get; } = [];
        public TimeSpan CentralWaited { get; set; }

        public void Log(string line) => P.Log(line);

        public void ReleaseUpdating()
        {
            var u = _updating;
            _updating = null;
            u?.Dispose();
        }
    }
}
