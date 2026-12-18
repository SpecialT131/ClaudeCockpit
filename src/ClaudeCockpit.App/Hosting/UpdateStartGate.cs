// UpdateStartGate.cs – Startsperre während der Installation eines Updates
// Stand: 2026-12-17
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App.Hosting;

internal static class UpdateStartGate
{
    /// <summary>Tag des Hinweises (nur dieser Prozess, Gruppe = Prozessnummer).</summary>
    private const string ToastTag = "update-start-diverted";

    /// <summary>true: ein Update wird installiert, der Start ist in die Liste eingetragen und die App beendet sich; false: normal
    /// starten. Wirft nie.</summary>
    public static bool TryDivert(string[] args, string currentDirectory, FileLog log)
    {
        try
        {
            LaunchOptions options;
            try
            {
                options = LaunchOptions.Parse(args, currentDirectory);
            }
            catch (LaunchOptionsException)
            {
                return false;   // StartupState.Prepare liest die Optionen erneut und zeigt die Meldung
            }
            var paths = UpdatePaths.For(options.UpdateData, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (!Mutex.TryOpenExisting(paths.UpdatingMutexName, out var updating)) return false;
            updating.Dispose();

            var key = "start-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)
                      + "-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            var entry = new UpdateRestoreEntry(key, UpdateRestoreKind.Start, currentDirectory, StartArgs: args.ToArray());
            var added = UpdateRestoreStore.TryChange(paths, current =>
                new UpdateRestoreFile([.. current?.Entries ?? [], entry], current?.TriggerTestArgs ?? []));
            if (!added)
            {
                log.Warn("Update läuft: Start nicht in die Wiederöffnen-Liste eingetragen; das Cockpit startet normal.");   // de: Protokoll
                return false;
            }
            log.Info("Update läuft: Start in die Wiederöffnen-Liste eingetragen; das Cockpit öffnet nach dem Setup von selbst.");   // de: Protokoll
            Notify(options, log);
            App.ShutdownRequested = true;
            var app = Application.Current;
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => app.Shutdown(0)));
            return true;
        }
        catch (Exception ex)
        {
            log.Warn($"Update läuft: Startsperre gescheitert ({ex.GetType().Name}); das Cockpit startet normal.");   // de: Protokoll
            return false;
        }
    }

    /// <summary>Hinweis „wird gerade aktualisiert“, nur mit <c>notifications.windows</c> (config.json nur gelesen; jeder Lesefehler =
    /// aus), sonst nur das Protokoll. Wirft nie.</summary>
    private static void Notify(LaunchOptions options, FileLog log)
    {
        try
        {
            var config = ConfigStore.Load(StartupState.ConfigPath).Config;
            if (!config.NotificationsWindows) return;
            using var _ = UiText.Use(StartupState.LanguageOf(options, config));
            var texts = UpdateTexts.Current;
            using var toasts = new ToastService(log, Application.Current.Dispatcher, Environment.ProcessId, enabled: true);
            toasts.Show(new ToastContent(ToastTag, texts.StartDivertedTitle, texts.StartDivertedBody, ""));
        }
        catch (Exception ex)
        {
            log.Warn($"Update läuft: Hinweis nicht gezeigt ({ex.GetType().Name}).");   // de: Protokoll
        }
    }
}
