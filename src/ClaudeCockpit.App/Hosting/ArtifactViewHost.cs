// ArtifactViewHost.cs – richtet das WebView2 der Anzeige claude.ai ein: abgeschottet, ohne Verbindung zum Cockpit
// Stand: 2026-12-06
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App.Hosting;

internal sealed class ArtifactViewHost
{
    private readonly WebView2 _control;
    private readonly string _dataFolder;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly Action<string> _openInBrowser;
    private CoreWebView2? _core;
    private bool _closed;
    /// <summary><see cref="InitializeAsync"/> wartet auf <c>EnsureCoreWebView2Async</c>: <see cref="Close"/> schiebt die
    /// Freigabe bis zu dessen Ende auf (Kopf, „Close“).</summary>
    private bool _initializing;
    /// <summary>Letzter Artefakt-Link aus <see cref="Navigate"/> (normalisiert), für <see cref="Reload"/>.</summary>
    private string? _url;
    /// <summary>Seit <see cref="Navigate"/> bzw. <see cref="Reload"/> ist weder Loaded noch Failed gemeldet.</summary>
    private bool _awaitingLoad;
    /// <summary>Die eigene Navigation (Kopf, „Laden“); null, solange sie noch nicht begonnen hat.</summary>
    private ulong? _ownNavigation;
    /// <summary>Die Politik hat die eigene Navigation mit dieser Kennung gestoppt (Kopf, „Laden“).</summary>
    private ulong? _stoppedNavigation;
    /// <summary>Failed("crashed") ist seit dem letzten Navigate gemeldet.</summary>
    private bool _crashReported;
    /// <summary><see cref="InitializeAsync"/> wurde schon aufgerufen (nur einmal je Steuerelement).</summary>
    private bool _initStarted;
    /// <summary>Zuletzt gesetztes Speicherziel (<see cref="SetMemoryTarget"/>); null = nie gesetzt (Normal des WebView2).</summary>
    private bool? _memoryLow;

    /// <param name="control">Neues WPF-WebView2 ohne <c>Source</c> (sonst <see cref="ArgumentException"/>).</param>
    /// <param name="dataFolder">Datenordner der Anzeige (vollständiger Pfad), gegen den die Prüfung vergleicht.</param>
    /// <param name="openInBrowser">Weg nach außen: öffnet eine Adresse über UrlPolicy und HeldKeys im Standardbrowser
    /// (Rückruf des Hosts); läuft auf dem UI-Thread im Ereignis und darf nicht blockieren.</param>
    public ArtifactViewHost(WebView2 control, string dataFolder, Dispatcher dispatcher, FileLog log, Action<string> openInBrowser)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataFolder);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(openInBrowser);
        if (control.Source is not null)
            throw new ArgumentException("Das Steuerelement der Anzeige darf keine Adresse tragen; es lädt nur über Navigate.", nameof(control));
        _control = control;
        _dataFolder = dataFolder;
        _dispatcher = dispatcher;
        _log = log;
        _openInBrowser = openInBrowser;
    }

    /// <summary>Die eigene Navigation ist geladen (einmal je <see cref="Navigate"/>; Kopf, „Laden“).</summary>
    public event Action? Loaded;

    /// <summary>Fehler mit Grund <c>load-failed</c> oder <c>crashed</c> (<see cref="ArtifactViewReasons"/>).</summary>
    public event Action<string>? Failed;

    /// <summary>F6 (false) bzw. Umschalt+F6 (true) in der Anzeige.</summary>
    public event Action<bool>? BackKey;

    /// <summary>Fenster des WPF-WebView2 (für Fokusabfragen und die Lage über der Hauptseite); 0 nach <see cref="Close"/>
    /// oder vor dem Anlegen des Fensters.</summary>
    public nint Handle => _closed ? 0 : _control.Handle;

    /// <summary>
    /// Holt die Umgebung der Anzeige, richtet das WebView2 ein und prüft es (Kopf); navigiert nicht. Bei einem Ergebnis
    /// außer <see cref="ArtifactViewGuardResult.Ok"/> ist das Steuerelement freigegeben.
    /// </summary>
    /// <exception cref="WebView2RuntimeNotFoundException">wenn die WebView2-Runtime fehlt.</exception>
    /// <exception cref="ObjectDisposedException">wenn <see cref="Close"/> vor oder während des Einrichtens kam.</exception>
    /// <exception cref="InvalidOperationException">beim zweiten Aufruf (je Steuerelement nur einmal).</exception>
    public async Task<ArtifactViewGuardResult> InitializeAsync()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        // Nur einmal je Steuerelement: Ein zweiter Aufruf meldete alle Handler doppelt an – ein Klick
        // öffnete zwei Browser-Tabs, ein Download zwei Dialoge. Für einen neuen Versuch legt der Aufrufer ein neues
        // Steuerelement mit neuem Host an.
        if (_initStarted)
            throw new InvalidOperationException("InitializeAsync läuft je Anzeige nur einmal.");
        _initStarted = true;

        // Das Einrichten zählt für ArtifactViewEnvironment.ShutdownAsync mit, vom Holen der Umgebung
        // bis zum Ende von EnsureCoreWebView2Async.
        ArtifactViewEnvironment.BeginStart();
        CoreWebView2Environment? environment = null;
        var browserStarted = false;
        try
        {
            environment = await ArtifactViewEnvironment.GetAsync(_dataFolder, _log);
            ObjectDisposedException.ThrowIf(_closed, this);
            if (!IsUntouched())
            {
                _log.Warn("Anzeige claude.ai: Steuerelement nicht unberührt.");
                _log.Warn($"Anzeige claude.ai: gesperrt ({BlockedText(ArtifactViewGuardResult.Unreadable)}).");
                Close();
                return ArtifactViewGuardResult.Unreadable;
            }
            _initializing = true;
            try
            {
                await _control.EnsureCoreWebView2Async(environment);
                browserStarted = true;
            }
            finally
            {
                _initializing = false;
                if (_closed) DisposeControl();   // Close kam während des Einrichtens: jetzt freigeben (Kopf, „Close“)
            }
        }
        finally
        {
            ArtifactViewEnvironment.EndStart(environment, browserStarted);
        }
        ObjectDisposedException.ThrowIf(_closed, this);

        var core = _control.CoreWebView2;
        var result = ApplySettingsAndCheck(core);
        if (result != ArtifactViewGuardResult.Ok)
        {
            _log.Warn($"Anzeige claude.ai: gesperrt ({BlockedText(result)}).");
            Close();
            return result;
        }

        // Methoden statt Lambdas: Close meldet genau diese Handler wieder ab.
        core.NavigationStarting += HandleNavigationStarting;
        core.NavigationCompleted += HandleNavigationCompleted;
        core.NewWindowRequested += HandleNewWindowRequested;
        core.LaunchingExternalUriScheme += HandleLaunchingExternalUriScheme;
        core.DownloadStarting += HandleDownloadStarting;
        core.PermissionRequested += HandlePermissionRequested;
        core.BasicAuthenticationRequested += HandleBasicAuthenticationRequested;
        core.ProcessFailed += HandleProcessFailed;
        _control.PreviewKeyDown += HandlePreviewKeyDown;
        _core = core;
        return ArtifactViewGuardResult.Ok;
    }

    /// <summary>
    /// Lädt den Artefakt-Link <paramref name="url"/> (normalisiert; Kopf, „Navigation“ und „Laden“). Nach
    /// <see cref="Close"/> wirkungslos.
    /// </summary>
    /// <exception cref="ArgumentException">wenn <paramref name="url"/> kein Artefakt-Link von https://claude.ai ist.</exception>
    /// <exception cref="InvalidOperationException">vor fertigem <see cref="InitializeAsync"/>.</exception>
    public void Navigate(string url)
    {
        if (_closed) return;
        if (!ArtifactLinks.TryNormalize(url, out var link))
            throw new ArgumentException("Die Anzeige lädt nur Artefakt-Links von https://claude.ai.", nameof(url));
        var core = _core ?? throw new InvalidOperationException("Die Anzeige ist nicht eingerichtet.");
        _url = link;
        StartOwnNavigation(core, link);
    }

    /// <summary>Lädt den letzten Artefakt-Link neu (Kopf, „Absturz“); ohne vorheriges <see cref="Navigate"/> und nach
    /// <see cref="Close"/> wirkungslos.</summary>
    public void Reload()
    {
        if (_closed || _core is not { } core || _url is not { } link) return;
        StartOwnNavigation(core, link);
    }

    /// <summary>Speicherziel des WebView2 (Kopf, „Speicherziel“): <paramref name="low"/> = verdeckter Reiter oder minimiertes
    /// Fenster (Low), sonst Normal. Nur bei einer Änderung; vor fertigem <see cref="InitializeAsync"/> und nach
    /// <see cref="Close"/> ohne Wirkung. Wirft nie (ein Fehler nur mit Typ ins Protokoll).</summary>
    public void SetMemoryTarget(bool low)
    {
        if (_closed || _core is not { } core || _memoryLow == low) return;
        try
        {
            core.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
            _memoryLow = low;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ObjectDisposedException)
        {
            _log.Warn($"Anzeige claude.ai: Speicherziel nicht gesetzt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Löscht alle Daten des Profils der Anzeige.</summary>
    /// <exception cref="ObjectDisposedException">nach <see cref="Close"/>.</exception>
    /// <exception cref="InvalidOperationException">vor fertigem <see cref="InitializeAsync"/>.</exception>
    public Task ClearDataAsync()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var core = _core ?? throw new InvalidOperationException("Die Anzeige ist nicht eingerichtet.");
        return core.Profile.ClearBrowsingDataAsync();
    }

    /// <summary>
    /// Gibt das Steuerelement frei (Kopf, „Close“): Handler ab, Ereignisse leer, WebView2 frei – während
    /// <c>EnsureCoreWebView2Async</c> erst nach dessen Ende. Mehrfach aufrufbar; wirft nie.
    /// </summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        Loaded = null;
        Failed = null;
        BackKey = null;
        _awaitingLoad = false;
        _ownNavigation = null;

        try
        {
            _control.PreviewKeyDown -= HandlePreviewKeyDown;
        }
        catch (Exception ex)
        {
            _log.Warn($"Anzeige claude.ai: Tastenhandler nicht abgemeldet ({ex.GetType().Name}).");
        }

        if (_core is { } core)
        {
            _core = null;
            try
            {
                core.NavigationStarting -= HandleNavigationStarting;
                core.NavigationCompleted -= HandleNavigationCompleted;
                core.NewWindowRequested -= HandleNewWindowRequested;
                core.LaunchingExternalUriScheme -= HandleLaunchingExternalUriScheme;
                core.DownloadStarting -= HandleDownloadStarting;
                core.PermissionRequested -= HandlePermissionRequested;
                core.BasicAuthenticationRequested -= HandleBasicAuthenticationRequested;
                core.ProcessFailed -= HandleProcessFailed;
            }
            catch (Exception ex)
            {
                _log.Warn($"Anzeige claude.ai: Handler des WebView2 nicht abgemeldet ({ex.GetType().Name}).");
            }
        }

        // Läuft EnsureCoreWebView2Async noch, gibt InitializeAsync das WebView2 nach dessen Ende frei (Kopf, „Close“).
        if (!_initializing) DisposeControl();
    }

    /// <summary>
    /// Unmittelbar vor EnsureCoreWebView2Async: Das Steuerelement trägt keine Adresse und ist nicht schon
    /// eingerichtet. Laut Doku des WPF-WebView2 stößt das Setzen der Adresse ein eigenes Einrichten mit einer
    /// Standardumgebung an – ohne geleerte Variablen, ohne Prüfung, ohne Handler, und es navigierte gleich danach. Eigene
    /// Erstellungseigenschaften des Aufrufers stoßen nichts an; die übergebene Umgebung geht ihnen laut derselben Doku vor.
    /// </summary>
    private bool IsUntouched()
    {
        try
        {
            return _control.Source is null && _control.CoreWebView2 is null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private ArtifactViewGuardResult ApplySettingsAndCheck(CoreWebView2 core)
    {
        try
        {
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreHostObjectsAllowed = false;
            settings.IsWebMessageEnabled = false;
            // SmartScreen, Kennwörter speichern und Autofill aus: kein Netzverkehr des Cockpits zu Microsoft, keine
            // Kennwörter im Datenordner.
            settings.IsReputationCheckingRequired = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            // Browser-Kürzel und Kontextmenü bleiben an (Editoren von claude.ai); F6 nimmt PreviewKeyDown vorher weg.
            settings.AreBrowserAcceleratorKeysEnabled = true;
            settings.AreDefaultContextMenusEnabled = true;

            var folder = core.Environment.UserDataFolder;
            var commandLine = ProcessCommandLine.Read(unchecked((int)core.BrowserProcessId));
            return ArtifactViewGuard.Check(_dataFolder, folder, commandLine);
        }
        catch (Exception ex)
        {
            _log.Warn($"Anzeige claude.ai: Einrichten nicht prüfbar ({ex.GetType().Name}).");
            return ArtifactViewGuardResult.Unreadable;
        }
    }

    private static string BlockedText(ArtifactViewGuardResult result) => result switch
    {
        ArtifactViewGuardResult.DebugSwitch => "Debug-Schalter",
        ArtifactViewGuardResult.FolderMismatch => "fremder Datenordner",
        _ => "Prüfung nicht möglich",   // de: Protokoll
    };

    private void StartOwnNavigation(CoreWebView2 core, string link)
    {
        _awaitingLoad = true;
        _ownNavigation = null;
        _stoppedNavigation = null;
        _crashReported = false;
        try
        {
            core.Navigate(link);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ObjectDisposedException)
        {
            // Das WebView2 lässt sich nicht mehr bedienen (etwa nach dem Ende des Browserprozesses): neu anlegen.
            _log.Warn($"Anzeige claude.ai: Laden nicht möglich ({ex.GetType().Name}).");
            ReportCrash();
        }
    }

    // ------------------------------------------------------------------ Ereignisse des WebView2 (Kopf). Jeder Handler
    // setzt zuerst den sicheren Wert (gesperrt, abgebrochen, verweigert) und entscheidet dann; eine Ausnahme dazwischen
    // lässt ihn stehen.

    private void HandleNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e) =>
        Guard(() => OnNavigationStarting(e));

    private void HandleNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) =>
        Guard(() => OnNavigationCompleted(e));

    private void HandleNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e) =>
        Guard(() => OnNewWindowRequested(e));

    private void HandleLaunchingExternalUriScheme(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e) =>
        Guard(() => OnLaunchingExternalUriScheme(e));

    private void HandleDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e) =>
        Guard(() => OnDownloadStarting(e));

    private void HandlePermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e) =>
        Guard(() => e.State = CoreWebView2PermissionState.Deny);

    private void HandleBasicAuthenticationRequested(object? sender, CoreWebView2BasicAuthenticationRequestedEventArgs e) =>
        Guard(() => e.Cancel = true);

    private void HandleProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e) =>
        Guard(() => OnProcessFailed(e));

    private void HandlePreviewKeyDown(object sender, KeyEventArgs e) =>
        Guard(() => OnPreviewKeyDown(e));

    private void OnNavigationStarting(CoreWebView2NavigationStartingEventArgs e)
    {
        e.Cancel = true;   // erst sperren, dann prüfen
        var uri = e.Uri;
        switch (ArtifactViewPolicy.MainFrame(uri, e.IsUserInitiated))
        {
            case ArtifactNavigation.Allow:
                e.Cancel = false;
                // Die zuletzt begonnene zugelassene Navigation gilt als die eigene, bis eine geladen ist (Kopf, „Laden“).
                if (_awaitingLoad && !e.IsRedirected)
                    _ownNavigation = e.NavigationId;
                return;
            case ArtifactNavigation.Browser:
                MarkStoppedIfOwn(e);
                _log.Info("Anzeige claude.ai: Navigation an den Browser.");
                _openInBrowser(uri);
                return;
            default:
                MarkStoppedIfOwn(e);
                _log.Info("Anzeige claude.ai: Navigation abgebrochen.");
                return;
        }
    }

    /// <summary>Die Politik stoppt die eigene Navigation (dieselbe Kennung, etwa eine Umleitung durch den Server): Ihr
    /// NavigationCompleted meldet dann Failed("load-failed") statt still zu bleiben (Kopf, „Laden“).</summary>
    private void MarkStoppedIfOwn(CoreWebView2NavigationStartingEventArgs e)
    {
        if (_awaitingLoad && _ownNavigation is { } own && own == e.NavigationId)
            _stoppedNavigation = own;
    }

    private void OnNavigationCompleted(CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!_awaitingLoad || _ownNavigation != e.NavigationId) return;
        var status = e.WebErrorStatus;
        if (_stoppedNavigation == e.NavigationId)
        {
            FailOwnNavigation(status, e.HttpStatusCode);   // von der Politik gestoppt: nie auf „lädt“ hängen bleiben
            return;
        }
        if (e.IsSuccess)
        {
            EndOwnNavigation();
            Raise(() => Loaded?.Invoke());
            return;
        }
        if (status == CoreWebView2WebErrorStatus.OperationCanceled)
        {
            _ownNavigation = null;   // abgelöst: die nächste zugelassene Navigation gilt als die eigene
            return;
        }
        var http = e.HttpStatusCode;
        if (http > 0)
        {
            // Der Server hat geantwortet: Die Anzeige zeigt die Seite von claude.ai, auch deren Fehler- oder Anmeldeseite.
            EndOwnNavigation();
            _log.Info($"Anzeige claude.ai: Seite mit Fehlerstatus geladen (HTTP {http}).");
            Raise(() => Loaded?.Invoke());
            return;
        }
        FailOwnNavigation(status, http);
    }

    private void FailOwnNavigation(CoreWebView2WebErrorStatus status, int http)
    {
        EndOwnNavigation();
        _log.Warn($"Anzeige claude.ai: Seite nicht geladen ({status}, HTTP {http}).");
        Raise(() => Failed?.Invoke(ArtifactViewReasons.LoadFailed));
    }

    private void OnNewWindowRequested(CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;   // nie ein neues Fenster der Anzeige
        ToBrowserOrBlock(e.Uri, e.IsUserInitiated);
    }

    private void OnLaunchingExternalUriScheme(CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        e.Cancel = true;   // WebView2 startet nie selbst ein anderes Programm
        ToBrowserOrBlock(e.Uri, e.IsUserInitiated);
    }

    private void ToBrowserOrBlock(string uri, bool userInitiated)
    {
        if (ArtifactViewPolicy.NewWindow(uri, userInitiated) == ArtifactNavigation.Browser)
        {
            _log.Info("Anzeige claude.ai: Navigation an den Browser.");
            _openInBrowser(uri);
            return;
        }
        _log.Info("Anzeige claude.ai: Navigation abgebrochen.");
    }

    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;    // sicherer Wert zuerst: abgebrochen, bis „Speichern unter“ einen Ort liefert
        e.Handled = true;   // keine Downloadleiste
        var suggested = SuggestedName(e.ResultFilePath);
        var deferral = e.GetDeferral();
        // Der Dialog nicht im Ereignis selbst: über den Dispatcher, der Aufschub hält den Download so lange an.
        _dispatcher.BeginInvoke(new Action(() =>
        {
            var saved = false;
            try
            {
                if (_closed) return;
                var dialog = new Microsoft.Win32.SaveFileDialog { FileName = suggested, OverwritePrompt = true };
                var owner = Window.GetWindow(_control);
                var chosen = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
                if (chosen != true || _closed || string.IsNullOrEmpty(dialog.FileName)) return;
                e.ResultFilePath = dialog.FileName;
                e.Cancel = false;
                saved = true;
            }
            catch (Exception ex)
            {
                _log.Warn($"Anzeige claude.ai: Download nicht vorbereitet ({ex.GetType().Name}).");
                TrySetCancel(e);
            }
            finally
            {
                _log.Info(saved ? "Anzeige claude.ai: Download gespeichert." : "Anzeige claude.ai: Download abgebrochen.");
                try
                {
                    deferral.Complete();
                }
                catch (Exception ex)
                {
                    _log.Warn($"Anzeige claude.ai: Aufschub des Downloads nicht beendet ({ex.GetType().Name}).");
                }
            }
        }));
    }

    /// <summary>Nur der Dateiname aus dem Vorschlag des WebView2 (nie dessen Ordner); leer, wenn er sich nicht lesen
    /// lässt.</summary>
    private static string SuggestedName(string? resultFilePath)
    {
        try
        {
            return string.IsNullOrEmpty(resultFilePath) ? "" : Path.GetFileName(resultFilePath);
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    private void TrySetCancel(CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            e.Cancel = true;
        }
        catch (Exception)
        {
            // Der Download ist mit dem Steuerelement ohnehin weg.
        }
    }

    private void OnProcessFailed(CoreWebView2ProcessFailedEventArgs e)
    {
        var kind = e.ProcessFailedKind;
        var line = $"Anzeige claude.ai: Prozess gescheitert ({kind}, Grund {e.Reason}).";   // de: Protokoll
        if (kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited
                         or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive))
        {
            _log.Warn(line);   // nur ein Unterrahmen oder ein Hilfsprozess (Kopf, „Absturz“)
            return;
        }
        // Ein hängender Renderer kommt alle paar Sekunden wieder, solange er hängt: nur die erste Meldung zählt.
        if (kind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive && _crashReported) return;
        _log.Error(line);
        ReportCrash();
    }

    private void ReportCrash()
    {
        if (_crashReported) return;
        _crashReported = true;
        EndOwnNavigation();
        Raise(() => Failed?.Invoke(ArtifactViewReasons.Crashed));
    }

    private void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_closed || e.Key != Key.F6) return;
        bool shift;
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.None:
                shift = false;
                break;
            case ModifierKeys.Shift:
                shift = true;
                break;
            default:
                return;   // F6 mit Strg, Alt oder Windows-Taste gehört claude.ai
        }
        e.Handled = true;
        if (e.IsRepeat) return;   // gehaltene Taste: nur einmal zurück
        Raise(() => BackKey?.Invoke(shift));
    }

    private void EndOwnNavigation()
    {
        _awaitingLoad = false;
        _ownNavigation = null;
        _stoppedNavigation = null;
    }

    /// <summary>Meldet ein Ereignis des Hosts nach dem Ereignis des WebView2 über den Dispatcher; nach
    /// <see cref="Close"/> nicht mehr.</summary>
    private void Raise(Action raise)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closed) return;
            Guard(raise);
        }));
    }

    /// <summary>Ausnahmen der Handler beenden nie das Cockpit (Kopf, „Regeln“): nur Protokoll mit Typ.</summary>
    private void Guard(Action handler)
    {
        try
        {
            handler();
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Fehler in einem Ereignis ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
        }
    }

    /// <summary>Gibt das WebView2 frei; schließt dabei einen schon gesetzten Controller. Wirft nie.</summary>
    private void DisposeControl()
    {
        try
        {
            _control.Dispose();
        }
        catch (Exception ex)
        {
            _log.Warn($"Anzeige claude.ai: WebView2 nicht freigegeben ({ex.GetType().Name}).");
        }
    }
}
