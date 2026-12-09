// MainWindow.Usage.cs – Nutzungsfenster im Hauptfenster: Reiter „Nutzung“ ab- und andocken, nach vorn holen, Fenster zu,
//                       Beenden
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    // Nur UI-Thread (Kopf).
    private UsageWindow? _usageWindow;                // höchstens eines je Cockpit
    private WindowPlacement? _sessionUsagePlacement;  // eigene Lage dieser Sitzung: nur im Prozess, null = keine
    private bool _closingUsage;                       // gesetzt in CloseUsageWindow vor dem ersten Close

    /// <summary>Das Cockpit schließt (Kopf): kein Nutzungsfenster öffnen, nicht andocken.</summary>
    private bool UsageClosing => _closingUsage || _closeState != CloseState.Open || _closed;

    /// <summary>Der Reiter „Nutzung“ ist im Nutzungsfenster (offen, nicht angedockt); für den Router der Hauptseite.</summary>
    private bool UsageDetached => _usageWindow is { Detached: true };

    // ── Abdocken ─────────────────────────────────────────────────────────────────────────────────────────────

    void IRouterWindow.UndockUsage(string? section)
    {
        try
        {
            if (UsageWindowRules.Undock(UsageClosing, UsageDetached) == UsageUndockAction.Refuse)
            {
                _log.Info($"Abdocken der Nutzung verworfen ({PreviewWindowRules.CockpitClosing}).");
                return;
            }
            // Erst nach dem Loslassen der Eingabetaste: sonst gingen ihre Wiederholungen an das neue Fenster.
            _ = WaitForEnterThenAsync("Abdocken", "nicht mehr ausgeführt", () => OpenUsageWindow(section)); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Error($"Abdocken der Nutzung nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Abdocken nach dem Warten (Kopf): offen → nach vorn; sonst Platz, Publisher, Fenster, ShowByHand, Übergabe,
    /// Protokoll, usage-docked-out. Ein Fehler nimmt die Übergabe zurück und schließt das Fenster; die Hauptseite behält
    /// ihren Reiter. Wirft nie.</summary>
    private void OpenUsageWindow(string? section)
    {
        UsageWindow? created = null;
        var transferred = false;
        try
        {
            var action = UsageWindowRules.Undock(UsageClosing, UsageDetached);
            if (action == UsageUndockAction.Refuse)
            {
                _log.Info($"Abdocken der Nutzung verworfen ({PreviewWindowRules.CockpitClosing}).");
                return;
            }
            if (action == UsageUndockAction.BringToFront && _usageWindow is { } open)
            {
                open.ShowSection(section);
                open.BringToFront();
                _usageReports?.Transfer(UsageReportService.MainPage, UsageReportService.WindowPage, null);   // Senke bleibt, kein Neubeginn
                SendUsageDockedOut();   // harmlos bei „abgedockt“; schließt den Reiter nach dem Rückfall usage-open
                _log.Info("Nutzungsfenster nach vorn geholt.");
                return;
            }
            var mainRect = WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var (placement, rule) = AgentWindowPlacement.Choose(
                _sessionUsagePlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultUsageWindowPath, _log),
                ScreenList.Query(), mainRect);
            // Ein eigener Publisher: Mit dem des Hauptfensters nähme das Fenster dem Tracker die
            // Hinweise, Drosseln und Versionen wären geteilt. Nur mit Cockpit-Hooks.
            var hooks = _startup.Hooks;
            var publisher = hooks is null
                ? null
                : new TrackerPublisher(hooks.Tracker, hooks.HooksActive, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
                                       PublisherScope.UsageWindow);
            var context = new UsageWindowContext(_files, _usageReports, publisher, _log, DockUsage, _folderName);
            created = new UsageWindow(section, _config, placement, context);
            var window = created;
            created.Closed += (_, _) => OnUsageWindowClosed(window);
            _usageWindow = created;
            created.ShowByHand();
            // Lückenlos (Kopf): Die Hauptseite schließt ihren Reiter ohne usage-close; das Fenster bekommt seine Senke im
            // Handschlag, bis dahin fallen Berichte weg.
            _usageReports?.Transfer(UsageReportService.MainPage, UsageReportService.WindowPage, null);
            transferred = true;
            _log.Info($"Nutzungsfenster geöffnet: {rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}.");
            SendUsageDockedOut();   // erst jetzt löst die Hauptseite ihren Reiter; wirft nie
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzungsfenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            // Zuerst abmelden: Dann tut Closed nichts am Reiter (PreviewWindowRules.Closed → None).
            if (created is not null && ReferenceEquals(_usageWindow, created))
                _usageWindow = null;
            if (transferred)
                TransferUsageToMainPage("Übergabe nach einem Fehler beim Öffnen"); // de: Protokoll
            if (created is not null)
            {
                try
                {
                    created.Close();
                }
                catch (Exception closeEx)
                {
                    _log.Warn($"Nutzungsfenster nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
        }
    }

    /// <summary>usage-docked-out an die Hauptseite, nur bei geladener Seite und solange das Cockpit nicht schließt. Wirft nie.</summary>
    private void SendUsageDockedOut()
    {
        try
        {
            if (UsageClosing || !_host.IsPageLoaded || _sink is not { } sink) return;
            sink.Send(HostMessages.UsageDockedOut());
        }
        catch (Exception ex)
        {
            _log.Error($"usage-docked-out nicht gesendet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Zustand „offen“ vom Fenster an die Hauptseite (Senke der Seite von jetzt; ohne Senke ohne). Wirft nie.</summary>
    private void TransferUsageToMainPage(string what)
    {
        try
        {
            _usageReports?.Transfer(UsageReportService.WindowPage, UsageReportService.MainPage, _sink?.ForPage());
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzung: {what} gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Andocken ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UsageWindowContext.Dock (UI-Thread, aus dem Router des Fensters über dessen Dispatcher): erst auf dem
    /// Thread-Pool auf das Loslassen der Eingabetaste warten, dann <see cref="DockUsageAfterWait"/>. Wirft nie.</summary>
    private void DockUsage(UsageWindow window, string? section) =>
        _ = WaitForEnterThenAsync("Andocken", "nicht mehr ausgeführt", () => DockUsageAfterWait(window, section)); // de: Protokoll

    /// <summary>Andocken nach dem Warten (UI-Thread; Kopf): <see cref="PreviewWindowRules.DockRefusal"/> zuerst, sonst
    /// MarkDocked, Übergabe an die Hauptseite, usage-docked-in, BringMainToFront, Protokoll und Close über den Dispatcher –
    /// genau einmal. Wirft nie.</summary>
    private void DockUsageAfterWait(UsageWindow window, string? section)
    {
        try
        {
            var current = ReferenceEquals(_usageWindow, window) && window.IsOpen;
            var pageLoaded = _host.IsPageLoaded && _sink is not null;
            if (PreviewWindowRules.DockRefusal(UsageClosing, current, window.Docked, current, pageLoaded) is { } refusal)
            {
                if (refusal == PreviewWindowRules.MainPageNotLoaded)
                    window.Banner("info", HostTexts.PreviewDockUnavailable);
                _log.Info($"Andocken der Nutzung verworfen ({refusal}).");
                return;
            }
            window.MarkDocked();   // vor allem Senden: ab jetzt verwirft das Fenster alles außer log
            TransferUsageToMainPage("Übergabe beim Andocken"); // de: Protokoll
            _sink!.Send(HostMessages.UsageDockedIn(section ?? window.SectionShown));
            BringMainToFront();    // aktiviert das Hauptfenster; den Fokus legt FocusAfterActivation
            _log.Info("Nutzungsfenster angedockt.");
            _ = Dispatcher.BeginInvoke(new Action(() => CloseDockedUsage(window)));
        }
        catch (Exception ex)
        {
            _log.Error($"Andocken der Nutzung fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Das angedockte Fenster schließen (Dispatcher, nach DockUsageAfterWait). Wirft nie.</summary>
    private void CloseDockedUsage(UsageWindow window)
    {
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzungsfenster nach dem Andocken nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Fenster zu und Beenden ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Closed des Nutzungsfensters (Kopf): abmelden, eigene Lage dieser Sitzung, dann nach
    /// <see cref="UsageWindowRules.Closed"/> Reiter zu (mit usage-window-closed), zurück an die Hauptseite, „mit dem Cockpit
    /// geschlossen“ oder nichts. Wirft nie.</summary>
    private void OnUsageWindowClosed(UsageWindow window)
    {
        try
        {
            var listed = ReferenceEquals(_usageWindow, window);
            if (listed)
                _usageWindow = null;
            if (!UsageClosing && window.ClosedPlacement is { } placement && !window.ClosedAfterError)
                _sessionUsagePlacement = placement;
            var mainPageLoaded = !UsageClosing && _host.IsPageLoaded && _sink is not null;
            var plan = UsageWindowRules.Closed(_closingUsage, window.Docked, listed, window.FailedBeforeReady, mainPageLoaded,
                                               window.SectionShown);
            // DockBack wie beim Andocken, aber mit dem Abschnitt vom Abdocken und ohne BringMainToFront (das Fenster war eben
            // erst aufgegangen, Windows aktiviert beim Schließen das darunter).
            if (plan.ReturnToMainPage)
                TransferUsageToMainPage("Übergabe nach einem Fehler beim Einrichten"); // de: Protokoll
            if (plan.CloseReading)
                _usageReports?.Close(UsageReportService.WindowPage);   // ✕ = usage-close des Fensters
            if (plan.MainPageMessage is { } json && _sink is { } sink)
                sink.Send(json);   // usage-docked-in bzw. usage-window-closed
            switch (plan.Action)
            {
                case PreviewWindowClosedAction.DockBack:
                    _log.Info("Nutzungsfenster nach einem Fehler beim Einrichten angedockt (Reiter bleibt offen).");
                    break;
                case PreviewWindowClosedAction.CloseTab:
                    _log.Info("Nutzungsfenster geschlossen (Reiter zu).");
                    break;
                case PreviewWindowClosedAction.WithCockpit:
                    _log.Info("Nutzungsfenster mit dem Cockpit geschlossen.");   // der Dienst hält in OnClosing an
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzungsfenster: Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Beenden (OnClosing, direkt nach ClosePreviewWindows): Merker vor dem ersten Close, dann das Fenster
    /// schließen. Wirft nie.</summary>
    private void CloseUsageWindow()
    {
        _closingUsage = true;
        if (_usageWindow is not { } window) return;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzungsfenster nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }
}
