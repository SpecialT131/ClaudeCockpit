// CentralWindow.Files.cs – Bereich „Dateien“ der Zentrale: Suche, Vorschau und Git je Ordner der Auswahl mit den Diensten der
//                          Schublade (FolderSearch, PreviewService, GitService), dazu Editor, Explorer und Zwischenablage
// Stand: 2026-12-07
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private readonly CentralFilesRules _filesRules = new();
    private readonly FailureLogGate _filesGroupLog = new(first: 10);
    private readonly FailureLogGate _filesPauseLog = new(first: 10);
    private readonly FailureLogGate _filesLostLog = new(first: 10);
    private readonly FailureLogGate _filesUnavailableLog = new();
    private readonly FailureLogGate _filesOutsideLog = new();
    private readonly FailureLogGate _filesCopyLog = new(first: 10);

    // Nur UI-Thread.
    private CentralFiles? _filesGroup;   // Dienste des Ordners der Auswahl; null = keine (CentralFilesRules.GroupFolder)

    /// <summary>Dienste eines Ordners (Kopf, „Gruppe“). <see cref="Released"/> setzt der Host vor dem Freigeben.</summary>
    private sealed class CentralFiles(string folder, GitService git, PreviewService preview, FolderSearch search)
    {
        public string Folder { get; } = folder;
        public GitService Git { get; } = git;
        public PreviewService Preview { get; } = preview;
        public FolderSearch Search { get; } = search;
        public Action<GitSnapshot>? GitHandler { get; set; }
        public Action? GitReadHandler { get; set; }   // RefreshCompleted → CentralFilesRules.GitRead
        public bool Released { get; set; }
    }

    /// <summary>Senke der Seite für die Dienste einer Gruppe: verwirft alles, sobald die Gruppe freigegeben ist.</summary>
    private sealed class GroupSink(CentralFiles group, IBridgeSink page) : IBridgeSink
    {
        public void Send(string json)
        {
            if (!group.Released) page.Send(json);
        }
    }

    /// <summary>Senke einer Suche: jede Antwort an die Seite, solange die Gruppe gilt; nach dem letzten Batch „fertig“.</summary>
    private sealed class FilesSearchSink(CentralWindow window, CentralFiles group, int id, IBridgeSink page) : IBridgeSink
    {
        public void Send(string json)
        {
            if (group.Released) return;
            page.Send(json);
            if (CentralFilesRules.IsSearchDone(json)) window.OnFilesSearchDone(group, id);
        }
    }

    /// <summary>Senke ohne Ziel (Abbrechen über FolderSearch.Start(0, ""), das keine Antwort schickt).</summary>
    private sealed class NoSink : IBridgeSink
    {
        public static readonly NoSink Instance = new();

        public void Send(string json) { }
    }

    // ── Eingaben der Regeln ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ordner der Auswahl neu (Kopf, „Eingaben“): <paramref name="sameSelection"/> false nach central-select (die Seite
    /// hat gewechselt), true nach neuen Zeilen und neuer Ordnerliste.</summary>
    private void UpdateFilesFolder(bool sameSelection)
    {
        if (IsClosed || _closing) return;
        var folder = _startup.Options is null || _selection is not { } selection
            ? null
            : CentralFilesRules.FolderOf(selection.Scope, selection.Key, id => _book.Find(id)?.Cwd ?? FolderOfTaskRun(id), IsKnownFolder);
        ApplyFiles(_filesRules.SetFolder(folder, sameSelection));
    }

    /// <summary>Kennt der Host den Ordner (normalisiert): eine Zeile der Liste darin, ein Eintrag der Ordnerliste oder ein Lauf der
    /// Liste der Aufgabensitzungen.</summary>
    private bool IsKnownFolder(string folder) =>
        _book.HasFolder(folder) || CentralTaskRuns.HasFolder(_taskRunsFolders, folder)
        || _folders.Any(f => string.Equals(CentralSessionBook.NormalizeFolder(f.Path), folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>central-area (aus CentralWindow.Frame.cs).</summary>
    private void SetFilesArea(string area) => ApplyFiles(_filesRules.SetArea(area));

    /// <summary>Stufen (aus UpdateStages): Gruppe nur in Poll, Suche nur in ReadBack, Git nach ReadBack.</summary>
    private void SetFilesStages(CentralReadStages stages) => ApplyFiles(_filesRules.SetStages(stages));

    /// <summary>Neue Seite, Abbau der Anzeige, Ersatzanzeige, Schließen: Bereich „Sitzungen“, nichts gemerkt, Gruppe frei.</summary>
    private void ResetFiles() => ApplyFiles(_filesRules.Reset());

    /// <summary>git.enabled oder git.path geändert (aus OnConfigChanged): ein Abgleich mit der neuen Konfiguration (mit
    /// onlyWhileActive erst bei aktiver Zentrale).</summary>
    private void OnFilesConfigChanged(CockpitConfig previous)
    {
        if (previous.GitEnabled != Config.GitEnabled || !string.Equals(previous.GitPath, Config.GitPath, StringComparison.Ordinal))
            _filesGroup?.Git.ConfigChanged();
    }

    // ── Nachrichten der Seite ──────────────────────────────────────────────────────────────────────────

    /// <summary>search: über die Regeln (läuft nur bei aktiver Zentrale, sonst „pausiert“).</summary>
    private void FilesSearch(SearchRequest request)
    {
        if (IsClosed || _closing) return;
        if (request.Query.Length > 0 && _filesRules.Folder is null)
        {
            // eine Antwort statt Schweigen – die Seite zeigt den Satz, statt bei „Suche …“ zu warten.
            Unavailable("search");
            WithReply(reply => reply.Send(HostMessages.SearchResults(
                new SearchBatch(request.Id, [], [], Done: true, Truncated: false, Scanned: 0, HostTexts.CentralFilesUnavailable))));
            return;
        }
        ApplyFiles(_filesRules.Search(request.Id, request.Query));
    }

    /// <summary>preview-open: über die Regeln (ein Reiter; PreviewService prüft den Pfad gegen den Ordner); ohne Bereich bzw.
    /// Ordner preview „denied“ mit „nicht verfügbar“.</summary>
    private void FilesPreviewOpen(PreviewOpenMessage open)
    {
        if (IsClosed || _closing) return;
        if (_filesRules.Folder is null)
        {
            Unavailable("preview-open");
            WithReply(reply => reply.Send(HostMessages.Preview(open.Tab, open.Path, null, PreviewStates.Denied, null,
                HostTexts.CentralFilesUnavailable)));
            return;
        }
        ApplyFiles(_filesRules.OpenPreview(open.Tab, open.Path));
    }

    /// <summary>preview-close: über die Regeln.</summary>
    private void FilesPreviewClose(PreviewCloseMessage close)
    {
        if (IsClosed || _closing) return;
        ApplyFiles(_filesRules.ClosePreview(close.Tab));
    }

    /// <summary>preview-image: nur mit Gruppe und für einen offenen Reiter (PreviewService; sonst keine Antwort).</summary>
    private void FilesPreviewImage(PreviewImageRequest image)
    {
        if (IsClosed || _closing || _filesGroup is not { } group) return;
        WithReply(reply => group.Preview.RequestImage(image.Tab, image.Id, image.Path, new GroupSink(group, reply)));
    }

    /// <summary>git-diff: ohne Dienste „nicht verfügbar“, außerhalb des Ordners abgelehnt, sonst PreviewReplies.GitDiff.</summary>
    private void FilesGitDiff(GitDiffRequest diff)
    {
        if (IsClosed || _closing) return;
        WithReply(reply =>
        {
            var check = _filesRules.CheckPath(diff.Path, needsGroup: true);
            if (check.Kind == CentralFilesPathKind.Inside && _filesGroup is { } group)
            {
                PreviewReplies.GitDiff(group.Git, diff.Path, new GroupSink(group, reply), Log);
                return;
            }
            if (check.Kind == CentralFilesPathKind.Outside)
            {
                Outside("git-diff");
                reply.Send(HostMessages.GitDiff(diff.Path, null, HostTexts.CentralFileOutsideFolder));
                return;
            }
            Unavailable("git-diff");
            reply.Send(HostMessages.GitDiff(diff.Path, null, HostTexts.GitDiffFailed));
        });
    }

    /// <summary>open-file: nur unter dem Ordner, dann FileActions (Start nach dem Loslassen der Eingabetaste).</summary>
    private void FilesOpen(OpenFileMessage open)
    {
        if (IsClosed || _closing) return;
        WithReply(reply =>
        {
            if (CheckedForFiles("open-file", open.Path, reply) is { } path)
                _files.OpenInEditor(path, open.Line, open.Column, reply);
        });
    }

    /// <summary>reveal-file: nur unter dem Ordner, dann FileActions (Explorer nach dem Loslassen der Eingabetaste).</summary>
    private void FilesReveal(RevealFileMessage reveal)
    {
        if (IsClosed || _closing) return;
        WithReply(reply =>
        {
            if (CheckedForFiles("reveal-file", reveal.Path, reply) is { } path)
                _files.Reveal(path, reply);
        });
    }

    /// <summary>Pfad für Editor bzw. Explorer: geprüft und unter dem Ordner; sonst banner „info“ „nicht verfügbar“ bzw.
    /// „außerhalb“ an die Seite und null.</summary>
    private string? CheckedForFiles(string type, string raw, IBridgeSink reply)
    {
        var check = _filesRules.CheckPath(raw);
        switch (check.Kind)
        {
            case CentralFilesPathKind.Inside:
                return check.Path;
            case CentralFilesPathKind.Outside:
                Outside(type);
                reply.Send(HostMessages.Banner("info", HostTexts.CentralFileOutsideFolder));
                return null;
            default:
                Unavailable(type);
                reply.Send(HostMessages.Banner("info", HostTexts.CentralFilesUnavailable));
                return null;
        }
    }

    /// <summary>editor-chosen: Wahl aus „Öffnen mit …“ zu einer Anfrage, die FileActions der Zentrale selbst angelegt hat.</summary>
    private void FilesEditorChosen(EditorChosenMessage chosen)
    {
        if (IsClosed || _closing) return;
        WithReply(reply => _files.EditorChosen(chosen.Request, chosen.Choice, reply));
    }

    /// <summary>clipboard-write („Pfad kopieren“): nur schreiben, auf dem UI-Thread.</summary>
    private void FilesCopy(ClipboardWriteMessage write)
    {
        if (IsClosed || _closing) return;
        if (ClipboardAccess.SetText(write.Text, Log) && _filesCopyLog.ShouldLog())
            Log.Info($"{LogPrefix}Text in die Zwischenablage gelegt ({write.Text.Length} Zeichen).");
    }

    private void Unavailable(string type)
    {
        if (_filesUnavailableLog.ShouldLog())
            Log.Info($"{LogPrefix}Bereich „Dateien“: „{type}“ nicht verfügbar (Bereich nicht gezeigt, kein Ordner oder keine Dienste).");
    }

    private void Outside(string type)
    {
        if (_filesOutsideLog.ShouldLog())
            Log.Info($"{LogPrefix}Bereich „Dateien“: „{type}“ außerhalb des Ordners verworfen.");
    }

    // ── Schritte der Regeln ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Die Schritte in ihrer Reihenfolge; jeder für sich gefangen (ein Fehler hält die übrigen nicht auf).</summary>
    private void ApplyFiles(IReadOnlyList<CentralFilesAction> actions)
    {
        foreach (var action in actions)
            Guarded("Bereich „Dateien“", () => ApplyFilesStep(action));   // de: Protokoll
    }

    private void ApplyFilesStep(CentralFilesAction action)
    {
        switch (action.Step)
        {
            case CentralFilesStep.Create when action.Folder is { } folder:
                // Erst nach dem gelungenen Anlegen gilt die Gruppe; dann folgen Vorschau, Git und Suche (Created).
                if (TryCreateFilesGroup(folder)) ApplyFiles(_filesRules.Created(folder));
                else _filesRules.CreateFailed(folder);
                return;
            case CentralFilesStep.Release:
                ReleaseFilesGroup();
                return;
            case CentralFilesStep.GitActive:
                _filesGroup?.Git.SetWindowActive(action.Active);
                return;
            case CentralFilesStep.StartSearch:
                if (_filesGroup is { } group && Sink is { } sink && action.Query is { } query)
                    group.Search.Start(action.SearchId, query, new FilesSearchSink(this, group, action.SearchId, sink.ForPage()));
                return;
            case CentralFilesStep.CancelSearch:
                _filesGroup?.Search.Start(0, "", NoSink.Instance);
                return;
            case CentralFilesStep.SearchPaused:
            case CentralFilesStep.SearchResumed:
                var paused = action.Step == CentralFilesStep.SearchPaused;
                SendFiles(HostMessages.SearchPaused(action.SearchId, paused));
                if (_filesPauseLog.ShouldLog())
                    Log.Info($"{LogPrefix}Bereich „Dateien“: Suche {action.SearchId} {(paused ? "pausiert (Zentrale nicht aktiv, Bereich nicht gezeigt oder minimiert)" : "läuft wieder")}.");
                return;
            case CentralFilesStep.OpenPreview:
                if (_filesGroup is { } previewGroup && Sink is { } previewSink && action.Tab is { } tab && action.Path is { } path)
                    previewGroup.Preview.Open(tab, path, new GroupSink(previewGroup, previewSink.ForPage()));
                return;
            case CentralFilesStep.ClosePreview:
                if (action.Tab is { } closed) _filesGroup?.Preview.Close(closed);
                return;
            case CentralFilesStep.Lost:
                SendFiles(HostMessages.CentralFiles(CentralFilesStates.Lost));
                if (_filesLostLog.ShouldLog())
                    Log.Info($"{LogPrefix}Bereich „Dateien“: Ordner der Auswahl nicht mehr bekannt; Suche und Vorschau vergessen.");
                return;
        }
    }

    /// <summary>An die Seite, wenn sie geladen ist.</summary>
    private void SendFiles(string json)
    {
        if (Ready && Sink is { } sink) sink.Send(json);
    }

    /// <summary>Dienste für <paramref name="folder"/> anlegen (UI-Thread), dann ready und git mit dem Stand von jetzt an die
    /// Seite. false = gescheitert.</summary>
    private bool TryCreateFilesGroup(string folder)
    {
        ReleaseFilesGroup();   // höchstens eine Gruppe
        GitService? git = null;
        PreviewService? preview = null;
        try
        {
            git = new GitService(() => Config, folder, static _ => [], Log, onlyWhileActive: true);
            preview = new PreviewService(folder, static _ => false, Log);
            var search = new FolderSearch(folder, git, static _ => false, Log);
            var group = new CentralFiles(folder, git, preview, search);
            group.GitHandler = snapshot => OnFilesGitChanged(group, snapshot);
            git.Changed += group.GitHandler;
            group.GitReadHandler = () => OnFilesGitRefreshed(group);
            git.RefreshCompleted += group.GitReadHandler;
            _filesGroup = group;
        }
        catch (Exception ex)
        {
            LogFailure("Anlegen der Dienste des Bereichs „Dateien“", ex);   // de: Protokoll
            Guarded("Freigeben der Vorschau nach einem Fehler", () => preview?.Dispose());   // de: Protokoll
            if (git is not null) _ = DisposeFilesGitAsync(git);
            return false;
        }
        SendFiles(HostMessages.CentralFiles(CentralFilesStates.Ready));
        SendFiles(HostMessages.Git(CentralFilesRules.GitInFolder(git.Current, folder)));   // Version 0: noch nicht gelesen
        if (_filesGroupLog.ShouldLog())
            Log.Info($"{LogPrefix}Bereich „Dateien“: Suche, Vorschau und Git für ein Projekt angelegt.");
        return true;
    }

    /// <summary>Gruppe freigeben, ohne zu warten (Kopf, „Gruppe“): zuerst abmelden, dann die Dienste.</summary>
    private void ReleaseFilesGroup()
    {
        if (_filesGroup is not { } group) return;
        _filesGroup = null;
        group.Released = true;   // jede Senke der Gruppe verwirft ab jetzt
        if (group.GitHandler is { } handler) group.Git.Changed -= handler;
        if (group.GitReadHandler is { } readHandler) group.Git.RefreshCompleted -= readHandler;
        Guarded("Freigeben der Ordnersuche der Zentrale", group.Search.Dispose);   // de: Protokoll
        Guarded("Freigeben der Vorschau der Zentrale", group.Preview.Dispose);   // de: Protokoll
        _ = DisposeFilesGitAsync(group.Git);   // der synchrone Teil bricht jetzt ab; auf den Rest wartet niemand
        if (_filesGroupLog.ShouldLog())
            Log.Info($"{LogPrefix}Bereich „Dateien“: Dienste freigegeben.");
    }

    /// <summary>GitService freigeben (UI-Thread; nie synchron darauf warten). Wirft nie.</summary>
    private async Task DisposeFilesGitAsync(GitService git)
    {
        try
        {
            await git.DisposeAsync();
        }
        catch (Exception ex)
        {
            LogFailure("Freigeben der Git-Anzeige der Zentrale", ex);   // de: Protokoll
        }
    }

    /// <summary>Neuer Stand von git (UI-Thread): nur die Zeilen im Ordner an die Seite, solange die Gruppe gilt.</summary>
    private void OnFilesGitChanged(CentralFiles group, GitSnapshot snapshot)
    {
        if (group.Released || _filesGroup != group || IsClosed || _closing) return;
        SendFiles(HostMessages.Git(CentralFilesRules.GitInFolder(snapshot, group.Folder)));
    }

    /// <summary>Ein git-Abgleich der Gruppe ist fertig (UI-Thread, RefreshCompleted; auch ohne git, ohne Repository, nach einem
    /// Fehler): den Regeln melden, eine wartende Suche startet.</summary>
    private void OnFilesGitRefreshed(CentralFiles group)
    {
        if (group.Released || _filesGroup != group || IsClosed || _closing) return;
        ApplyFiles(_filesRules.GitRead());
    }

    /// <summary>Letzter Batch einer Suche ist an die Seite gegangen (UI-Thread, aus FilesSearchSink).</summary>
    private void OnFilesSearchDone(CentralFiles group, int id)
    {
        if (!group.Released && _filesGroup == group) _filesRules.SearchDone(id);
    }
}
