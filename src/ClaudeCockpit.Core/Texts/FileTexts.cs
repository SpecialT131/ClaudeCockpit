// FileTexts.cs – Texte zu Dateien, Editor, git, Vorschau und Ordnersuche, je Sprache eine Klasse
// Stand: 2026-12-06
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte zu Dateien, Editor, git, Vorschau und Suche in der aktuellen Sprache.</summary>
public abstract class FileTexts
{
    private static readonly FileTexts De = new FileTextsDe();
    private static readonly FileTexts En = new FileTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static FileTexts Current => UiText.Pick(De, En);

    /// <summary>Hinweis, wenn ein <c>file:</c>-Link auf eine Datei zeigt, die es nicht gibt.</summary>
    public abstract string FileNotFound(string path);

    /// <summary>Hinweis, wenn ein Pfad die Pfadregel nicht besteht (4.5 Schritt 1).</summary>
    public abstract string PathDenied { get; }

    /// <summary>Das Programm besteht die Pfadregel nicht.</summary>
    public abstract string EditorPathDenied { get; }

    /// <summary><c>.cmd</c>/<c>.bat</c> als Editor ohne <c>editor.allowScriptLauncher</c>.</summary>
    public abstract string EditorScriptRefused { get; }

    /// <summary><c>.ps1</c> als Editor.</summary>
    public abstract string EditorPs1Refused { get; }

    /// <summary>Der Dateiname enthält ein Zeichen, das <c>cmd.exe</c> auswertet.</summary>
    public abstract string EditorBatchChars { get; }

    /// <summary>Programm ohne Endung <c>.exe</c>.</summary>
    public abstract string EditorNotExe { get; }

    /// <summary><c>editor.preset</c> <c>custom</c> ohne <c>editor.path</c>.</summary>
    public abstract string EditorCustomWithoutPath { get; }

    /// <summary><c>editor.args</c> ohne <c>{file}</c>.</summary>
    public abstract string EditorArgsWithoutFile { get; }

    /// <summary>Die Datei aus <c>editor.path</c> fehlt.</summary>
    public abstract string EditorPathMissing { get; }

    /// <summary>Der Start des Editors scheiterte.</summary>
    public abstract string EditorStartFailed { get; }

    /// <summary>Zustand <c>no-git</c>.</summary>
    public abstract string GitNotFound { get; }

    /// <summary>Zustand <c>too-old</c> („git ≥ 2.45 nötig“).</summary>
    public abstract string GitTooOld { get; }

    /// <summary>Zustand <c>error</c>: Exit-Code ≠ 0, bei <c>null</c> das Zeitlimit.</summary>
    public abstract string GitFailed(int? exitCode);

    /// <summary>Zustand <c>error</c>: Ausgabe über der Grenze.</summary>
    public abstract string GitFailedTooLarge { get; }

    /// <summary>Antwort <c>git-diff</c> ohne Zeilen.</summary>
    public abstract string GitDiffFailed { get; }

    /// <summary>Grund einer Vorschau: von einem anderen Programm gesperrt.</summary>
    public abstract string PreviewLocked { get; }

    /// <summary>Grund einer Vorschau: kein Zugriff.</summary>
    public abstract string PreviewNoAccess { get; }

    /// <summary>Grund einer Vorschau: der Pfad ist ein Ordner.</summary>
    public abstract string PreviewFolder { get; }

    /// <summary>Grund einer Vorschau: nicht lesbar.</summary>
    public abstract string PreviewUnreadable { get; }

    /// <summary>Fehler der Ordnersuche: der Arbeitsordner besteht die Pfadregel nicht.</summary>
    public abstract string SearchRootDenied { get; }

    /// <summary>Fehler der Ordnersuche: der Arbeitsordner lässt sich nicht auflisten.</summary>
    public abstract string SearchRootUnreadable { get; }

    /// <summary>Fehler der Ordnersuche nach einer unerwarteten Ausnahme.</summary>
    public abstract string SearchFailed { get; }

    /// <summary>Hinweis am Ende eines gekürzten mehrzeiligen Textes (mit führendem Zeilenumbruch).</summary>
    public abstract string CutMarker { get; }

    /// <summary>Hinweis statt eines Text-Diffs bei einer Binärdatei.</summary>
    public abstract string BinaryHint { get; }

    /// <summary>Letzte Zeile eines gekürzten Diffs („… 5 weitere Zeilen“).</summary>
    public abstract string MoreLines(long hidden);

    /// <summary>Trenner „alt“ in der Anzeige einer Änderung (Edit).</summary>
    public abstract string EditOld { get; }

    /// <summary>Trenner „neu“ in der Anzeige einer Änderung (Edit).</summary>
    public abstract string EditNew { get; }

    /// <summary>Grund, wenn die Datei weder im Arbeitsordner liegt noch ein Workfile der Sitzung ist.</summary>
    public abstract string OutsideRoot { get; }

    /// <summary>Grund, wenn die Pfadregel oder die Sperre der Datenströme den Pfad ablehnt.</summary>
    public abstract string PathBlocked { get; }

    /// <summary>Titel des Dialogs „Anderes Programm“.</summary>
    public abstract string ChooseProgramTitle { get; }

    /// <summary>Filter des Dialogs: nur <c>.exe</c>.</summary>
    public abstract string ExeFilter { get; }

    /// <summary>Filter des Dialogs: <c>.exe</c>, <c>.cmd</c>, <c>.bat</c>.</summary>
    public abstract string ExeAndScriptFilter { get; }

    /// <summary>Zeitlimit von <c>git status</c> in Sekunden (eine Stelle: <see cref="GitStatusReader.RunTimeout"/>).</summary>
    protected static string TimeoutSeconds => ((int)GitStatusReader.RunTimeout.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Grenze der Ausgabe von <c>git status</c> in MiB (eine Stelle: <see cref="GitStatusReader.MaxOutputBytes"/>).</summary>
    protected static string MaxOutputMiB => (GitStatusReader.MaxOutputBytes / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Kleinste git-Version mit zwei Stellen („2.45“).</summary>
    protected static string MinVersionText => GitStatusReader.MinVersion.ToString(2);
}
