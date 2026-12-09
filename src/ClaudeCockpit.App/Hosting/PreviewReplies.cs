// PreviewReplies.cs – gemeinsame Antworten der Vorschau für Hauptfenster und Vorschaufenster: file-changes und git-diff
// Stand: 2026-11-08
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App.Hosting;

internal static class PreviewReplies
{
    /// <summary>Antwort auf file-changes (Kopf): die Patches der Datei aus der Sitzung, ohne Tracker eine leere Liste.</summary>
    public static string FileChanges(AgentTracker? tracker, string path) =>
        HostMessages.FileChanges(path, tracker?.GetFileChanges(path));

    /// <summary>
    /// git-diff (Kopf): Pfad prüfen, Diff gegen HEAD im Hintergrund, Antwort an <paramref name="replyTo"/> mit dem
    /// <paramref name="rawPath"/> der Anfrage.
    /// </summary>
    public static async void GitDiff(GitService? git, string rawPath, IBridgeSink replyTo, FileLog log)
    {
        try
        {
            if (SessionPaths.CheckFilePath(rawPath) is not { } path)
            {
                log.Info("git-diff: Pfad gesperrt; kein Diff.");
                replyTo.Send(HostMessages.GitDiff(rawPath, null, HostTexts.PathDenied));
                return;
            }
            var diff = git is null ? null : await git.DiffAsync(path, CancellationToken.None);
            replyTo.Send(HostMessages.GitDiff(rawPath, diff, diff is null ? HostTexts.GitDiffFailed : null));
        }
        catch (Exception ex)
        {
            log.Error($"Fehler bei „git-diff“: {ex.GetType().Name}\n{ex.StackTrace}");
            try
            {
                replyTo.Send(HostMessages.GitDiff(rawPath, null, HostTexts.GitDiffFailed));
            }
            catch (Exception sinkEx)
            {
                log.Error($"Antwort auf git-diff konnte nicht gesendet werden: {sinkEx.GetType().Name}");
            }
        }
    }
}
