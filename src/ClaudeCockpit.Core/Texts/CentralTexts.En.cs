// CentralTexts.En.cs – englische Texte der Zentrale im Kern
// Stand: 2026-12-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Texts;

internal sealed class CentralTextsEn : CentralTexts
{
    public override string CentralPrefsNotSaved(string reason) =>
        $"The Hub view was not saved ({reason}).";

    public override string HideFailed => "The project could not be hidden. Please try again in a moment.";

    public override string UnhideFailed => "The project could not be shown again. Please try again in a moment.";

    public override string PrereqClaudeMissing => "Install Claude Code, then choose \"Check again\".";

    public override string PrereqGitMissing => "git not found – the git display stays off.";

    public override string PrereqGitTooOld(Version found) =>
        $"git {VersionText.Format(found)} is too old ({GitStatusReader.MinVersion.ToString(2)} or later).";

    public override string PrereqEditorMissing => "No editor found – \"Open in editor\" will ask instead.";

    public override string PrereqWebView2Missing => "Install the WebView2 runtime, then choose \"Check again\".";

    public override string PrereqNotFound => "not found";

    public override string PrereqEditorConfigured => "configured";

    public override string StartFolderNotFound(string path) => $"Folder not found: {path}";

    public override string StartDropNoFolder => "Please drop a folder here.";

    public override string StartPickTitle => "Choose the folder where Claude should work";

    public override string HandoffFailed => "The Cockpit for this folder could not be started; details are in the log.";

    public override string CentralSessionElsewhere =>
        "This session is already running in another program; the Hub does not start it a second time.";

    public override string CentralSessionInBackground => "This session is running in the background – use \"Attach\" instead of \"Resume\".";

    public override string CentralSessionGone =>
        "This background session can no longer be opened – Claude has no transcript for it anymore. Remove it in the terminal with \"claude rm\" and its ID.";

    public override string CentralSessionNoFolder =>
        "The Hub does not know the folder of this session and so cannot resume it. Start a new session with \"Open folder…\".";

    public override string CentralRecoveryFailedText =>
        "The Hub display could not be restored. Running Cockpits are not affected.";

    public override string CentralStartBusy => "A Cockpit is still starting – try again in a moment.";

    public override string CentralArtifactUnknown => "The directory no longer knows this artifact – the list will be re-read shortly.";

    public override string CentralArchiveUnreadable => "The agent archive cannot be read right now. \"Open in archive\" works again as soon as a storage location is reachable.";

    public override string CentralDisplayFailedText =>
        "The Hub display could not be set up. \"Try again\" rebuilds it; if that does not help, close the Hub and start it again. " +
        "Running Cockpits are not affected.";

    // Nur in der Mehrzahl: bei einer Spalte nimmt der einzige Aufrufer CentralSideTooNarrow (CentralSessionActions.Frame.cs).
    public override string CentralSideFull(int columns) =>
        $"No more fit side by side – at most {N(columns)} columns in the frame.";

    public override string CentralSideTerminal => "This session is running in another program – side by side only works with Cockpits.";

    public override string CentralSideBackground => "A background session can only go side by side after \"Attach\".";

    public override string CentralSideNoFolder => "Folder unknown – this session cannot go side by side.";

    public override string CentralSideTooNarrow => "The frame is too narrow for side by side.";

    public override string CentralFrameShrunk(int first, int last)
    {
        if (last <= first) return $"The frame got narrower – column {N(first)} is now behind the others in the frame.";
        var columns = Enumerable.Range(first, last - first + 1).Select(N).ToList();
        var list = columns.Count == 2
            ? columns[0] + " and " + columns[1]
            : string.Join(", ", columns.Take(columns.Count - 1)) + ", and " + columns[^1];
        return $"The frame got narrower – columns {list} are now behind the others in the frame.";
    }

    public override string CentralFrameNoAnswer => "The Cockpit did not respond – it may already be closed.";

    public override string CentralFrameRefused =>
        "The Cockpit does not fit in the frame – the Hub is too small or is not on any screen.";

    public override string CentralFrameStartOutside =>
        "The Cockpit starts outside the frame – the Hub is too small or is not on any screen.";

    public override string CentralFileOutsideFolder => "The Hub only opens files in the folder of the selected project.";

    public override string CentralFilesUnavailable =>
        "The files are not available right now – in the Files area, choose a project with a known folder.";
}
