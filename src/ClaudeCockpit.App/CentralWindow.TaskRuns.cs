// CentralWindow.TaskRuns.cs – Liste der Aufgabenläufe (task-sessions.json) lesen und als central-task-runs an die Seite
// Stand: 2026-12-07
using System.IO;
using System.Windows;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    // Nur UI-Thread.
    private bool _taskRunsReading;                          // ein Lesen läuft
    private bool _taskRunsAgain;                            // ein Wunsch kam währenddessen
    private bool _taskRunsAgainForce;                       // … und wollte auch bei gleicher Datei lesen
    private string? _taskRunsLine;                          // letzte gesendete Zeile central-task-runs
    private (long Length, DateTime Written)? _taskRunsStamp;   // Länge und Zeit der Datei beim letzten Lesen
    private IReadOnlyList<AutoTaskSessionEntry> _taskRunsLast = [];   // zuletzt gelesene Einträge
    private IReadOnlyDictionary<string, string> _taskRunsFolders = new Dictionary<string, string>();
    private string? _taskRunsLogged;                        // letzte Protokollzeile (nur bei einem Wechsel)

    private readonly record struct TaskRunsRead(IReadOnlyList<AutoTaskSessionEntry>? Runs, bool Unreadable, (long Length, DateTime Written) Now, string? Line);

    /// <summary>Ordner der Aufgabe, für die diese Sitzung lief (Kennung in der Liste der Aufgabenläufe); sonst null.</summary>
    private string? FolderOfTaskRun(string? sessionId) =>
        sessionId is not null && _taskRunsFolders.TryGetValue(sessionId, out var folder) && !string.IsNullOrWhiteSpace(folder) ? folder : null;

    private static bool FoldersEqual(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && string.Equals(kv.Value, v, StringComparison.Ordinal));

    /// <summary>Liste lesen (Kopf, „Ablauf“); wirft nie.</summary>
    private void OfferTaskRunsRead(bool force)
    {
        if (IsClosed || _closing || WindowState == WindowState.Minimized) return;
        if (_startup.Options is null || _startup.TaskPaths is not { } paths) return;
        if (_taskRunsReading)
        {
            _taskRunsAgain = true;
            _taskRunsAgainForce |= force;
            return;
        }
        _taskRunsReading = true;
        var stamp = _taskRunsStamp;
        var previous = _taskRunsLast;
        var file = paths.SessionsFile;
        _ = Task.Run<TaskRunsRead>(() =>
        {
            try
            {
                var info = new FileInfo(file);
                var now = info.Exists ? (info.Length, info.LastWriteTimeUtc) : (-1L, default(DateTime));
                if (!force && stamp is { } last && last.Length == now.Item1 && last.Written == now.Item2)
                    return new TaskRunsRead(null, false, now, null);
                var doc = AutoTaskSessionList.Read(file);
                var runs = doc.Unreadable ? previous : doc.Runs;
                var line = HostMessages.CentralTaskRuns(CentralTaskRuns.Newest(runs), doc.Unreadable);
                return new TaskRunsRead(runs, doc.Unreadable, now, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new TaskRunsRead(null, false, (-1L, default(DateTime)), null);
            }
        }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => Guarded("Liste der Aufgabenläufe", () =>   // de: Protokoll
        {
            _taskRunsReading = false;
            if (!IsClosed && !_closing && t.IsCompletedSuccessfully)
            {
                var (runs, unreadable, now, line) = t.Result;
                if (runs is not null && line is not null)
                {
                    _taskRunsStamp = now;
                    _taskRunsLast = runs;
                    var folders = CentralTaskRuns.Folders(runs);
                    var foldersChanged = !FoldersEqual(_taskRunsFolders, folders);
                    _taskRunsFolders = folders;
                    if (foldersChanged) UpdateFilesFolder(sameSelection: true);   // der Ordner eines gewählten Laufs kann erst jetzt bekannt sein
                    var logged = unreadable ? "nicht lesbar" : runs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " gelesen";   // de: Protokoll
                    if (logged != _taskRunsLogged)
                    {
                        _taskRunsLogged = logged;
                        Log.Info($"{LogPrefix}Aufgabenläufe: {logged}.");
                    }
                    if (!string.Equals(line, _taskRunsLine, StringComparison.Ordinal))
                    {
                        _taskRunsLine = line;
                        if (Ready && Sink is { } sink) sink.Send(line);
                    }
                }
            }
            if (_taskRunsAgain)
            {
                var again = _taskRunsAgainForce;
                _taskRunsAgain = false;
                _taskRunsAgainForce = false;
                OfferTaskRunsRead(again);
            }
        }))), TaskScheduler.Default);
    }

    /// <summary>Für „Letzte fortsetzen“: ob eine Kennung ein Lauf einer automatischen Aufgabe ist; die
    /// zuletzt gelesenen Läufe, bei geänderter Datei dazu die eines Nachlesens im Thread-Pool. Nur UI-Thread; wirft nie.</summary>
    private async Task<Func<string, bool>> TaskRunFilterAsync()
    {
        var known = _taskRunsFolders;
        if (_startup.Options is null || _startup.TaskPaths is not { } paths) return known.ContainsKey;
        var stamp = _taskRunsStamp;
        var file = paths.SessionsFile;
        var fresh = await Task.Run<IReadOnlyDictionary<string, string>?>(() =>
        {
            try
            {
                var info = new FileInfo(file);
                var now = info.Exists ? (info.Length, info.LastWriteTimeUtc) : (-1L, default(DateTime));
                if (stamp is { } last && last.Length == now.Item1 && last.Written == now.Item2) return null;
                var doc = AutoTaskSessionList.Read(file);
                return doc.Unreadable ? null : CentralTaskRuns.Folders(doc.Runs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
        if (fresh is null) return known.ContainsKey;
        return id => known.ContainsKey(id) || fresh.ContainsKey(id);
    }

    /// <summary>Handschlag (Kopf): die letzte Zeile erneut, dann ein Lesen.</summary>
    private void SendTaskRunsHandshake(IBridgeSink sink)
    {
        if (_taskRunsLine is { } line) sink.Send(line);
        OfferTaskRunsRead(false);
    }
}
