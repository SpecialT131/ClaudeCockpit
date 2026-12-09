// FileTexts.De.cs – deutsche Texte zu Dateien, Editor, git, Vorschau und Suche (wörtlich aus HostTexts u. a.)
// Stand: 2026-12-06
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class FileTextsDe : FileTexts
{
    public override string FileNotFound(string path) => $"Datei nicht gefunden: {path}";

    public override string PathDenied => "Pfad gesperrt: Das Cockpit öffnet nur Dateien auf lokalen Laufwerken.";

    public override string EditorPathDenied => "editor.path muss ein absoluter Pfad auf einem lokalen Laufwerk sein.";

    public override string EditorScriptRefused => "Skript-Starter (.cmd, .bat) als Editor sind ausgeschaltet (Einstellung editor.allowScriptLauncher).";

    public override string EditorPs1Refused => "PowerShell-Skripte (.ps1) startet das Cockpit nie als Editor.";

    public override string EditorBatchChars => "Der Dateiname enthält Zeichen, die ein Skript-Starter verfälschen würde (% ^ & ! \" < > |). Bitte einen Editor mit .exe wählen.";

    public override string EditorNotExe => "Als Editor startet das Cockpit nur Programme mit der Endung .exe.";

    public override string EditorCustomWithoutPath => "editor.preset „custom“ braucht editor.path.";

    public override string EditorArgsWithoutFile => "editor.args braucht {file}.";

    public override string EditorPathMissing => "Der Editor aus editor.path wurde nicht gefunden; das Cockpit sucht selbst einen.";

    public override string EditorStartFailed => "Der Editor ließ sich nicht starten; Einzelheiten stehen im Protokoll.";

    public override string GitNotFound => "git wurde nicht gefunden (Einstellung git.path oder git.exe im PATH).";

    public override string GitTooOld => $"git ≥ {MinVersionText} nötig";

    public override string GitFailed(int? exitCode) => exitCode is { } code
        ? string.Create(CultureInfo.InvariantCulture, $"git status ist fehlgeschlagen (Exit-Code {code}).")
        : $"git status ist fehlgeschlagen (Zeitlimit {TimeoutSeconds} s).";

    public override string GitFailedTooLarge => $"git status ist fehlgeschlagen (Ausgabe über {MaxOutputMiB} MiB).";

    public override string GitDiffFailed => "Der Diff gegen HEAD ist nicht verfügbar.";

    public override string PreviewLocked => "von einem anderen Programm gesperrt";

    public override string PreviewNoAccess => "kein Zugriff";

    public override string PreviewFolder => "ein Ordner, keine Datei";

    public override string PreviewUnreadable => "nicht lesbar";

    public override string SearchRootDenied => "Der Arbeitsordner lässt sich nicht durchsuchen (kein lokales Laufwerk).";

    public override string SearchRootUnreadable => "Arbeitsordner nicht lesbar.";

    public override string SearchFailed => "Suche abgebrochen: Fehler beim Lesen des Ordners.";

    public override string CutMarker => "\n… (gekürzt)";

    public override string BinaryHint => "Binärdatei: kein Text-Diff";

    public override string MoreLines(long hidden) =>
        string.Create(CultureInfo.InvariantCulture, $"… {hidden} weitere Zeilen");

    public override string EditOld => "— alt —";

    public override string EditNew => "— neu —";

    public override string OutsideRoot => "außerhalb des Arbeitsordners";

    public override string PathBlocked => "Pfad gesperrt";

    public override string ChooseProgramTitle => "Programm zum Öffnen wählen";

    public override string ExeFilter => "Programme (*.exe)|*.exe";

    public override string ExeAndScriptFilter => "Programme (*.exe, *.cmd, *.bat)|*.exe;*.cmd;*.bat";
}
