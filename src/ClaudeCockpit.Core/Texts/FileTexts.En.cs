// FileTexts.En.cs – englische Texte zu Dateien, Editor, git, Vorschau und Suche (Glossar: working folder, preview, editor)
// Stand: 2026-12-06
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class FileTextsEn : FileTexts
{
    public override string FileNotFound(string path) => $"File not found: {path}";

    public override string PathDenied => "Path blocked: the Cockpit only opens files on local drives.";

    public override string EditorPathDenied => "editor.path must be an absolute path on a local drive.";

    public override string EditorScriptRefused => "Script launchers (.cmd, .bat) are turned off as editors (setting editor.allowScriptLauncher).";

    public override string EditorPs1Refused => "The Cockpit never starts PowerShell scripts (.ps1) as an editor.";

    public override string EditorBatchChars => "The file name contains characters that a script launcher would misread (% ^ & ! \" < > |). Please choose an editor with .exe.";

    public override string EditorNotExe => "The Cockpit only starts programs ending in .exe as an editor.";

    public override string EditorCustomWithoutPath => "editor.preset \"custom\" needs editor.path.";

    public override string EditorArgsWithoutFile => "editor.args needs {file}.";

    public override string EditorPathMissing => "The editor from editor.path was not found; the Cockpit looks for one itself.";

    public override string EditorStartFailed => "The editor could not be started; details are in the log.";

    public override string GitNotFound => "git was not found (setting git.path or git.exe on the PATH).";

    public override string GitTooOld => $"git ≥ {MinVersionText} required";

    public override string GitFailed(int? exitCode) => exitCode is { } code
        ? string.Create(CultureInfo.InvariantCulture, $"git status failed (exit code {code}).")
        : $"git status failed (time limit {TimeoutSeconds} s).";

    public override string GitFailedTooLarge => $"git status failed (output over {MaxOutputMiB} MiB).";

    public override string GitDiffFailed => "The diff against HEAD is not available.";

    public override string PreviewLocked => "locked by another program";

    public override string PreviewNoAccess => "no access";

    public override string PreviewFolder => "a folder, not a file";

    public override string PreviewUnreadable => "not readable";

    public override string SearchRootDenied => "The working folder cannot be searched (not a local drive).";

    public override string SearchRootUnreadable => "Working folder not readable.";

    public override string SearchFailed => "Search aborted: error reading the folder.";

    public override string CutMarker => "\n… (truncated)";

    public override string BinaryHint => "Binary file: no text diff";

    public override string MoreLines(long hidden) =>
        string.Create(CultureInfo.InvariantCulture, $"… {hidden} more line{(hidden == 1 ? "" : "s")}");

    public override string EditOld => "— old —";

    public override string EditNew => "— new —";

    public override string OutsideRoot => "outside the working folder";

    public override string PathBlocked => "path blocked";

    public override string ChooseProgramTitle => "Choose a program to open with";

    public override string ExeFilter => "Programs (*.exe)|*.exe";

    public override string ExeAndScriptFilter => "Programs (*.exe, *.cmd, *.bat)|*.exe;*.cmd;*.bat";
}
