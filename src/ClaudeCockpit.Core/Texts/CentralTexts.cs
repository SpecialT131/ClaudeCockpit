// CentralTexts.cs – Texte der Zentrale im Kern (Hinweise, Voraussetzungen, Übergabe, Rahmen), je Sprache eine Klasse
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte der Zentrale im Kern in der aktuellen Sprache.</summary>
public abstract class CentralTexts
{
    private static readonly CentralTexts De = new CentralTextsDe();
    private static readonly CentralTexts En = new CentralTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static CentralTexts Current => UiText.Pick(De, En);

    /// <summary>Meldung, wenn die Ansicht der Zentrale (Ordnung, Zeitraum, „Nur aktive“) nicht gespeichert wurde.</summary>
    public abstract string CentralPrefsNotSaved(string reason);

    /// <summary>Hinweis, wenn „Projekt ausblenden“ nicht geschrieben werden konnte.</summary>
    public abstract string HideFailed { get; }

    /// <summary>Hinweis, wenn „Wieder einblenden“ nicht geschrieben werden konnte.</summary>
    public abstract string UnhideFailed { get; }

    // ---- Voraussetzungen der Startseite

    /// <summary>Hinweis, wenn Claude Code fehlt.</summary>
    public abstract string PrereqClaudeMissing { get; }

    /// <summary>Hinweis, wenn git fehlt.</summary>
    public abstract string PrereqGitMissing { get; }

    /// <summary>Hinweis zu einem git unter der Mindestversion (<paramref name="found"/> = gefundene Version).</summary>
    public abstract string PrereqGitTooOld(Version found);

    /// <summary>Hinweis, wenn weder ein Editor gefunden noch einer eingestellt ist.</summary>
    public abstract string PrereqEditorMissing { get; }

    /// <summary>Hinweis, wenn die WebView2-Laufzeit fehlt.</summary>
    public abstract string PrereqWebView2Missing { get; }

    /// <summary>Kurztext der Zeile, wenn nichts gefunden wurde.</summary>
    public abstract string PrereqNotFound { get; }

    /// <summary>Kurztext der Zeile, wenn der Editor eingestellt, aber nicht erkannt ist.</summary>
    public abstract string PrereqEditorConfigured { get; }

    // ---- Übergabe an ein neues Cockpit

    /// <summary>Hinweis, wenn der Ordner aus <c>start-open</c> fehlt; der Pfad steht nur im Hinweis.</summary>
    public abstract string StartFolderNotFound(string path);

    /// <summary>Hinweis, wenn unter den gezogenen Dateien kein Ordner war.</summary>
    public abstract string StartDropNoFolder { get; }

    /// <summary>Titel des Ordnerdialogs von „Ordner öffnen …“.</summary>
    public abstract string StartPickTitle { get; }

    /// <summary>Hinweis, wenn das neue Cockpit nicht startet.</summary>
    public abstract string HandoffFailed { get; }

    // ---- Hinweise der Zentrale vor „Fortsetzen“ und Ersatzanzeigen

    /// <summary>Sitzung läuft außerhalb des Cockpits.</summary>
    public abstract string CentralSessionElsewhere { get; }

    /// <summary>Sitzung läuft im Hintergrund.</summary>
    public abstract string CentralSessionInBackground { get; }

    /// <summary>Verwaiste Hintergrund-Sitzung.</summary>
    public abstract string CentralSessionGone { get; }

    /// <summary>Sitzung ohne bekannten Ordner.</summary>
    public abstract string CentralSessionNoFolder { get; }

    /// <summary>Ersatzanzeige nach zu vielen Abstürzen des Browserprozesses.</summary>
    public abstract string CentralRecoveryFailedText { get; }

    /// <summary>Hinweisleiste, wenn ein Start verworfen wird, weil ein anderer noch läuft.</summary>
    public abstract string CentralStartBusy { get; }

    /// <summary>Hinweisleiste, wenn ein Artefakt-Schlüssel der Tabelle unbekannt ist.</summary>
    public abstract string CentralArtifactUnknown { get; }

    /// <summary>Hinweis, wenn sich beim Öffnen des Archivfensters kein Ablageort lesen lässt.</summary>
    public abstract string CentralArchiveUnreadable { get; }

    /// <summary>Ersatzanzeige nach einem anderen Fehler beim Einrichten der Anzeige.</summary>
    public abstract string CentralDisplayFailedText { get; }

    // ---- Rahmen der Zentrale

    /// <summary>Strg+Klick über die Grenze des Nebeneinanders (<paramref name="columns"/> = höchstens so viele Spalten; ab 2).</summary>
    public abstract string CentralSideFull(int columns);

    /// <summary>Sitzung außerhalb des Cockpits kann nicht nebeneinander liegen.</summary>
    public abstract string CentralSideTerminal { get; }

    /// <summary>Laufende Hintergrund-Sitzung kann nicht nebeneinander liegen.</summary>
    public abstract string CentralSideBackground { get; }

    /// <summary>Sitzung ohne bekannten Ordner kann nicht nebeneinander liegen.</summary>
    public abstract string CentralSideNoFolder { get; }

    /// <summary>Rahmen zu schmal für ein Nebeneinander (nur eine Spalte passt).</summary>
    public abstract string CentralSideTooNarrow { get; }

    /// <summary>Der Rahmen wurde schmaler; die Spalte <paramref name="column"/> liegt jetzt dahinter.</summary>
    public string CentralFrameShrunk(int column) => CentralFrameShrunk(column, column);

    /// <summary>Der Rahmen wurde schmaler; die Spalten <paramref name="first"/> bis <paramref name="last"/> liegen jetzt dahinter.</summary>
    public abstract string CentralFrameShrunk(int first, int last);

    /// <summary>Ein Befehl „lösen“ bzw. „in den Rahmen“ erreichte das Cockpit nicht.</summary>
    public abstract string CentralFrameNoAnswer { get; }

    /// <summary>Das Rechteck des Rahmens liegt auf keinem Bildschirm oder ist zu klein.</summary>
    public abstract string CentralFrameRefused { get; }

    /// <summary>Start aus der Zentrale bei ungültiger Rahmenfläche außerhalb des Rahmens.</summary>
    public abstract string CentralFrameStartOutside { get; }

    /// <summary>Pfad außerhalb des Ordners der Auswahl im Bereich „Dateien“.</summary>
    public abstract string CentralFileOutsideFolder { get; }

    /// <summary>Bereich „Dateien“ ohne Projekt oder ohne bekannten Ordner.</summary>
    public abstract string CentralFilesUnavailable { get; }

    /// <summary>Ganze Zahl ohne Kultur (InvariantCulture), wie bisher in den Hinweisen des Rahmens.</summary>
    protected static string N(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
