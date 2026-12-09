// ArtifactWindow.xaml.cs – Fenster der abgedockten Anzeige claude.ai: Rahmen und Router der Kopfseite artifact-window.html
// Stand: 2026-12-06
using System.Windows.Controls;
using System.Windows.Input;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

internal sealed record ArtifactWindowContext(
    FileLog Log, Func<ArtifactViewStatus> Status, Func<nint> ViewHandle,
    Action<ArtifactWindow>? Dock, Action<ArtifactWindow, IBridgeSink> Browser, Action<ArtifactWindow> Reload,
    Action<ArtifactWindow> Consent, string Folder, string PlacementPath,
    Func<ArtifactTabsView>? Tabs = null, Action<ArtifactWindow, ArtifactTabMessage>? Tab = null);

public partial class ArtifactWindow : SideWindow
{
    private const string WindowPrefix = "Fenster der Anzeige claude.ai: ";   // Vorsatz der Protokollzeilen (Rahmen) // de: Protokoll
    private const string CentralWindowPrefix = "Zentrale: " + WindowPrefix;  // dasselbe in der Zentrale // de: Protokoll
    private const string CentralFragment = "#central";   // Kopfseite ohne Andocken
    private const string NoDockReason = "ohne Andocken im Fenster der Zentrale"; // de: Protokoll
    private const string NoTabsReason = "Reiter nur im Fenster der Zentrale";        // de: Protokoll
    private const string NotHeadReason = "nicht aus der Kopfseite der Reiter";       // Aktion einer anderen Tür // de: Protokoll

    private readonly ArtifactWindowContext _context;
    private bool _announced;   // der erste Handschlag ist gelaufen

    /// <summary>Die Kopfseite ist nach einem Absturz des gemeinsamen Browserprozesses neu aufgebaut. Nur UI-Thread.</summary>
    internal event Action<ArtifactWindow>? HeadRebuilt;

    /// <param name="config">Konfiguration für Thema und config-Nachricht; DevTools gilt hier nie.</param>
    /// <param name="placement">Platz aus ArtifactWindowPlacement.Choose (Pixel wie WindowPlacement, samt „maximiert“).</param>
    /// <param name="context">Rückrufe und Stand des Hauptfensters.</param>
    internal ArtifactWindow(CockpitConfig config, WindowPlacement placement, ArtifactWindowContext context)
        : base(Options(config, placement, context))
    {
        _context = context;
        InitializeComponent();
        Title = HostTexts.ArtifactWindowTitle(context.Folder);
        // Reiter: die Kopfseite füllt beide Zeilen (Reiterleiste und Zustandsfläche); die Steuerelemente der
        // Reiter liegen in der zweiten Zeile darüber.
        if (context.Tabs is not null)
            Grid.SetRowSpan(HeadContainer, 2);
        InitializeWebView(HeadContainer);
        HeadContainer.PreviewKeyDown += OnHeadPreviewKeyDown;
    }

    /// <summary>Prüfungen (vor jedem Fenster), dann die Werte für den Rahmen.</summary>
    private static SideWindowOptions Options(CockpitConfig config, WindowPlacement placement, ArtifactWindowContext context)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Log);
        ArgumentNullException.ThrowIfNull(context.Status);
        ArgumentNullException.ThrowIfNull(context.ViewHandle);
        ArgumentNullException.ThrowIfNull(context.Browser);
        ArgumentNullException.ThrowIfNull(context.Reload);
        ArgumentNullException.ThrowIfNull(context.Consent);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.PlacementPath);
        if ((context.Tabs is null) != (context.Tab is null))
            throw new ArgumentException("Reiter brauchen Stand und Bedienung zusammen.", nameof(context));
        if (context.Tabs is not null && context.Dock is not null)
            throw new ArgumentException("Reiter gibt es nur im Fenster der Zentrale (ohne Andocken).", nameof(context));
        // Ohne Andocken: Kopfseite mit Fragment, Vorsatz der Zentrale; sonst unverändert wie im Cockpit.
        var central = context.Dock is null;
        return new SideWindowOptions(context.Log, central ? CentralWindowPrefix : WindowPrefix,
                                     central ? CockpitOrigin.ArtifactWindowPage + CentralFragment : CockpitOrigin.ArtifactWindowPage,
                                     config, placement, context.PlacementPath, MaximizeRequested: placement.Maximized,
                                     ClosedLine: null);
    }

    /// <summary>Das Fenster ist noch nicht zu (Closed nicht gelaufen).</summary>
    internal bool IsOpen => !IsClosed;

    /// <summary>Das Fenster schloss nach einem eigenen Fehler vor seinem ersten Handschlag (WebView2 der Kopfseite nicht
    /// eingerichtet, Seite nicht geladen): Das Hauptfenster dockt die Anzeige zurück (ArtifactWindowRules.Closed).</summary>
    internal bool FailedBeforeReady => ClosedAfterError && !_announced;

    /// <summary>Kopfseite bereit für Nachrichten des Hosts: Handschlag gelaufen, Fenster offen.</summary>
    private bool PageReady => !IsClosed && Ready && Sink is not null;

    // ── Vom Hauptfenster ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Stand der Anzeige an die Kopfseite (artifact-view; nie die Adresse), nur nach dem Handschlag; mit Reitern
    /// stattdessen artifact-tabs mit dem Stand des Besitzers. Wirft nie.</summary>
    internal void ShowStatus(ArtifactViewStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (IsClosed) return;
        if (_context.Tabs is { } tabs)
        {
            ShowTabs(tabs());
            return;
        }
        Send("artifact-view", HostMessages.ArtifactView(status));
    }

    /// <summary>Reiter an die Kopfseite (artifact-tabs; nie ein Link), nur nach dem Handschlag. Wirft nie.</summary>
    internal void ShowTabs(ArtifactTabsView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (IsClosed) return;
        Send("artifact-tabs", HostMessages.ArtifactTabs(view));
    }

    /// <summary>Neuaufbau der Kopfseite (Rahmen, SideWindow.RebuildWebViewAsync), danach <see cref="HeadRebuilt"/>, solange das
    /// Fenster offen ist. Wirft nie.</summary>
    internal new async Task RebuildWebViewAsync()
    {
        await base.RebuildWebViewAsync();
        if (IsClosed) return;
        Guarded("Nach dem Neuaufbau der Kopfseite", () => HeadRebuilt?.Invoke(this)); // de: Protokoll
    }

    /// <summary>Neue Konfiguration: Thema, bei bereiter Seite config. Wirft nie.</summary>
    internal void ApplyConfig(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (IsClosed) return;
        try
        {
            ReplaceConfig(config);
            Send("config", HostMessages.Config(config));
        }
        catch (Exception ex)
        {
            LogFailure("Übernehmen der Konfiguration", ex); // de: Protokoll
        }
    }

    /// <summary>Hinweis an die Kopfseite (banner), nur nach dem Handschlag. Wirft nie.</summary>
    internal void Banner(string level, string text)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(text);
        if (IsClosed) return;
        Send("banner", HostMessages.Banner(level, text));
    }

    /// <summary>F6 (<paramref name="shift"/> false) bzw. Umschalt+F6 in der Anzeige, nach dem Loslassen von F6:
    /// nur bei aktivem Fenster das Kopf-WebView2 fokussieren (nicht, wenn der Fokus schon darin liegt) und
    /// artifact-view-focus „head“ („Im Browser öffnen ↗“) bzw. „back“ („⇤ Andocken“) an die Kopfseite. Wirft nie.</summary>
    internal void FocusHeadAfterBackKey(bool shift)
    {
        if (IsClosed || !IsActive) return;
        try
        {
            FocusWebView();
            Send("artifact-view-focus", ArtifactViewRules.BackKeyMessage(shift, detached: true));
        }
        catch (Exception ex)
        {
            LogFailure("Fokus aus der Anzeige", ex); // de: Protokoll
        }
    }

    // ── Kopfseite ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Handschlag auf artifact-window-ready (Kopf): config, artifact-view, Ready, Protokoll.</summary>
    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        sink.Send(HostMessages.Config(Config));
        sink.Send(_context.Tabs is { } tabs ? HostMessages.ArtifactTabs(tabs()) : HostMessages.ArtifactView(_context.Status()));
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        _announced = true;
    }

    /// <summary>Nachricht an die Kopfseite, nur bei bereiter Seite; ein Fehler nur ins Protokoll.</summary>
    private void Send(string type, string json)
    {
        try
        {
            if (PageReady)
                Sink!.Send(json);
        }
        catch (Exception ex)
        {
            LogFailure($"Senden von {type}", ex); // de: Protokoll
        }
    }

    // artifact-window.html nutzt --wb-bg, kein Farbschema des Terminals: Grund wie bisher, sonst spränge er nach dem
    // Handschlag vom Petrol der Werkbank auf #0C0C0C.
    private protected override WindowBackdrop Backdrop => WindowBackdrop.Cockpit;

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message)
    {
        if (!ArtifactWindowMessages.Accepts(message))
        {
            Ignore(WebMessageParser.TypeName(message), ArtifactWindowMessages.RefusalReason(message));
            return;
        }
        switch (message)
        {
            case ArtifactWindowReadyMessage:
                SendHandshake();
                break;
            case ArtifactViewDockMessage:
                // Ohne Andocken: die Kopfseite mit #central sendet es nie; kommt es doch, eine feste Zeile je Typ.
                if (_context.Dock is not { } dock)
                {
                    Ignore(WebMessageParser.TypeName(message), NoDockReason);
                    break;
                }
                // Über den Dispatcher: Das Hauptfenster wartet auf das Loslassen der Eingabetaste und schließt dieses Fenster.
                Post("Andocken", () => dock(this)); // de: Protokoll
                break;
            case ArtifactViewReloadMessage:
                Post("Neu laden", () => _context.Reload(this));
                break;
            case ArtifactViewConsentMessage:
                Post("Weiter", () => _context.Consent(this));   // de: Protokoll
                break;
            case ArtifactViewBrowserMessage:
                WithReply(reply => _context.Browser(this, reply));
                break;
            case ArtifactTabMessage tab:
                // Reiter nur im Fenster der Zentrale und nur die Aktionen ihrer Kopfseite; sonst je Aktion eine feste Zeile
                // (die Aktion stammt aus der festen Liste des Parsers, nie ein Schlüssel).
                if (_context.Tab is not { } handler)
                {
                    Ignore($"{WebMessageParser.TypeName(message)} {tab.Action}", NoTabsReason);
                    break;
                }
                if (!ArtifactTabDoors.HeadAccepts(tab.Action))
                {
                    Ignore($"{WebMessageParser.TypeName(message)} {tab.Action}", NotHeadReason);
                    break;
                }
                // Über den Dispatcher wie „Neu laden“: Wählen legt Steuerelemente an, Schließen gibt sie frei.
                Post("Reiter", () => handler(this, tab)); // de: Protokoll
                break;
            case LogMessage js:
                JsLog.Write(Log, _context.Dock is null ? "js (Zentrale, Fenster der Anzeige claude.ai): " : "js (Fenster der Anzeige claude.ai): ", js); // de: Protokoll
                break;
        }
    }

    /// <summary>Rückruf des Hauptfensters über den Dispatcher, nicht im Ereignis des WebView2; nur, solange das Fenster offen ist.</summary>
    private void Post(string what, Action action) =>
        Dispatcher.BeginInvoke(new Action(() => Guarded(what, () =>
        {
            if (!IsClosed)
                action();
        })));

    // ── Alt+F4 im Kopf ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Alt+F4 mit dem Fokus in der Kopfseite schließt dieses Fenster wie ✕ (Kopf, „Alt+F4 im Kopf“).</summary>
    private void OnHeadPreviewKeyDown(object sender, KeyEventArgs e) => Guarded("Taste im Kopf", () =>
    {
        if (IsClosed || !IsAltF4(e)) return;
        e.Handled = true;   // erreicht weder die Seite noch den Browser
        Dispatcher.BeginInvoke(new Action(CloseQuietly));
    });

    /// <summary>F4 mit Alt allein (wie windowKeyAction der Cockpit-Seiten: ohne Strg, Umschalt und Windows-Taste).</summary>
    private static bool IsAltF4(KeyEventArgs e) =>
        (e.Key == Key.System ? e.SystemKey : e.Key) == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt;
}
