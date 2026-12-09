// PreviewWindow.xaml.cs – Vorschaufenster: ein abgedockter Vorschau-Reiter in einem eigenen Fenster (WebView2 mit
//                         preview.html), eigener Router nach der festen Liste
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

/// <summary>Was ein Vorschaufenster vom Hauptfenster braucht. <c>Publisher</c> gehört allein diesem
/// Fenster (Umfang <see cref="PublisherScope.PreviewWindow"/>; nie der des Hauptfensters, der dem Tracker die Hinweise
/// nimmt); ohne Tracker null. <c>ShowInMain</c> = MainWindow.ShowInMain, <c>Dock</c> = MainWindow.DockPreview, beide auf
/// dem UI-Thread, über den Dispatcher gerufen und ohne Wurf. <c>ShowArtifact</c> =
/// MainWindow.ShowArtifactLinkFromSideWindow für Artefakt-Links aus open-link (LinkOpener), null = wie Stufe A.</summary>
internal sealed record PreviewWindowContext(
    FileActions Files, PreviewService Preview, GitService? Git, AgentTracker? Tracker, TrackerPublisher? Publisher, FileLog Log,
    Action<ShowInMainMessage, IBridgeSink> ShowInMain,
    Action<PreviewWindow, PreviewViewState> Dock,
    string Folder,
    Func<string, bool>? ShowArtifact = null);

public partial class PreviewWindow : SideWindow
{
    private readonly PreviewWindowEntry _entry;
    private readonly PreviewWindowContext _context;
    private readonly PreviewWindowGate _gate;
    private bool _announced;                  // der erste Handschlag ist gelaufen
    private string? _gitJson;                 // zuletzt über SendGit gemeldeter git-Stand
    private PreviewRevealRequest? _reveal;    // zuletzt gesendetes preview-reveal

    /// <param name="entry">Reiter vom Abdocken (Kennung nach CockpitOrigin.PreviewPage, Pfad nicht leer).</param>
    /// <param name="slot">Platznummer (PreviewWindowPlacement, kleinste freie unter den offenen Vorschaufenstern; ≥ 0).</param>
    /// <param name="config">Konfiguration für Thema und config-Nachricht; DevTools gilt hier nie.</param>
    /// <param name="placement">Platz aus PreviewWindowPlacement.Choose (Pixel wie WindowPlacement, samt „maximiert“).</param>
    /// <param name="context">Dienste und Rückrufe des Hauptfensters.</param>
    internal PreviewWindow(PreviewWindowEntry entry, int slot, CockpitConfig config, WindowPlacement placement,
                           PreviewWindowContext context)
        : base(Options(entry, slot, config, placement, context))
    {
        _entry = entry;
        _gate = new PreviewWindowGate(entry.Tab);
        _context = context;
        Slot = slot;
        InitializeComponent();
        Title = HostTexts.PreviewWindowTitle(entry.Path, context.Folder);
        InitializeWebView(WebViewContainer);
    }

    /// <summary>Prüfungen in der bisherigen Reihenfolge (vor jedem Fenster), dann die Werte für den Rahmen.</summary>
    private static SideWindowOptions Options(PreviewWindowEntry entry, int slot, CockpitConfig config, WindowPlacement placement,
                                             PreviewWindowContext context)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Files);
        ArgumentNullException.ThrowIfNull(context.Preview);
        ArgumentNullException.ThrowIfNull(context.Log);
        ArgumentNullException.ThrowIfNull(context.ShowInMain);
        ArgumentNullException.ThrowIfNull(context.Dock);
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        if (string.IsNullOrWhiteSpace(entry.Path)) throw new ArgumentException("Ein Vorschaufenster braucht einen Pfad.", nameof(entry));
        var startPage = CockpitOrigin.PreviewPage(entry.Tab);   // prüft die Kennung (wirft vor jedem Fenster)
        return new SideWindowOptions(context.Log, $"Vorschaufenster {entry.Tab}: ", startPage, config, placement,
                                     WindowPlacementStore.DefaultPreviewWindowPath, MaximizeRequested: placement.Maximized,
                                     ClosedLine: null);
    }

    /// <summary>Kennung des Reiters (<c>p‹n›</c> der Hauptseite; bleibt beim Ab- und Andocken).</summary>
    internal string Tab => _entry.Tab;

    /// <summary>Eintrag vom Abdocken (Kennung, Pfad, Art, Ansicht); ändert sich nie.</summary>
    internal PreviewWindowEntry Entry => _entry;

    /// <summary>Platznummer (PreviewWindowPlacement), vom Hauptfenster gewählt.</summary>
    internal int Slot { get; }

    /// <summary><see cref="MarkDocked"/> gesetzt: Closed schließt den Reiter nicht, der Router verwirft alles außer log.</summary>
    internal bool Docked => _gate.Docked;

    /// <summary>Das Fenster schloss nach einem eigenen Fehler vor seinem ersten Handschlag (WebView2 nicht eingerichtet,
    /// Seite nicht geladen): Das Hauptfenster dockt den Reiter zurück, statt ihn zu schließen.</summary>
    internal bool FailedBeforeReady => ClosedAfterError && !_announced;

    /// <summary>Seite bereit für Nachrichten des Hosts: Handschlag gelaufen, Fenster offen, nicht angedockt.</summary>
    private bool PageReady => !IsClosed && Ready && !Docked && Sink is not null;

    // ── Vom Hauptfenster ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Der Reiter ist wieder angedockt (das Hauptfenster vor preview-docked an seine Seite): ab jetzt verwirft der
    /// Router alles außer log, und Closed schließt den Reiter nicht. Mehrfach aufrufbar; schreibt nichts ins Protokoll.</summary>
    internal void MarkDocked() => _gate.MarkDocked();

    /// <summary>Datei des Reiters zeigen: nach vorn holen,
    /// das preview-reveal für die ganze Lebensdauer merken und bei bereiter Seite sofort senden, sonst im nächsten
    /// Handschlag. Eine andere Kennung als die eigene wird verworfen. Wirft nie.</summary>
    internal void Reveal(PreviewRevealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (IsClosed || Docked) return;
        if (!string.Equals(request.Tab, Tab, StringComparison.Ordinal))
        {
            Log.Warn($"{LogPrefix}preview-reveal für einen anderen Reiter verworfen.");
            return;
        }
        BringToFront();
        _reveal = request;
        Send("preview-reveal", HostMessages.PreviewReveal(request));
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

    /// <summary>git-Stand des Hauptfensters (HostMessages.Git): merken für jeden Handschlag, bei bereiter Seite sofort
    /// senden. Wirft nie.</summary>
    internal void SendGit(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (IsClosed) return;
        _gitJson = json;
        Send("git", json);
    }

    /// <summary>Ein Takt des Agenten-Takts (nach AgentTracker.Poll im Hauptfenster): files aus dem eigenen Publisher, nur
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

    /// <summary>Handschlag auf preview-ready (Kopf): config, preview-init, git, files, das letzte preview-reveal, dann Ready.</summary>
    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        sink.Send(HostMessages.Config(Config));
        sink.Send(HostMessages.PreviewInit(_entry));   // vor preview-reveal, preview und preview-image (sonst verwirft die Seite)
        if (_gitJson is { } git)
            sink.Send(git);
        if (_context.Publisher is { } publisher)
        {
            foreach (var json in publisher.PageLoaded())
                sink.Send(json);
        }
        if (_reveal is { } reveal)
            sink.Send(HostMessages.PreviewReveal(reveal));
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        _announced = true;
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

    /// <summary>„Gegen HEAD“ neu, Fokus aus dem Nichts in die Vorschau (nur bei bereiter Seite).</summary>
    private protected override void AfterActivated() => Send("focus", HostMessages.Focus());

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message)
    {
        // Erst „angedockt“ (alles außer log), dann die feste Liste für den eigenen Reiter (PreviewWindowGate, Core).
        if (!_gate.Accepts(message, out var reason))
        {
            Ignore(WebMessageParser.TypeName(message), reason);
            return;
        }
        switch (message)
        {
            case PreviewReadyMessage:
                SendHandshake();
                break;
            case PreviewOpenMessage open:
                WithReply(reply => _context.Preview.Open(Tab, open.Path, reply));
                break;
            case PreviewImageRequest image:
                WithReply(reply => _context.Preview.RequestImage(Tab, image.Id, image.Path, reply));
                break;
            case PreviewCloseMessage:
                // Für den eigenen Reiter heißt das „Fenster schließen“; den Eintrag schließt das Hauptfenster in Closed.
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                break;
            case PreviewDockMessage dock:
                // Über den Dispatcher, nicht im Ereignis des WebView2: Das Hauptfenster wartet auf das Loslassen der
                // Eingabetaste, dockt an (MarkDocked) und schließt dieses Fenster. Ist es bis dahin angedockt, verworfen
                // wie im Router.
                var state = dock.State;
                Dispatcher.BeginInvoke(new Action(() => Guarded("Andocken", () => // de: Protokoll
                {
                    if (Docked)
                    {
                        Ignore("preview-dock", PreviewWindowGate.DockedReason);
                        return;
                    }
                    _context.Dock(this, state);
                })));
                break;
            case FileChangesRequest changes:
                WithReply(reply => reply.Send(PreviewReplies.FileChanges(_context.Tracker, changes.Path)));
                break;
            case GitDiffRequest diff:
                WithReply(reply => PreviewReplies.GitDiff(_context.Git, diff.Path, reply, Log));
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
            case OpenLinkMessage link:
                // Wie im Hauptfenster (LinkOpener: UrlPolicy, Start nach dem Loslassen der Eingabetaste im Hintergrund).
                WithReply(reply => LinkOpener.Open(link.Uri, _context.Files, reply, Log, _context.ShowArtifact));   // Stufe B: Artefakt-Links
                break;
            case ClipboardWriteMessage write:
                ClipboardAccess.SetText(write.Text, Log);
                break;
            case LogMessage js:
                JsLog.Write(Log, $"js (Vorschaufenster {Tab}): ", js);   // Kennung geprüft
                break;
            case ShowInMainMessage show:
                // Über den Dispatcher: Das Hauptfenster kommt nach vorn, nicht im
                // Ereignis dieses WebView2. Die Senke der Seite von jetzt ist vorher gebunden.
                WithReply(reply => Dispatcher.BeginInvoke(new Action(() => Guarded("show-in-main", () => _context.ShowInMain(show, reply)))));
                break;
            case CommandMessage { Name: "close" }:
                // Strg+W und Alt+F4 der Seite; über den Dispatcher, weil Schließen das WebView2 abbaut.
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                break;
        }
    }
}
