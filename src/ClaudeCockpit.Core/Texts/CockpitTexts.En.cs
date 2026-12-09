// CockpitTexts.En.cs – englische Hinweise und Meldungen des Sitzungs-Cockpits (Glossar: notice, Hub, artifact, agent, session, working folder)
// Stand: 2026-12-05
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class CockpitTextsEn : CockpitTexts
{
    public override string NewArtifactBanner(string? title) =>
        string.IsNullOrEmpty(title) ? "New artifact" : $"New artifact: {title}";

    public override string KeepCronBanner(string promptStart, string schedule) =>
        $"Claude is scheduling \"{promptStart}\" {schedule} (this session only)";

    public override string KeepCronAction => "Keep as task";

    public override string ArtifactViewSignedOut => "claude.ai in the Cockpit: signed out, data deleted.";

    public override string ArtifactViewSignedOutFolderInUse =>
        "claude.ai in the Cockpit: signed out, data cleared; the folder is still in use (another Cockpit?).";

    public override string ArtifactViewSignOutIncomplete =>
        "claude.ai in the Cockpit: sign-out not completed; the data could be neither deleted nor cleared.";

    public override string PreviewDockUnavailable => "Docking is not possible right now: the main window is rebuilding its display.";

    public override string RouterError =>
        "A message from the interface could not be processed. The session keeps running; details are in the log.";

    public override string DoneText => "Claude is done";

    public override string WaitingForAgents(int count)
    {
        var n = Math.Max(1, count);
        return string.Create(CultureInfo.InvariantCulture, $"Claude is waiting for {n} {(n == 1 ? "agent" : "agents")}");
    }

    public override string HookServerFailed =>
        "Claude's hooks cannot be received (the hook server does not start). Claude runs without the agents display; details are in the log.";

    public override string SessionFileFailed =>
        "The session file for Claude's hooks could not be written. Claude runs without the agents display; details are in the log.";

    public override string AgentError(string? name) =>
        string.IsNullOrEmpty(name) ? "An agent ended with an error" : $"Agent \"{name}\" ended with an error";

    public override string SessionEnded(string? reason) =>
        string.IsNullOrEmpty(reason) ? "Session ended" : $"Session ended ({reason})";

    public override string NotificationsOffBanner =>
        "Windows notifications are turned off – notices only appear in the Cockpit. (Settings → System → Notifications)";

    public override string AgentWindowReadyBanner(int active) => $"Agents window ready – {AgentsRunning(active)}.";

    public override string AgentsRunning(int active)
    {
        var n = Math.Max(0, active);
        return n == 1 ? "1 agent is running" : string.Create(CultureInfo.InvariantCulture, $"{n} agents are running");
    }

    public override string RebuiltBanner => "The display was rebuilt after a crash. Earlier output is gone.";

    public override string RecoveryFailedText => "The display could not be restored. Claude keeps running.";

    public override string RecoveryRetryButton => "Try again";

    public override string CentralOpenFailed => "The Hub could not be started; details are in the log.";

    public override string CentralOpenInvalidOptions =>
        "The Hub cannot be opened from this window because its start options are invalid; "
        + "it opens from the Start menu entry \"Claude Cockpit\".";

    public override string ArtifactTabToCentralFailed =>
        "The Hub did not open the artifact as a tab; details are in the log.";

    public override string ArtifactCentralWait => "The artifact opens in the Hub as soon as you release Ctrl.";

    public override string WebView2MissingText =>
        "The Microsoft Edge WebView2 runtime that the Cockpit's interface needs is missing. Restart the Cockpit after installing it.";

    public override string WebView2DownloadButton => "Download the WebView2 runtime";

    public override string ArchiveLocationsNotSaved(string reason) => $"The storage locations were not saved ({reason}).";

    public override string ArchiveChooseFolderAction => "Choose folder…";

    public override string BackgroundName(string? jobId) =>
        string.IsNullOrEmpty(jobId) ? "Background session" : $"Background session {jobId}";

    public override string ClaudeNotFound => "Claude Code was not found. Installation: https://code.claude.com/docs/en/setup";

    public override string ConPtyFailed(string message) => "The pseudo console (ConPTY) could not be loaded: " + message;

    public override string DevToolsRestart => "The \"devTools\" setting only takes effect after the Cockpit restarts.";

    public override string ClaudeStartFailed(string reason, string program, string folder) =>
        $"Claude could not be started: {reason} Program: \"{program}\", working folder: \"{folder}\".";

    public override string ClaudeUpdating =>
        "Claude Code is being updated right now – claude.exe is not a Windows program yet (during an update via npm " +
        "a placeholder sits there). Choose \"Restart\" in a few seconds; if the notice stays, reinstall Claude Code.";

    public override string ArchiveFolderDialogTitle => "Choose the archive storage location";
}
