// App.xaml.cs – Einstieg des Cockpits: Protokoll, globale Fehlerhandler, Startvorbereitung, Hauptfenster
// Stand: 2026-12-17
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App;

public partial class App : Application
{
    private const string FatalCaption = "Claude Cockpit – Fehler";

    private FileLog? _log;
    private int _fatalShown;

    /// <summary>Ein Shutdown aus dem Code ist angestoßen (Kopf): kein Dialog beim Schließen. Vor jedem
    /// <see cref="Application.Shutdown()"/> dieser Klasse setzen.</summary>
    internal static volatile bool ShutdownRequested;

    /// <summary>Handle des Mutex der Zentrale bis zum Prozessende (Kopf, „Zentrale“); sonst schlösse der Finalizer es, und ein
    /// weiterer Start würde eine zweite Zentrale.</summary>
    private static IDisposable? s_centralMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var log = FileLog.Open(FileLog.DefaultFolder);
        _log = log;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        var version = VersionText.Format(typeof(App).Assembly.GetName().Version);
        log.Info($"Claude Cockpit {version} gestartet (Prozess {Environment.ProcessId}, Windows {Environment.OSVersion.Version}).");

        if (WantsUnregisterNotifications(e.Args))
        {
            ShutdownRequested = true;
            Shutdown(ToastRegistration.Unregister(log) ? 0 : 1);
            return;
        }

        // läuft gerade eine Installation, trägt die Startsperre diesen Start in die Wiederöffnen-Liste ein und
        // beendet die App, bevor sie „ClaudeCockpit.Running“ hält; scheitert sie selbst, startet das Cockpit wie immer.
        if (UpdateStartGate.TryDivert(e.Args, Environment.CurrentDirectory, log))
            return;

        CockpitMutex.Acquire(log);
        var startup = StartupState.Prepare(e.Args, log);
        // Erste Anleitung: ein Host je Prozess, gleich nach dem Start im Thread-Pool angelegt (Entscheidung Bestand/neu).
        startup.Guide = new GuideHost(startup.GuideFilePath, StartupState.ConfigPath, ProcessStartUtc(), Dispatcher, log);
        startup.Guide.Start();
        if (startup is { Mode: StartMode.Central, Options: { } options })
        {
            StartCentral(startup, options, log);
            return;
        }
        var window = new MainWindow(startup, log);
        MainWindow = window;
        window.Show();
        UiStallWatch.Start(Dispatcher, log);
    }

    /// <summary>Startzeit dieses Prozesses in UTC (Erste Anleitung, EA12); bei einem Fehler jetzt (dann gilt eine vorhandene
    /// Konfiguration als älter, also „Bestand“). Wirft nie.</summary>
    private static DateTime ProcessStartUtc()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return DateTime.UtcNow;
        }
    }

    // ── Zentrale (Kopf, „Zentrale“) ──────────────────────────────────────────────────────────────────────────

    /// <summary>Modus Central: selbst die Zentrale werden oder an die laufende weiterreichen. UI-Thread.</summary>
    private void StartCentral(StartupState startup, LaunchOptions options, FileLog log)
    {
        UseProgramDirectory(log);   // nie ein Projektordner als Arbeitsverzeichnis (Kopf)
        // CockpitsDir ist nach LaunchOptions voll qualifiziert (sonst wäre der Start schon an der Option gescheitert).
        var mutexName = CockpitStatusPaths.CentralMutexName(options.CockpitsDir);
        var mutex = TryAcquireCentral(mutexName, log, out var holder);
        if (mutex == CentralMutexState.Acquired)
        {
            OpenCentral(startup, log, holder);
            return;
        }
        // Held: eine Zentrale läuft, startet oder schließt gerade. Failed: erst die Statusdateien fragen – beides auf dem
        // Weg des Zweitstarts, der auch die Entscheidung „ohne Mutex öffnen“ trifft.
        if (mutex == CentralMutexState.Held)
            log.Info("Zentrale: Mutex belegt; suche die laufende Zentrale.");
        var command = options.PickFolder ? CentralCommand.CentralPickFolder : CentralCommand.CentralShow;
        _ = Task.Run(() => HandOffAsync(startup, mutexName, command, log));
    }

    /// <summary>Arbeitsverzeichnis des Prozesses der Zentrale auf den Programmordner:
    /// Ein Start aus einem Projektordner (etwa <c>cockpit --cockpit-start</c> in Windows Terminal) hielte ihn sonst offen, und
    /// jedes Cockpit, das die Zentrale startet, erbte ihn. Erst nach StartupState.Prepare (die Optionen sind dann
    /// vollständig). Wirft nie; ein Fehler ist nur eine Warnung.</summary>
    private static void UseProgramDirectory(FileLog log)
    {
        try
        {
            var program = StartupState.ProgramDirectory();
            if (string.Equals(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(Environment.CurrentDirectory)),
                              System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(program)),
                              StringComparison.OrdinalIgnoreCase))
                return;
            Environment.CurrentDirectory = program;
            log.Info("Zentrale: Arbeitsverzeichnis auf den Programmordner gesetzt.");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException
                                       or System.Security.SecurityException or NotSupportedException)
        {
            log.Warn($"Zentrale: Arbeitsverzeichnis nicht auf den Programmordner gesetzt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Warnung zu einer Ausnahme beim Anlegen des Mutex schon geschrieben (einmal je Prozess, nicht je Runde).</summary>
    private static int s_mutexFailureLogged;

    /// <summary>Mutex der Zentrale anlegen: Acquired (<paramref name="holder"/> hält ihn), Held (besteht schon) oder Failed
    /// (Ausnahme; einmal je Prozess eine Warnung, <paramref name="holder"/> null). Wirft nie; jeder Thread.</summary>
    private static CentralMutexState TryAcquireCentral(string mutexName, FileLog log, out IDisposable? holder)
    {
        try
        {
            holder = CentralMutex.TryAcquire(mutexName);
            return holder is null ? CentralMutexState.Held : CentralMutexState.Acquired;
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException
                                       or System.IO.IOException or ArgumentException)
        {
            holder = null;
            if (Interlocked.Exchange(ref s_mutexFailureLogged, 1) == 0)
                log.Warn($"Zentrale: Mutex nicht angelegt ({ex.GetType().Name}); suche eine laufende Zentrale in den Statusdateien.");
            return CentralMutexState.Failed;
        }
    }

    /// <summary>Fenster der Zentrale als App.MainWindow öffnen; UI-Thread.</summary>
    private void OpenCentral(StartupState startup, FileLog log, IDisposable? holder)
    {
        s_centralMutex = holder;
        if (holder is not null)
            log.Info($"Zentrale: Mutex gehalten{(startup.Options?.CockpitsDir is null ? "" : " (Prüf-Ordner)")}.");
        var window = new CentralWindow(startup, log);
        MainWindow = window;
        window.ShowByHand();
        UiStallWatch.Start(Dispatcher, log);
    }

    /// <summary>Zweitstart (Kopf): je Runde Mutex, Statusdateien und <see cref="CentralHandoff.Decide"/>, bis die Zentrale
    /// gefunden, übernommen oder aufgegeben ist; nach einem gescheiterten Weiterreichen fragt er weiter. Thread-Pool;
    /// wirft nie.</summary>
    private async Task HandOffAsync(StartupState startup, string mutexName, CentralCommand command, FileLog log)
    {
        try
        {
            var folder = startup.CockpitsFolder;
            var watch = Stopwatch.StartNew();
            var forwardFailed = false;
            while (true)
            {
                var mutex = TryAcquireCentral(mutexName, log, out var holder);
                var running = mutex == CentralMutexState.Acquired || folder is null
                    ? null
                    : CentralHandoff.FindCentral(CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false));
                switch (CentralHandoff.Decide(mutex, running, watch.Elapsed, forwardFailed))
                {
                    case CentralHandoffDecision.Start:
                        log.Info(holder is null
                            ? "Zentrale: keine laufende Zentrale gefunden; dieser Start öffnet ohne Mutex."
                            : "Zentrale: Mutex frei geworden; dieser Start übernimmt.");
                        _ = Dispatcher.BeginInvoke(new Action(() => OpenCentral(startup, log, holder)));
                        return;
                    case CentralHandoffDecision.Forward forward:
                        if (await ForwardAsync(forward, command).ConfigureAwait(false))
                        {
                            log.Info("Zentrale: läuft schon, nach vorn geholt.");
                            EndWithoutWindow(0);
                            return;
                        }
                        if (!forwardFailed)
                            log.Info("Zentrale: Befehl an die laufende Zentrale nicht angekommen; frage erneut.");
                        forwardFailed = true;
                        await Task.Delay(CentralHandoff.PollInterval).ConfigureAwait(false);
                        break;
                    case CentralHandoffDecision.GiveUp:
                        log.Info(forwardFailed
                            ? "Zentrale: läuft schon, nicht gefunden (Befehl nicht zugestellt)."
                            : "Zentrale: läuft schon, nicht gefunden.");
                        EndWithoutWindow(1);
                        return;
                    default:   // Wait: die erste Zentrale startet noch oder schließt gerade
                        await Task.Delay(CentralHandoff.PollInterval).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            log.Error($"Zentrale: Zweitstart fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            EndWithoutWindow(1);
        }
    }

    /// <summary>Weiterreichen an die laufende Zentrale: <see cref="CentralChannel.Send"/>, danach
    /// <see cref="CentralChannel.FrontWait"/> warten und prüfen, dass ihr Fenster noch dem Prozess gehört und sichtbar ist.
    /// Schließt sie gerade, ist es dann zerstört oder ausgeblendet und der Befehl verloren: false (weiterfragen).</summary>
    private static async Task<bool> ForwardAsync(CentralHandoffDecision.Forward forward, CentralCommand command)
    {
        if (!CentralChannel.Send(forward.Hwnd, forward.Pid, command)) return false;
        await Task.Delay(CentralChannel.FrontWait).ConfigureAwait(false);
        return CentralChannel.IsShown(forward.Hwnd, forward.Pid);
    }

    /// <summary>Ende ohne Fenster über den Dispatcher (jeder Thread).</summary>
    private void EndWithoutWindow(int exitCode) => Dispatcher.BeginInvoke(new Action(() =>
    {
        ShutdownRequested = true;
        Shutdown(exitCode);
    }));

    /// <summary>
    /// True, wenn die Optionen gültig sind und den Schalter „--cockpit-unregister-notifications“ tragen. Ungültige
    /// Optionen → false: StartupState.Prepare liest sie erneut und zeigt die Meldung.
    /// </summary>
    private static bool WantsUnregisterNotifications(IReadOnlyList<string> args)
    {
        try
        {
            return LaunchOptions.Parse(args, Environment.CurrentDirectory).UnregisterNotifications;
        }
        catch (LaunchOptionsException)
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        UiStallWatch.Stop();
        _log?.Info($"Claude Cockpit beendet (Exit-Code {e.ApplicationExitCode}).");
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ReportFatal(e.Exception, "auf dem UI-Thread");
        ShutdownRequested = true;
        Shutdown(1);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString());
        ReportFatal(exception, "auf einem Hintergrund-Thread");
    }

    private void ReportFatal(Exception exception, string where)
    {
        _log?.Error($"Unbehandelte Ausnahme {where}; das Cockpit wird beendet.", exception);
        if (Interlocked.Exchange(ref _fatalShown, 1) != 0)
            return;
        var text = "Im Cockpit ist ein unerwarteter Fehler aufgetreten; es wird beendet."
            + Environment.NewLine + Environment.NewLine
            + $"{exception.GetType().Name}: {exception.Message}"
            + (_log is null ? "" : Environment.NewLine + Environment.NewLine + "Einzelheiten im Protokoll:" + Environment.NewLine + _log.CurrentPath);
        MessageBox.Show(text, FatalCaption, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
