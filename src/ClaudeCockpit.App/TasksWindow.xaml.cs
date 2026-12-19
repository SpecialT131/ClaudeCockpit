// TasksWindow.xaml.cs – Fenster „Aufgaben“: Rahmen um tasks.html mit eigenem Router nach der festen Liste; die Bedienung der
//                       Seite (Stand, Takt, Antworten, „Im Gespräch fortsetzen“) macht TasksPageHost
// Stand: 2026-12-18
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

/// <summary>Was das Fenster „Aufgaben“ vom Hauptfenster braucht. <c>Service</c> null = keine Orte der Aufgaben (ungültige
/// Prüf-Optionen); <c>Options</c> = Optionen des laufenden Cockpits für „Im Gespräch fortsetzen“ (null: nicht möglich);
/// <c>ShowArtifact</c> = MainWindow.ShowArtifactLinkFromSideWindow (Artefakt-Links aus dem Ergebnis).</summary>
internal sealed record TasksWindowContext(TasksWindowService? Service, FileActions Files, FileLog Log, string Folder,
                                          LaunchOptions? Options, Func<string, bool>? ShowArtifact);

public partial class TasksWindow : SideWindow
{
    private const string TasksPrefix = "Fenster Aufgaben: ";   // Vorsatz der Protokollzeilen (Rahmen: LogPrefix) // de: Protokoll
    private const string NoPathsReason = "keine Orte der Aufgaben"; // de: Protokoll

    private readonly TasksWindowContext _context;
    private readonly Action _onReady;
    private readonly TasksPageHost _host;   // Ablauf der Seite (Stand, Takt, Antworten)
    private readonly FailureLogGate _copyLog = new(first: 10);   // Drossel der Protokollzeile von clipboard-write

    private bool _announced;                // erster Handschlag gelaufen

    /// <param name="config">Konfiguration für Thema und config-Nachricht; DevTools gilt hier nie.</param>
    /// <param name="placement">Platz aus TasksWindowPlacement.Choose (Pixel wie WindowPlacement, samt „maximiert“).</param>
    /// <param name="context">Dienst und Rückrufe des Hauptfensters.</param>
    /// <param name="onReady">Erster Handschlag (UI-Thread, einmal); darf nicht werfen.</param>
    internal TasksWindow(CockpitConfig config, WindowPlacement placement, TasksWindowContext context, Action onReady)
        : base(Options(config, placement, context, onReady))
    {
        _context = context;
        _onReady = onReady;
        _host = new TasksPageHost(
            new TasksPageHostContext(context.Service, context.Files, Log, LogPrefix, Dispatcher,
                                     IsClosed: () => IsClosed, IsPageReady: () => Ready, Sink: () => Sink,
                                     SlowRefresh: false, NoteSurface.Window, context.Options),
            (what, ex) => LogFailure(what, ex));
        InitializeComponent();
        Title = HostTexts.TasksWindowTitle(context.Folder);
        InitializeWebView(WebViewContainer);
        if (context.Service is null)
            Log.Warn($"{LogPrefix}keine Orte der Aufgaben (ungültige Cockpit-Option); das Fenster zeigt nur „aus“.");
    }

    /// <summary>Prüfungen (vor jedem Fenster), dann die Werte für den Rahmen.</summary>
    private static SideWindowOptions Options(CockpitConfig config, WindowPlacement placement, TasksWindowContext context, Action onReady)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Files);
        ArgumentNullException.ThrowIfNull(context.Log);
        ArgumentNullException.ThrowIfNull(onReady);
        return new SideWindowOptions(context.Log, TasksPrefix, CockpitOrigin.TasksPage, config, placement,
                                     WindowPlacementStore.DefaultTasksWindowPath, MaximizeRequested: placement.Maximized,
                                     ClosedLine: "Fenster „Aufgaben“ geschlossen."); // de: Protokoll
    }

    /// <summary>Das Fenster ist noch nicht zu (Closed nicht gelaufen).</summary>
    internal bool IsOpen => !IsClosed;

    // ── Vom Hauptfenster ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Neue Konfiguration: Thema, bei bereiter Seite config, Stand neu (tasks.enabled). Wirft nie.</summary>
    internal void ApplyConfig(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (IsClosed) return;
        try
        {
            ReplaceConfig(config);
            if (Ready && Sink is { } sink)
            {
                sink.Send(HostMessages.Config(config));
                _host.ConfigChanged();
            }
        }
        catch (Exception ex)
        {
            LogFailure("Übernehmen der Konfiguration", ex); // de: Protokoll
        }
    }

    /// <summary>Changed des eigenen Ausführers (UI-Thread, über den Dispatcher): Stand höchstens alle 500 ms neu; was
    /// dazwischen kommt, holt ein Zeitgeber nach. Wirft nie.</summary>
    internal void OfferRunnerChanged() => _host.OfferRunnerChanged();

    /// <summary>Ziel eines Toasts: den Lauf an der Seite wählen – bei bereiter Seite mit Stand gleich, sonst nach dem
    /// nächsten Stand (Handschlag). Wirft nie.</summary>
    internal void Select(string taskId, string runId) => _host.Select(taskId, runId);

    /// <summary>„Als Aufgabe behalten“: den Vorschlag als task-prefill an das Formular –
    /// bei bereiter Seite mit Stand gleich, sonst nach dem nächsten Stand. Ein neuer Vorschlag ersetzt einen noch nicht
    /// gesendeten (das Formular hält ebenfalls nur einen wartenden). Wirft nie.</summary>
    internal void Prefill(AutoTask draft, string? note) => _host.Prefill(draft, note);

    // ── Seite ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Handschlag auf tasks-ready (Kopf).</summary>
    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        sink.Send(HostMessages.Config(Config));
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        _host.PageReady();
        if (_announced) return;
        _announced = true;
        _onReady();
    }

    private protected override void AfterActivated() => _host.Activated();   // was ein anderes Cockpit inzwischen geändert hat

    private protected override void ReleaseOwnResources() => _host.Stop();

    // tasks.html nutzt --wb-bg, kein Farbschema des Terminals: Grund wie bisher, sonst spränge er nach dem Handschlag
    // vom Petrol der Werkbank auf #0C0C0C.
    private protected override WindowBackdrop Backdrop => WindowBackdrop.Cockpit;

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message)
    {
        if (!TasksWindowMessages.Accepts(message, out var reason))
        {
            Ignore(WebMessageParser.TypeName(message), reason);   // je Typ einmal ins Protokoll (Rahmen)
            return;
        }
        switch (message)
        {
            case TasksReadyMessage:
                SendHandshake();
                return;
            case OpenLinkMessage link:
                // aus dem Ergebnis eines unbeaufsichtigten Laufs nur http(s).
                if (!TasksWindowMessages.AllowsLink(link.Uri))
                {
                    Log.Info($"{LogPrefix}Link gesperrt (nur http und https); nichts geöffnet.");
                    return;
                }
                WithReply(reply => LinkOpener.Open(link.Uri, _context.Files, reply, Log, _context.ShowArtifact));
                return;
            case LogMessage js:
                JsLog.Write(Log, "js (Fenster Aufgaben): ", js); // de: Protokoll
                return;
            case CommandMessage { Name: "close" }:
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                return;
            case ClipboardWriteMessage write:
                // „Hinweis kopieren“ (cd-Hinweis): nur schreiben; die Zeile im Protokoll nennt nur die Zahl der Zeichen.
                if (ClipboardAccess.SetText(write.Text, Log) && _copyLog.ShouldLog())
                    Log.Info($"{LogPrefix}Text in die Zwischenablage gelegt ({write.Text.Length} Zeichen).");
                return;
            case TaskContinueMessage resume when _context.Service is not null:
                WithReply(reply => _ = _host.ContinueInNewCockpitAsync(resume.TaskId, resume.RunId, reply));
                return;
        }
        // Die übrigen task-* bedient der Baustein (Senke der Seite von jetzt; beim Routen gibt es sie immer, AttachPage setzt
        // sie vor dem Abonnieren). Ohne Orte der Aufgaben behandelt er nur task-preview, task-rule-check und task-review.
        var handled = false;
        WithReply(reply => handled = _host.Route(message, reply));
        if (!handled)
            Ignore(WebMessageParser.TypeName(message), NoPathsReason);
    }
}
