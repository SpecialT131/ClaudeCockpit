// UpdateInstaller.cs – Auslöser der Installation: dünne Verdrahtung der Schrittfolge aus Core
// Stand: 2026-12-17
using System.Collections;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Pty;

namespace ClaudeCockpit.App.Hosting;

internal static class UpdateInstaller
{
    /// <summary>Löst die Installation aus (nur aus Phase ready oder waitingIdle mit Angebot). true = der Helfer läuft und das eigene
    /// Fenster wird geschlossen; false = nichts getan oder zurückgerollt (dann hat <paramref name="notify"/>(false) nichts zu melden:
    /// das Ergebnis steht als lastInstall im Stand und zeigt der Präsentierer).</summary>
    public static bool Start(UpdateService service, LaunchOptions options, FileLog log, Action<bool> notify, Action closeSelf)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(notify);
        ArgumentNullException.ThrowIfNull(closeSelf);
        try
        {
            var paths = service.Setup.Paths;
            var appPath = Environment.ProcessPath;
            var cockpits = options.CockpitsDir
                           ?? CockpitStatusPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (!service.Setup.Enabled || paths is null || appPath is null || !Path.IsPathFullyQualified(cockpits))
            {
                log.Info("Update: Installation nicht möglich (keine Einrichtung, kein Programmpfad oder kein Ordner der Statusdateien).");   // de: Protokoll
                return false;
            }
            var key = options.UpdateData is not null && options.UpdateKey is { } text ? Convert.FromBase64String(text) : null;
            var self = service.Self;
            var input = new UpdateInstallInput(paths, service.Installed, appPath, options.UpdateData, key, options.CockpitsDir,
                HandoffArguments.TestArguments(options), self, TimeProvider.System.GetUtcNow());

            IReadOnlyList<CockpitStatus> Living() => CockpitStatusStore.ReadAll(cockpits, CockpitStatusStore.IsAlive, deleteDead: false);

            var actions = new UpdateInstallActions(
                ChangeState: change => UpdateStateStore.TryChange(paths, change, out var result) ? result : null,
                Living: Living,
                WriteRestore: file => UpdateRestoreStore.TryChange(paths, _ => file),
                DeleteRestore: () => UpdateRestoreStore.Delete(paths),
                CopyHelper: (from, to) => UpdateHelperCopy.EnsureCopy(from, to),   // inhaltsgleiche (auch laufende) Kopie bleibt
                StartHelper: (exe, args) => StartHelper(paths, exe, args),
                Notify: notify,
                SendClose: () => SendClose(Living(), self),
                CloseSelf: closeSelf,
                Log: log.Info);
            return UpdateInstallSequence.Run(input, actions);
        }
        catch (Exception ex)
        {
            log.Warn($"Update: Installation nicht ausgelöst ({ex.GetType().Name}).");   // de: Protokoll
            return false;
        }
    }

    /// <summary>Startet das Hilfsprogramm losgelöst; Ausgaben nach <c>helper\run-‹Unix-ms›.out</c> und <c>.err</c>.</summary>
    private static UpdateProcessRef StartHelper(UpdatePaths paths, string exe, IReadOnlyList<string> args)
    {
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string name && entry.Value is string value) environment[name] = value;
        using var run = DetachedProcess.Start(exe, WindowsCommandLine.Build(exe, args), paths.HelperFolder, environment,
            Path.Combine(paths.HelperFolder, $"run-{stamp}.out"), Path.Combine(paths.HelperFolder, $"run-{stamp}.err"));
        var started = new DateTimeOffset(run.CreatedUtcTicks, TimeSpan.Zero).ToUnixTimeMilliseconds();
        return new UpdateProcessRef(run.Pid, started);
    }

    /// <summary>UpdateClose an jedes lebende Cockpit, CentralUpdateClose an die Zentrale – nie an sich selbst (das Fenster schließt
    /// über closeSelf, mit seinem Eintrag). Liefert (gesendet, fehlgeschlagen).</summary>
    private static (int Sent, int Failed) SendClose(IReadOnlyList<CockpitStatus> living, UpdateProcessRef self)
    {
        int sent = 0, failed = 0;
        foreach (var status in living)
        {
            if (self.IsSame(status.Pid, status.Started)) continue;
            var command = string.Equals(status.Kind, CockpitStatusKinds.Central, StringComparison.Ordinal)
                ? CentralCommand.CentralUpdateClose
                : CentralCommand.UpdateClose;
            if (CentralChannel.Send(status.Hwnd, status.Pid, command)) sent++; else failed++;
        }
        return (sent, failed);
    }
}
