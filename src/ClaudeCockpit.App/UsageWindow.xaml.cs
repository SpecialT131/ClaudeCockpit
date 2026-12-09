// UsageWindow.xaml.cs – Nutzungsfenster: der abgedockte Reiter „Nutzung“ in einem eigenen Fenster (WebView2 mit
//                       usage.html), eigener Router nach der festen Liste
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

/// <summary>Was das Nutzungsfenster vom Hauptfenster braucht. <c>Usage</c> = der
/// Dienst des Hauptfensters (ohne Cockpit-Hooks null); <c>Publisher</c> gehört allein diesem Fenster (Umfang
/// <see cref="PublisherScope.UsageWindow"/>; ohne Hooks null); <c>Dock</c> = MainWindow.DockUsage, auf dem UI-Thread über
/// den Dispatcher gerufen, ohne Wurf.</summary>
internal sealed record UsageWindowContext(
    FileActions Files, UsageReportService? Usage, TrackerPublisher? Publisher, FileLog Log,
    Action<UsageWindow, string?> Dock, string Folder);

public partial class UsageWindow : SideWindow
{
    private const string UsagePrefix = "Nutzungsfenster: ";   // Vorsatz der Protokollzeilen (Rahmen: LogPrefix)

    private readonly UsageWindowContext _context;
    private string _section;      // Abschnitt vom Abdocken bzw. der zuletzt verlangte (top oder context)
    private bool _docked;         // MarkDocked: ab jetzt nur noch log
    private bool _announced;      // der erste Handschlag ist gelaufen

    /// <param name="section">Abschnitt vom Abdocken (genau „top“ oder „context“; sonst „top“).</param>
    /// <param name="config">Konfiguration für Thema und config-Nachricht; DevTools gilt hier nie.</param>
    /// <param name="placement">Platz aus AgentWindowPlacement.Choose (Pixel wie WindowPlacement, samt „maximiert“).</param>
    /// <param name="context">Dienste und Rückrufe des Hauptfensters.</param>
    internal UsageWindow(string? section, CockpitConfig config, WindowPlacement placement, UsageWindowContext context)
        : base(Options(config, placement, context))
    {
        _context = context;
        _section = Section(section) ?? "top";
        InitializeComponent();
        Title = HostTexts.UsageWindowTitle(context.Folder);
        InitializeWebView(WebViewContainer);
    }

    /// <summary>Prüfungen (vor jedem Fenster), dann die Werte für den Rahmen.</summary>
    private static SideWindowOptions Options(CockpitConfig config, WindowPlacement placement, UsageWindowContext context)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Files);
        ArgumentNullException.ThrowIfNull(context.Log);
        ArgumentNullException.ThrowIfNull(context.Dock);
        return new SideWindowOptions(context.Log, UsagePrefix, CockpitOrigin.UsagePage, config, placement,
                                     WindowPlacementStore.DefaultUsageWindowPath, MaximizeRequested: placement.Maximized,
                                     ClosedLine: null);
    }

    /// <summary>Abschnitt, den das Fenster zeigt (vom Abdocken bzw. zuletzt verlangt): „top“ oder „context“.</summary>
    internal string SectionShown => _section;

    /// <summary><see cref="MarkDocked"/> gesetzt: Der Router verwirft alles außer log, Closed schließt den Reiter nicht.</summary>
    internal bool Docked => _docked;

    /// <summary>Offen und nicht angedockt: Der Reiter „Nutzung“ ist hier (für den Router der Hauptseite).</summary>
    internal bool Detached => !IsClosed && !_docked;

    /// <summary>Das Fenster ist noch nicht zu (Closed nicht gelaufen).</summary>
    internal bool IsOpen => !IsClosed;

    /// <summary>Das Fenster schloss nach einem eigenen Fehler vor seinem ersten Handschlag (WebView2 nicht eingerichtet,
    /// Seite nicht geladen): Das Hauptfenster dockt den Reiter zurück, statt ihn zu schließen (PreviewWindowRules.Closed).</summary>
    internal bool FailedBeforeReady => ClosedAfterError && !_announced;

    /// <summary>Seite bereit für Nachrichten des Hosts: Handschlag gelaufen, Fenster offen, nicht angedockt.</summary>
    private bool PageReady => !IsClosed && Ready && !_docked && Sink is not null;

    // ── Vom Hauptfenster ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Der Reiter ist wieder angedockt (das Hauptfenster vor usage-docked-in an seine Seite): ab jetzt verwirft der
    /// Router alles außer log, und an die Seite geht nichts mehr. Mehrfach aufrufbar; schreibt nichts ins Protokoll.</summary>
    internal void MarkDocked() => _docked = true;

    /// <summary>Abschnitt zeigen (die Hauptseite verlangte ihn, während der Reiter abgedockt ist): merken für jeden
    /// Handschlag und bei bereiter Seite usage-init senden. Ohne gültigen Abschnitt nichts. Wirft nie.</summary>
    internal void ShowSection(string? section)
    {
        if (IsClosed || _docked || Section(section) is not { } valid) return;
        _section = valid;
        Send("usage-init", HostMessages.UsageInit(valid));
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

    /// <summary>Ein Takt des Agenten-Takts (nach AgentTracker.Poll im Hauptfenster): usage aus dem eigenen Publisher, nur
    /// nach dem Handschlag. Wirft nie.</summary>
    internal void Tick()
    {
        try
        {
            if (!PageReady || _context.Publisher is not { } publisher) return;
            foreach (var json in publisher.Tick(IsActive, notifyDone: false))
                Sink!.Send(json);
        }
        catch (Exception ex)
        {
            LogFailure("Takt", ex);
        }
    }

    /// <summary>Hinweis an die Seite (etwa HostTexts.PreviewDockUnavailable), nur bei bereiter Seite. Wirft nie.</summary>
    internal void Banner(string level, string text)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(text);
        if (IsClosed) return;
        Send("banner", HostMessages.Banner(level, text));
    }

    // ── Seite ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Handschlag auf usage-ready (Kopf): config, usage-init, usage, Ready, dann die Senke an den Dienst.</summary>
    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        sink.Send(HostMessages.Config(Config));
        sink.Send(HostMessages.UsageInit(_section));   // vor usage-report: die Seite weiß, welchen Abschnitt sie zeigt
        if (_context.Publisher is { } publisher)
        {
            foreach (var json in publisher.PageLoaded())
                sink.Send(json);
        }
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        _announced = true;
        OpenReading(sink.ForPage());   // usage-report folgt aus dem Dienst, ohne Dienst sofort leer
    }

    /// <summary>Lesen für die Seite dieses Fensters beginnen; ohne Dienst (keine HookSession) sofort ein leerer Bericht
    /// ohne „wird nachgelesen …“.</summary>
    private void OpenReading(IBridgeSink reply)
    {
        if (UsageWindowRules.OpenWithoutService(_context.Usage is not null) is { } empty)
            reply.Send(empty);
        else
            _context.Usage!.Open(UsageReportService.WindowPage, reply);
    }

    /// <summary>Nachricht an die Seite, nur bei bereiter Seite; ein Fehler nur ins Protokoll.</summary>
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

    /// <summary>Genau „top“ oder „context“, sonst null.</summary>
    private static string? Section(string? section) => section is "top" or "context" ? section : null;

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message)
    {
        // Erst „angedockt“ (alles außer log), dann die feste Liste (UsageWindowMessages, Core).
        if (!UsageWindowMessages.Accepts(message, _docked, out var reason))
        {
            Ignore(WebMessageParser.TypeName(message), reason);
            return;
        }
        switch (message)
        {
            case UsageReadyMessage:
                SendHandshake();
                break;
            case UsageOpenMessage:
                WithReply(OpenReading);
                break;
            case UsageCloseMessage:
                _context.Usage?.Close(UsageReportService.WindowPage);
                break;
            case UsageDockMessage dock:
                // Über den Dispatcher, nicht im Ereignis des WebView2: Das Hauptfenster wartet auf das Loslassen der
                // Eingabetaste, dockt an (MarkDocked) und schließt dieses Fenster. Ist es bis dahin angedockt, verworfen.
                var section = dock.Section;
                Dispatcher.BeginInvoke(new Action(() => Guarded("Andocken", () => // de: Protokoll
                {
                    if (_docked)
                    {
                        Ignore("usage-dock", UsageWindowMessages.DockedReason);
                        return;
                    }
                    _context.Dock(this, section);
                })));
                break;
            case OpenFileMessage open:
                WithReply(reply => _context.Files.OpenInEditor(open.Path, open.Line, open.Column, reply));
                break;
            case RevealFileMessage reveal:
                WithReply(reply => _context.Files.Reveal(reveal.Path, reply));
                break;
            case EditorChosenMessage chosen:
                WithReply(reply => _context.Files.EditorChosen(chosen.Request, chosen.Choice, reply));
                break;
            case ClipboardWriteMessage write:
                ClipboardAccess.SetText(write.Text, Log);
                break;
            case LogMessage js:
                JsLog.Write(Log, "js (Nutzungsfenster): ", js);
                break;
            case CommandMessage { Name: "close" }:
                // Strg+W und Alt+F4 der Seite; über den Dispatcher, weil Schließen das WebView2 abbaut. Wie ✕: Reiter zu.
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                break;
        }
    }
}
