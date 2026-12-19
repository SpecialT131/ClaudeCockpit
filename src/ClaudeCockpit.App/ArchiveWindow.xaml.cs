// ArchiveWindow.xaml.cs – Archivfenster: WebView2 mit archive.html, eigener Router, Anfragen im Hintergrund
// Stand: 2026-12-18
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Win32;

namespace ClaudeCockpit.App;

public partial class ArchiveWindow : SideWindow
{
    private const string ArchivePrefix = "Archivfenster: ";   // Vorsatz der Protokollzeilen (Rahmen: LogPrefix)
    private const string CentralPrefix = "Zentrale: ";        // Lesemodus der Zentrale   // de: Protokoll
    private const string CentralArchivePrefix = CentralPrefix + ArchivePrefix;   // „Zentrale: Archivfenster: “
    private const string ReadOnlyFragment = "#readonly";       // Startseite ohne Werkzeuge

    private readonly IArchiveWindowSource _source;
    private readonly IArchiveWindowActions? _actions;   // null = nur lesen (Zentrale); nur im Router geprüft, nie direkt benutzt
    private readonly ArchiveRequests _requests;
    private readonly FileActions _files;
    private readonly Action _onReady;
    private readonly UpdateThrottle _stateThrottle = new(UpdateThrottle.Default);
    private readonly DispatcherTimer _stateTimer;
    private readonly FailureLogGate _toolRejects = new();   // Zeilen zu verworfenen Werkzeug-Nachrichten im Lesemodus
    private readonly ArchiveFolderPending _folderPending = new();   // offene Frage beim Ordnerwechsel; nur UI-Thread

    private bool _announced;
    private string? _folderAskDefault;   // geltender Standardort zur offenen Frage, vor der Frage bestimmt; mit ihr gesetzt
    private CancellationTokenSource? _openPacked;   // laufendes Öffnen eines gepackten Archivs
    private (string Key, string? Query)? _pendingGoto;   // Sprung, der auf den nächsten Handschlag wartet

    /// <param name="source">Was das Fenster liest: im Cockpit der Archivdienst, in der Zentrale ihre Lesequelle.</param>
    /// <param name="actions">Werkzeuge (Packen, Verschieben, gepackte Archive, Neuaufbau): im Cockpit der Archivdienst; null = nur
    /// lesen (Zentrale: Startseite #readonly, Werkzeug-Nachrichten verworfen).</param>
    /// <param name="placement">Platz aus AgentWindowPlacement.Choose (Pixel wie WindowPlacement, samt „maximiert“).</param>
    /// <param name="files">Datei-Aktionen des Besitzers (open-file, reveal-file, editor-chosen).</param>
    /// <param name="folder">Ordnername im Titel („Archiv – ‹Ordner› – Claude Cockpit“; Zentrale: „Zentrale“).</param>
    /// <param name="placementPath">Datei der Lage.</param>
    /// <param name="onReady">Erster Handschlag (UI-Thread, einmal); darf nicht werfen.</param>
    internal ArchiveWindow(IArchiveWindowSource source, IArchiveWindowActions? actions, CockpitConfig config, WindowPlacement placement,
                           FileLog log, FileActions files, string folder, string placementPath, Action onReady)
        : base(Options(source, actions, config, placement, log, files, placementPath, onReady))
    {
        _source = source;
        _actions = actions;
        _files = files;
        _onReady = onReady;
        var requestPrefix = actions is null ? CentralPrefix : "";   // „Zentrale: Archiv: Anfrage …“ im Lesemodus
        _requests = new ArchiveRequests(() => _source.LiveIndexes, text => Log.Warn(requestPrefix + text));
        _stateTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _stateTimer.Tick += (_, _) => Guarded("Stand senden", () =>
        {
            _stateTimer.Stop();
            SendState();
        });
        InitializeComponent();
        Title = HostTexts.ArchiveWindowTitle(folder);   // Ordnername des Besitzers (2026-11-14; Zentrale: „Zentrale“)
        InitializeWebView(WebViewContainer);
        _source.StatusChanged += OnServiceStatus;
    }

    /// <summary>Prüfungen in der bisherigen Reihenfolge, dann die Werte für den Rahmen; ohne Werkzeuge die des Lesemodus.</summary>
    private static SideWindowOptions Options(IArchiveWindowSource source, IArchiveWindowActions? actions, CockpitConfig config,
                                             WindowPlacement placement, FileLog log, FileActions files, string placementPath,
                                             Action onReady)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(placementPath);
        ArgumentNullException.ThrowIfNull(onReady);
        if (actions is null)   // Zentrale: nur lesen
            return new SideWindowOptions(log, CentralArchivePrefix, CockpitOrigin.ArchivePage + ReadOnlyFragment, config, placement,
                                         placementPath, MaximizeRequested: placement.Maximized,
                                         ClosedLine: CentralArchivePrefix + "geschlossen.");
        return new SideWindowOptions(log, ArchivePrefix, CockpitOrigin.ArchivePage, config, placement, placementPath,
                                     MaximizeRequested: placement.Maximized, ClosedLine: "Archivfenster geschlossen.");
    }

    // ── Vom Besitzer (Hauptfenster bzw. Zentrale) ────────────────────────────────────────────────────────────

    /// <summary>Neue Konfiguration: Thema, config an die Seite, bei geänderten Ablageorten eine neue Liste. Wirft nie.</summary>
    internal void ApplyConfig(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (IsClosed) return;
        try
        {
            var previous = ReplaceConfig(config);
            if (Ready && Sink is { } sink)
            {
                sink.Send(HostMessages.Config(config));
                if (_actions is not null
                    && (previous.ArchiveFolder != config.ArchiveFolder || !previous.ArchiveProjects.SequenceEqual(config.ArchiveProjects)
                    || !previous.ArchiveFormerFolders.SequenceEqual(config.ArchiveFormerFolders) || previous.ArchiveEnabled != config.ArchiveEnabled))
                    Query("archive-locations", Locations, ArchiveRequests.LocationsFailed);
            }
        }
        catch (Exception ex)
        {
            LogFailure("Übernehmen der Konfiguration", ex);   // de: Protokoll
        }
    }

    /// <summary>Den Agenten <paramref name="key"/> mit dem Suchtext <paramref name="query"/> zeigen: sofort, wenn
    /// die Seite bereit ist, sonst nach dem nächsten Handschlag – der letzte Wunsch gilt. Den Schlüssel prüft der Besitzer vorher
    /// (WebMessageParser.IsValidArchiveKey). Wirft nie.</summary>
    public void GoTo(string key, string? query)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(key);
            if (IsClosed) return;
            if (Ready && Sink is { } sink)
            {
                _pendingGoto = null;
                SendGoto(sink, key, query);
                return;
            }
            _pendingGoto = (key, query);   // die Seite meldet sich gleich (archive-ready)
        }
        catch (Exception ex)
        {
            LogFailure("Anspringen", ex);
        }
    }

    private void SendGoto(WebViewBridgeSink sink, string key, string? query)
    {
        sink.Send(HostMessages.ArchiveGoto(key, query));
        Log.Info($"{LogPrefix}Sprung zum Agenten geschickt ({(query is null ? "ohne" : "mit")} Suchtext).");
    }

    // ── Handschlag ───────────────────────────────────────────────────────────────────────────────────────────

    private void SendHandshake()
    {
        if (IsClosed || Sink is not { } sink) return;
        sink.NewPage();
        _folderPending.Clear();   // die neue Seite kennt keine Frage: eine Antwort der alten bewirkt nichts mehr
        sink.Send(HostMessages.Config(Config));
        sink.Send(HostMessages.ArchiveState(_source.Status));
        _stateThrottle.MarkSent(Now());
        sink.Send(_requests.PackedList(null));   // archives null = Liste noch nicht geholt
        Ready = true;
        Log.Info($"{LogPrefix}Seite bereit ({(_announced ? "neu geladen" : "erster Handschlag")}).");
        if (_pendingGoto is { } go)   // gleich nach dem Handschlag; die Seite wendet es nach ihrer ersten Liste an
        {
            _pendingGoto = null;
            SendGoto(sink, go.Key, go.Query);
        }
        if (_announced) return;
        _announced = true;
        _onReady();
    }

    // ── Stand des Dienstes ───────────────────────────────────────────────────────────────────────────────────

    // Thread-Pool (Ausgang des Archivdienstes; die Lesequelle der Zentrale meldet nie): nur weiterreichen.
    private void OnServiceStatus(ArchiveStatus status)
    {
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() => Guarded("Stand", OfferState)));
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Stand nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    private void OfferState()
    {
        if (IsClosed || !Ready) return;
        var now = Now();
        if (_stateThrottle.IsDue(now))
        {
            _stateTimer.Stop();
            SendState();
            return;
        }
        if (_stateTimer.IsEnabled) return;   // der Zeitgeber schickt dann den neuesten Stand
        _stateTimer.Interval = UpdateThrottle.Default;
        _stateTimer.Start();
    }

    private void SendState()
    {
        if (IsClosed || !Ready || Sink is not { } sink) return;
        sink.Send(HostMessages.ArchiveState(_source.Status));
        _stateThrottle.MarkSent(Now());
    }

    private static TimeSpan Now() => TimeSpan.FromMilliseconds(Environment.TickCount64);

    // ── Router ───────────────────────────────────────────────────────────────────────────────────────────

    private protected override void RouteCore(WebMessage message)
    {
        if (!ArchiveWindowMessages.Accepts(message, out var reason))
        {
            Ignore(WebMessageParser.TypeName(message), reason);   // je Typ einmal ins Protokoll (Rahmen)
            return;
        }
        // Werkzeuge: ohne Werkzeuge (Lesemodus der Zentrale) verworfen, bevor Werkzeug-Code
        // läuft – auch von einer manipulierten Seite; sonst nur über den geprüften Parameter.
        if (ArchiveWindowMessages.IsToolMessage(message))
        {
            if (_actions is not { } actions)
            {
                RejectTool(WebMessageParser.TypeName(message));
                return;
            }
            RouteTool(message, actions);
            return;
        }
        switch (message)
        {
            case ArchiveReadyMessage:
                SendHandshake();
                break;
            // Tickets hier auf dem UI-Thread in der Reihenfolge der Nachrichten, nicht erst auf dem Thread-Pool.
            case ArchiveSearchRequest search:
                var searchTicket = _requests.BeginList();
                Query("archive-search", () => _requests.Search(search, searchTicket),
                      () => HostMessages.ArchiveResults(search, [], 0, null, ArchiveRequests.FailedText), searchTicket);
                break;
            case ArchiveSessionsRequest sessions:
                var sessionsTicket = _requests.BeginList();
                Query("archive-sessions", () => _requests.Sessions(sessions, sessionsTicket),
                      () => HostMessages.ArchiveSessionsList(sessions, [], null, null, ArchiveRequests.FailedText), sessionsTicket);
                break;
            case ArchiveAgentRequest agent:
                Query("archive-agent", () => _requests.Agent(agent),
                      () => HostMessages.ArchiveAgentView(agent.Key, agent.Query, null, [], ArchiveRequests.FailedText));
                break;
            case ArchiveCountsRequest counts:
                var countsTicket = _requests.BeginCounts();
                Query("archive-counts", () => _requests.Counts(counts, countsTicket),
                      () => HostMessages.ArchiveCounts(counts.Query, [], ArchiveRequests.FailedText), countsTicket);
                break;
            case ArchiveRawRequest raw:
                Query("archive-raw", () => _requests.Raw(raw),
                      () => HostMessages.ArchiveRaw(raw.Key, raw.Item, [], ArchiveRequests.FailedText));
                break;
            case ClipboardWriteMessage write:
                ClipboardAccess.SetText(write.Text, Log);
                break;
            case LogMessage js:
                JsLog.Write(Log, _actions is null ? "js (Zentrale, Archivfenster): " : "js (Archivfenster): ", js);   // de: Protokoll
                break;
            case OpenFileMessage open:
                WithReply(reply => _ = IfFileExistsAsync(open.Path, reply, () => _files.OpenInEditor(open.Path, open.Line, open.Column, reply)));
                break;
            case RevealFileMessage reveal:
                WithReply(reply => _ = IfFileExistsAsync(reveal.Path, reply, () => _files.Reveal(reveal.Path, reply)));
                break;
            case EditorChosenMessage chosen:
                WithReply(reply => _files.EditorChosen(chosen.Request, chosen.Choice, reply));
                break;
            case CommandMessage { Name: "close" }:
                Dispatcher.BeginInvoke(new Action(CloseQuietly));
                break;
        }
    }

    /// <summary>Werkzeug-Nachricht im Lesemodus (Kopf): nichts tun, feste Zeile nur mit dem Typ (die ersten drei, dann jede
    /// hundertste).</summary>
    private void RejectTool(string type)
    {
        if (_toolRejects.ShouldLog())
            Log.Warn($"{LogPrefix}nur lesen, {type} verworfen.");
    }

    private void RouteTool(WebMessage message, IArchiveWindowActions actions)
    {
        switch (message)
        {
            case ArchivePackPreviewRequest preview:
                Query("archive-pack-preview", () => ArchiveRequests.PackPreview(actions.Preview(preview.From, preview.To)),
                      () => ArchiveRequests.PackPreviewFailed(preview.From, preview.To));
                break;
            case ArchivePackRequest pack:
                WithReply(reply => _ = PackAsync(pack, reply, actions));
                break;
            case ArchivePackCancelMessage:
                actions.CancelPack();
                break;
            case ArchivePackedListRequest:
                Query("archive-packed-list", () => _requests.PackedList(PackedFiles()), () => ArchiveRequests.PackedListFailed(_requests.Packed));
                break;
            case ArchiveOpenPackedMessage open:
                WithReply(reply => Later("Gepacktes Archiv öffnen", () => ChooseAndOpenPacked(open.Path, reply, actions)));   // de: Protokoll
                break;
            case ArchiveClosePackedMessage:
                WithReply(ClosePacked);
                break;
            case ArchiveLocationsRequest:
                Query("archive-locations", Locations, ArchiveRequests.LocationsFailed);
                break;
            case ArchiveChooseFolderMessage choose:
                var choosePage = Sink?.PageNumber ?? -1;
                WithReply(reply => Later("Ablageort wählen", () => ChooseFolder(choose, reply, choosePage)));   // de: Protokoll
                break;
            case ArchiveFolderAnswerMessage answer:
                WithReply(reply => AnswerFolder(answer, reply, actions));
                break;
            case ArchiveRemoveProjectMessage remove:
                WithReply(reply => _ = SaveLocationsAsync(reply, c => ArchiveConfigEdit.RemoveProject(c, EffectiveDefault(c), remove.Path, ArchiveRequests.HasArchive), "Projekt entfernt"));   // de: Protokoll
                break;
            case ArchiveMoveMessage move:
                WithReply(reply => _ = MoveAsync(move.From, move.To, reply, actions));
                break;
            case ArchiveRebuildMessage:
                actions.RequestRebuild();
                Log.Info($"{LogPrefix}Neuaufbau des Index angefordert.");
                break;
        }
    }

    /// <summary>Anfrage auf dem Thread-Pool; die Antwort (null = abgelöst) über den Dispatcher an die Seite, die fragte.
    /// Wirft die Arbeit, geht <paramref name="fail"/> als Antwort hinaus. Mit
    /// <paramref name="ticket"/> (Suche, Sitzungsliste, Zählung): ist es abgelöst, geht nichts hinaus – auch keine Antwort,
    /// die vor dem neueren Ticket fertig war, aber erst danach auf dem UI-Thread ankommt.</summary>
    private void Query(string type, Func<string?> work, Func<string> fail, CancellationToken ticket = default)
    {
        if (Sink is not { } sink) return;
        var reply = sink.ForPage();
        _ = Task.Run(() =>
        {
            string? json;
            try
            {
                json = work();
            }
            catch (Exception ex)
            {
                if (ticket.IsCancellationRequested) return;
                Log.Error($"{LogPrefix}Anfrage „{type}“ gescheitert: {ex.GetType().Name}");
                try
                {
                    json = fail();
                }
                catch (Exception failEx)
                {
                    Log.Error($"{LogPrefix}Fehlerantwort auf „{type}“ gescheitert: {failEx.GetType().Name}");
                    return;
                }
            }
            if (json is not null)
                _ = Dispatcher.BeginInvoke(new Action(() => Guarded("Antwort senden", () =>   // de: Protokoll
                {
                    if (!ticket.IsCancellationRequested) reply.Send(json);
                })));
        });
    }

    /// <summary>Dialoge nie im Ereignis des WebView2 (eigene Nachrichtenschleife): über den Dispatcher.</summary>
    private void Later(string what, Action action) =>
        Dispatcher.BeginInvoke(new Action(() => Guarded(what, () =>
        {
            if (!IsClosed) action();
        })));

    private void Banner(IBridgeSink reply, string level, string text)
    {
        if (!IsClosed) reply.Send(HostMessages.Banner(level, text));
    }

    // ── Dateien ───────────────────────────────────────────────────────────────────────────────────

    private async Task IfFileExistsAsync(string raw, IBridgeSink reply, Action open)
    {
        try
        {
            var path = UrlPolicy.CheckLocalPath(raw);
            var exists = path is null || await Task.Run(() => File.Exists(path) || Directory.Exists(path));
            if (IsClosed) return;
            if (!exists)
            {
                Banner(reply, "info", HostTexts.ArchiveFileGone(Path.GetFileName(Path.TrimEndingDirectorySeparator(path!))));
                return;
            }
            open();   // gesperrte Pfade meldet FileActions selbst (PathDenied)
        }
        catch (Exception ex)
        {
            LogFailure("Datei öffnen", ex);   // de: Protokoll
        }
    }

    // ── Packen und gepackte Archive ───────────────────────────────────────────────────────────────────────

    private async Task PackAsync(ArchivePackRequest r, IBridgeSink reply, IArchiveWindowActions actions)
    {
        ArchivePackOutcome outcome;
        try
        {
            outcome = ArchivePackOutcome.From(await actions.PackAsync(r.From, r.To));
        }
        catch (InvalidOperationException ex)
        {
            // Nur eigene Verweigerungstexte an die Seite, sonst der Ersatztext.
            outcome = new ArchivePackOutcome([], 0, 0, false, 0, ArchiveRequests.RefusalText(ex) ?? HostTexts.ArchivePackFailed);
        }
        catch (OperationCanceledException)
        {
            outcome = new ArchivePackOutcome([], 0, 0, true, 0, null);
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Packen gescheitert: {ex.GetType().Name}");
            outcome = new ArchivePackOutcome([], 0, 0, false, 0, HostTexts.ArchivePackFailed);
        }
        try
        {
            var files = await Task.Run(PackedFiles);
            if (!IsClosed) reply.Send(_requests.PackedList(files, outcome));
        }
        catch (Exception ex)
        {
            LogFailure("Ergebnis des Packens", ex);   // de: Protokoll
        }
    }

    /// <summary>Zip-Dateien aller Orte (jetzige, frühere). Dateizugriff: nur Thread-Pool.</summary>
    private IReadOnlyList<ArchivePackedFile> PackedFiles()
    {
        var config = Config;
        var current = ArchiveSchedule.Locations(config, _source.DefaultFolder, ArchiveRequests.HasArchive(_source.DefaultFolder));
        return ArchiveRequests.PackedFiles(current.Folders.Concat(ArchiveSchedule.FormerFolders(config, current)));
    }

    private void ChooseAndOpenPacked(string? raw, IBridgeSink reply, IArchiveWindowActions actions)
    {
        var path = raw;
        if (path is null)
        {
            var dialog = new OpenFileDialog
            {
                Title = ArchiveTexts.Current.OpenPackedTitle,
                Filter = ArchiveTexts.Current.PackedFilter,
                CheckFileExists = true,
                Multiselect = false,
            };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        _ = OpenPackedAsync(path, reply, actions);
    }

    private async Task OpenPackedAsync(string raw, IBridgeSink reply, IArchiveWindowActions actions)
    {
        var cts = new CancellationTokenSource();
        _openPacked?.Cancel();
        _openPacked = cts;
        try
        {
            var roots = _source.ClaudeRoots;
            var (path, error) = await Task.Run(() => CheckZip(raw, roots));
            if (error is not null)
            {
                Banner(reply, "warn", error);
                return;
            }
            var packed = await actions.OpenPackedAsync(path!, cts.Token);
            if (IsClosed || cts.IsCancellationRequested)
            {
                _ = _requests.ReleaseAsync(packed);   // nie auf dem UI-Thread freigeben
                return;
            }
            _ = _requests.SwitchPacked(packed);       // das vorige gibt der Thread-Pool frei
            Log.Info($"{LogPrefix}gepacktes Archiv geöffnet.");
            var files = await Task.Run(PackedFiles);
            if (!IsClosed) reply.Send(_requests.PackedList(files));
        }
        catch (OperationCanceledException)
        {
            // Neues Öffnen, „Zurück“ oder Fenster zu: der Dienst gibt ein abgebrochenes Ergebnis selbst frei.
        }
        catch (InvalidOperationException ex)
        {
            // Eigene Texte an die Seite, sonst der Ersatztext.
            var refusal = ArchiveRequests.RefusalText(ex);
            var text = refusal ?? HostTexts.ArchiveOpenPackedFailed;
            if (refusal is null)   // Ersatztext statt eigener Verweigerung: ins Protokoll (Typname, nie die Meldung)
                Log.Error($"{LogPrefix}gepacktes Archiv nicht geöffnet: {ex.GetType().Name}");
            Banner(reply, "warn", text);
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}gepacktes Archiv nicht geöffnet: {ex.GetType().Name}");
            Banner(reply, "warn", HostTexts.ArchiveOpenPackedFailed);
        }
        finally
        {
            if (ReferenceEquals(_openPacked, cts)) _openPacked = null;
        }
    }

    private void ClosePacked(IBridgeSink reply)
    {
        _openPacked?.Cancel();
        var wasOpen = _requests.Packed is not null;
        _ = _requests.SwitchPacked(null);   // Freigeben auf dem Thread-Pool
        if (wasOpen) Log.Info($"{LogPrefix}zurück zum laufenden Archiv.");
        Query("archive-close-packed", () => _requests.PackedList(PackedFiles()), () => ArchiveRequests.PackedListFailed(_requests.Packed));
    }

    /// <summary>Zip-Wahl prüfen (Thread-Pool): Netzlaufwerk zuerst, ohne Zugriff auf die Datei, dann Endpfad.</summary>
    private static (string? Path, string? Error) CheckZip(string raw, IReadOnlyList<string> roots)
    {
        if (UrlPolicy.CheckLocalPath(raw) is not { } path) return (null, ArchivePathRules.ZipNotLocalText);
        return (path, ArchivePathRules.CheckZipOnDisk(path, ArchiveFolderChoice.IsNetworkDrive, FinalOfFile, ArchiveFolderChoice.FinalRoots(roots)));
    }

    private static string? FinalOfFile(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return FinalPath.Of(handle);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;   // Datei fehlt oder ist gesperrt: die Prüfung gilt dann für den Pfad selbst; Öffnen meldet den Fehler
        }
    }

    // ── Ablageorte ────────────────────────────────────────────────────────────────────────────────────────

    private string? Locations() => ArchiveRequests.Locations(Config, _source.DefaultFolder, _source.Status.Room, ArchiveSpace.FreeBytesOf, setsUp: _source.SetsUpDefault);

    private string? EffectiveDefault(CockpitConfig c) => ArchiveConfigEdit.EffectiveDefault(c, _source.DefaultFolder, ArchiveRequests.HasArchive);

    /// <summary>Ort des Projekts <paramref name="project"/> in archive.projects (wie eingetragen), sonst null.</summary>
    private static string? ProjectFolder(CockpitConfig c, string? project) =>
        c.ArchiveProjects.FirstOrDefault(p => string.Equals(UrlPolicy.CheckLocalPath(p.Path), UrlPolicy.CheckLocalPath(project), StringComparison.OrdinalIgnoreCase))?.Folder;

    /// <summary>Werte für config.json nach „Ja“ (moved: true): Standardort bzw. Ort des Projekts auf <paramref name="target"/>
    /// (ArchiveConfigEdit) mit dem vor dem Verschieben bestimmten Ort. Ohne Verschieben: ArchiveConfigEdit.SetWithoutMove.</summary>
    private static IReadOnlyList<KeyValuePair<string, JsonNode?>> FolderValues(CockpitConfig c, bool isDefault, string? project,
        string? effectiveDefault, string target, bool moved) =>
        isDefault
            ? ArchiveConfigEdit.SetDefault(c, effectiveDefault, target, moved, ArchiveRequests.HasArchive)
            : ArchiveConfigEdit.SetProject(c, effectiveDefault, project!, target, moved, ArchiveRequests.HasArchive);

    /// <summary>Ordnerwahl (UI-Thread, über den Dispatcher, nie im Ereignis des WebView2). <paramref name="page"/> = Seite, die
    /// gewählt hat (PageNumber beim Eingang der Nachricht): nur sie bekommt die Frage.</summary>
    private void ChooseFolder(ArchiveChooseFolderMessage m, IBridgeSink reply, int page)
    {
        var project = m.Project;
        if (m.Target == "project-new")
        {
            var projectDialog = new OpenFolderDialog { Title = ArchiveTexts.Current.ChooseProjectFolderTitle };
            if (projectDialog.ShowDialog(this) != true) return;
            project = projectDialog.FolderName;
        }
        if (project is not null && UrlPolicy.CheckLocalPath(project) is null)
        {
            Banner(reply, "info", HostTexts.PathDenied);
            return;
        }
        var config = Config;
        var current = m.Target == "default"
            ? ArchiveLocations.CleanFolder(config.ArchiveFolder)
            : ProjectFolder(config, project);
        var start = current ?? _source.DefaultFolder;
        var dialog = new OpenFolderDialog
        {
            Title = m.Target == "default" ? CockpitTexts.Current.ArchiveFolderDialogTitle : ArchiveTexts.Current.ChooseProjectLocationTitle,
            InitialDirectory = Path.GetDirectoryName(start) ?? start,
            FolderName = start,   // Standardort
        };
        if (dialog.ShowDialog(this) != true) return;
        _ = ApplyFolderAsync(m, project, dialog.FolderName, reply, page);
    }

    private async Task ApplyFolderAsync(ArchiveChooseFolderMessage m, string? project, string chosen, IBridgeSink reply, int page)
    {
        var isDefault = m.Target == "default";
        try
        {
            var roots = _source.ClaudeRoots;
            var error = await Task.Run(() => ArchiveFolderChoice.Check(chosen, roots));
            if (error is not null)
            {
                Banner(reply, "warn", error);
                return;
            }
            var config = Config;
            var defaultFolder = _source.DefaultFolder;   // UI-Thread; das Lambda des Schreibens läuft auf dem Thread-Pool
            var target = ArchiveLocations.CleanFolder(chosen)!;
            var plan = await Task.Run(() => PlanFolder(config, isDefault, project, target));
            if (plan.Old is not { } old)
            {
                // Keine Frage (kein bisheriger Ort, derselbe Ort oder dort kein Archiv): schreiben wie bisher ohne Häkchen.
                // Eine noch offene Frage verfällt: ihre Antwort dürfte sonst diesen neueren Ort überschreiben.
                // den geltenden Ort rechnet das Lambda aus der Konfiguration beim Schreiben.
                _folderPending.Clear();
                _folderAskDefault = null;
                await SaveLocationsAsync(reply, c => ArchiveConfigEdit.SetWithoutMove(c, defaultFolder, isDefault, project, target, ArchiveRequests.HasArchive),
                    $"Ablageort geändert ({Where(isDefault)}, ohne Verschieben)");   // de: Protokoll
                return;
            }
            if (IsClosed || Sink?.PageNumber != page)
            {
                Log.Info($"{LogPrefix}Ablageort – Seite nicht mehr da, keine Frage gestellt.");
                return;
            }
            var question = _folderPending.Open(id => new ArchiveFolderQuestion(id, isDefault ? "default" : "project", isDefault ? null : project,
                old, target, plan.Bytes, plan.FreeBytes, ArchiveDefaultPlace.DriveOf(target)));
            _folderAskDefault = plan.EffectiveDefault;
            reply.Send(HostMessages.ArchiveFolderAsk(question));
            Log.Info($"{LogPrefix}Ablageort – Frage gestellt.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Ablageort nicht geändert: {ex.GetType().Name}");
            Banner(reply, "warn", HostTexts.ArchiveMoveFailed);
        }
    }

    /// <summary>Was die Ordnerwahl braucht (Thread-Pool, liest die Platte): geltender Standardort,
    /// bisheriger Ort (Standardort bzw. Ort des Projekts), ob gefragt wird (ArchiveMoveRules.Ask) und mit Frage die Größe des
    /// Archivs am bisherigen Ort und der freie Platz am Ziel. <c>Old</c> null = keine Frage.</summary>
    private FolderPlan PlanFolder(CockpitConfig config, bool isDefault, string? project, string target)
    {
        var effectiveDefault = EffectiveDefault(config);
        var old = isDefault ? effectiveDefault : ProjectFolder(config, project);
        if (!ArchiveMoveRules.Ask(old, target, ArchiveRequests.HasArchive))
            return new FolderPlan(effectiveDefault, null, null, null);
        var from = ArchiveLocations.CleanFolder(old)!;   // Ask fragt nur bei gültigem bisherigen Ort
        return new FolderPlan(effectiveDefault, from, ArchiveRequests.PlaceFacts(from).Bytes, ArchiveSpace.FreeBytesOf(target));
    }

    private sealed record FolderPlan(string? EffectiveDefault, string? Old, long? Bytes, long? FreeBytes);

    private static string Where(bool isDefault) => isDefault ? "Standard" : "Projekt";   // de: Protokoll

    /// <summary>archive-folder-answer (UI-Thread, nur aus RouteTool): nur die offene Frage mit genau dieser Kennung zählt, genau
    /// einmal (ArchiveFolderPending.Take); „Abbrechen“ schreibt nichts, „Nein“ schreibt ohne Verschieben, „Ja“ verschiebt erst
    /// nach erneuter Prüfung des Platzes und schreibt erst nach Erfolg.</summary>
    private void AnswerFolder(ArchiveFolderAnswerMessage answer, IBridgeSink reply, IArchiveWindowActions actions)
    {
        if (_folderPending.Take(answer.Id) is not { } q)
        {
            Log.Info($"{LogPrefix}Ablageort – Antwort ohne offene Frage verworfen.");
            return;
        }
        var effectiveDefault = _folderAskDefault;   // nur für „Ja“: vor dem Verschieben bestimmt
        _folderAskDefault = null;
        var defaultFolder = _source.DefaultFolder;   // UI-Thread; das Lambda des Schreibens läuft auf dem Thread-Pool
        var isDefault = q.Target == "default";
        switch (answer.Choice)
        {
            case ArchiveFolderAnswerMessage.Cancel:
                Log.Info($"{LogPrefix}Ablageort – Wechsel abgebrochen.");
                break;
            case ArchiveFolderAnswerMessage.Keep:
                // der alte Ort mit Archiv wird früherer Ort (lesbar, durchsuchbar), neue Kopien gehen an den neuen. Fix nach
                // Die Frage kann lange offen sein; den geltenden Ort rechnet das Lambda aus der
                // Konfiguration beim Schreiben – ein inzwischen gesetzter archive.folder mit Archiv wird früherer Ort statt verwaist.
                _ = SaveLocationsAsync(reply, c => ArchiveConfigEdit.SetWithoutMove(c, defaultFolder, isDefault, q.Project, q.To, ArchiveRequests.HasArchive),
                    $"Ablageort geändert ({Where(isDefault)}, ohne Verschieben)");   // de: Protokoll
                break;
            case ArchiveFolderAnswerMessage.Move:
                _ = MoveFolderAsync(q, effectiveDefault, reply, actions);
                break;
            default:   // der Parser lässt nur move, keep und cancel durch
                Log.Warn($"{LogPrefix}Ablageort – unbekannte Antwort verworfen.");
                break;
        }
    }

    /// <summary>„Ja“: Platz am Ziel neu lesen (Thread-Pool); reicht er nicht, Hinweis und Ende. Sonst zuerst verschieben,
    /// erst nach Erfolg schreiben.</summary>
    private async Task MoveFolderAsync(ArchiveFolderQuestion q, string? effectiveDefault, IBridgeSink reply, IArchiveWindowActions actions)
    {
        var isDefault = q.Target == "default";
        try
        {
            var free = await Task.Run(() => ArchiveSpace.FreeBytesOf(q.To));
            if (!ArchiveMoveRules.CanMove(q.Bytes, free))
            {
                Log.Info($"{LogPrefix}Ablageort – am Ziel zu wenig Platz, nichts verschoben.");
                Banner(reply, "warn", HostTexts.ArchiveMoveNoRoom);
                return;
            }
            var result = await actions.MoveAsync(q.From, q.To);
            if (result.Files == 0 && result.Error is not null)
            {
                Banner(reply, "warn", result.Error);
                return;
            }
            Banner(reply, result.Error is null ? "info" : "warn", result.Error ?? HostTexts.ArchiveMoved(result.Files));
            await SaveLocationsAsync(reply, c => FolderValues(c, isDefault, q.Project, effectiveDefault, q.To, moved: true),
                $"Ablageort geändert ({Where(isDefault)}, verschoben)", q.To);   // de: Protokoll
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Ablageort nicht geändert: {ex.GetType().Name}");
            Banner(reply, "warn", HostTexts.ArchiveMoveFailed);
        }
    }

    private async Task MoveAsync(string from, string to, IBridgeSink reply, IArchiveWindowActions actions)
    {
        try
        {
            var roots = _source.ClaudeRoots;
            var error = await Task.Run(() => ArchiveFolderChoice.Check(to, roots));
            if (error is not null || ArchiveLocations.CleanFolder(from) is not { } source)
            {
                Banner(reply, "warn", error ?? ArchivePathRules.NotLocalText);
                return;
            }
            var target = ArchiveLocations.CleanFolder(to)!;
            var config = Config;
            var suggested = _source.DefaultFolder;
            // ArchiveConfigEdit.MoveAsync bestimmt den geltenden Standardort vor dem Verschieben,
            // auf dem Thread-Pool (HasArchive liest die Platte); danach läge am Standardort (DefaultFolder) kein Archiv mehr.
            var outcome = await Task.Run(() => ArchiveConfigEdit.MoveAsync(config, suggested, ArchiveRequests.HasArchive, source, target,
                (f, t) => actions.MoveAsync(f, t)));
            var result = outcome.Result;
            if (result.Files == 0 && result.Error is not null)
            {
                Banner(reply, "warn", result.Error);
                return;
            }
            Banner(reply, result.Error is null ? "info" : "warn", result.Error ?? HostTexts.ArchiveMoved(result.Files));
            await SaveLocationsAsync(reply, outcome.Values, "Archiv verschoben", target);   // de: Protokoll
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Verschieben gescheitert: {ex.GetType().Name}");
            Banner(reply, "warn", HostTexts.ArchiveMoveFailed);
        }
    }

    /// <summary>Werte aus der jetzigen Konfiguration berechnen und in config.json schreiben. Nach einem Verschieben (<paramref name="movedTo"/>) nennt ein
    /// Fehlschlag den Zielordner: das Archiv liegt dort, config.json zeigt noch auf den alten Ort.</summary>
    private async Task SaveLocationsAsync(IBridgeSink reply, Func<CockpitConfig, IReadOnlyList<KeyValuePair<string, JsonNode?>>> values,
        string what, string? movedTo = null)
    {
        string? reason;
        try
        {
            reason = await ArchiveFolderChoice.SaveAsync(Config, values);
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Ablageorte nicht gespeichert: {ex.GetType().Name}");
            reason = ex.GetType().Name;
        }
        if (reason is null)
        {
            Log.Info($"{LogPrefix}{what}.");
            return;
        }
        Log.Warn($"{LogPrefix}Ablageorte nicht gespeichert{(movedTo is null ? "" : " (nach dem Verschieben)")}.");
        Banner(reply, "warn", movedTo is null ? HostTexts.ArchiveLocationsNotSaved(reason) : HostTexts.ArchiveMovedNotSaved(movedTo, reason));
    }

    // ── Fenster ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Closed, vor Hook, Senke und Host des Rahmens: offene Frage verwerfen, von der Quelle abmelden, Zeitgeber anhalten, gepacktes Archiv
    /// schließen (Freigeben auf dem Thread-Pool) – je für sich. Die Quelle selbst gibt der Besitzer frei (Zentrale: Thread-Pool).</summary>
    // Die Seite malt ihren Grund mit --wb-bg (nicht --term-background): Grund wie bisher, sonst spränge er nach dem Handschlag
    // vom Petrol der Werkbank auf #0C0C0C.
    private protected override WindowBackdrop Backdrop => WindowBackdrop.Cockpit;

    private protected override void ReleaseOwnResources()
    {
        _pendingGoto = null;
        _folderPending.Clear();   // eine offene Frage beim Ordnerwechsel verfällt; laufendes Verschieben läuft weiter
        _folderAskDefault = null;
        Guarded("Abmelden vom Archivdienst", () => _source.StatusChanged -= OnServiceStatus);
        Guarded("Zeitgeber anhalten", _stateTimer.Stop);
        Guarded("Gepacktes Archiv schließen", () =>   // de: Protokoll
        {
            _openPacked?.Cancel();
            _ = _requests.SwitchPacked(null);   // Freigeben auf dem Thread-Pool, nie auf dem UI-Thread
        });
    }
}
