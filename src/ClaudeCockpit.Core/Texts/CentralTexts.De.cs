// CentralTexts.De.cs – deutsche Texte der Zentrale im Kern (wörtlich aus HostTexts, Stand main)
// Stand: 2026-12-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Texts;

internal sealed class CentralTextsDe : CentralTexts
{
    public override string CentralPrefsNotSaved(string reason) =>
        $"Die Ansicht der Zentrale wurde nicht gespeichert ({reason}).";

    public override string HideFailed => "Das Projekt ließ sich nicht ausblenden. Bitte gleich noch einmal versuchen.";

    public override string UnhideFailed => "Das Projekt ließ sich nicht einblenden. Bitte gleich noch einmal versuchen.";

    public override string PrereqClaudeMissing => "Claude Code installieren, danach „Erneut prüfen“.";

    public override string PrereqGitMissing => "git nicht gefunden – die Git-Anzeige bleibt aus.";

    public override string PrereqGitTooOld(Version found) =>
        $"git {VersionText.Format(found)} ist zu alt (ab {GitStatusReader.MinVersion.ToString(2)}).";

    public override string PrereqEditorMissing => "Kein Editor gefunden – „In Editor öffnen“ fragt dann nach.";

    public override string PrereqWebView2Missing => "WebView2-Laufzeit installieren, danach „Erneut prüfen“.";

    public override string PrereqNotFound => "nicht gefunden";

    public override string PrereqEditorConfigured => "eingestellt";

    public override string StartFolderNotFound(string path) => $"Ordner nicht gefunden: {path}";

    public override string StartDropNoFolder => "Bitte einen Ordner hierher ziehen.";

    public override string StartPickTitle => "Ordner wählen, in dem Claude arbeiten soll";

    public override string HandoffFailed => "Das Cockpit für diesen Ordner ließ sich nicht starten; Einzelheiten stehen im Protokoll.";

    public override string CentralSessionElsewhere =>
        "Diese Sitzung läuft schon in einem anderen Programm; die Zentrale startet sie nicht ein zweites Mal.";

    public override string CentralSessionInBackground => "Diese Sitzung läuft im Hintergrund – „Anhängen“ statt „Fortsetzen“.";

    public override string CentralSessionGone =>
        "Diese Hintergrund-Sitzung lässt sich nicht mehr öffnen – Claude hat kein Protokoll mehr dazu. Entfernen im Terminal mit „claude rm“ und ihrer Kennung.";

    public override string CentralSessionNoFolder =>
        "Die Zentrale kennt den Ordner dieser Sitzung nicht und kann sie deshalb nicht fortsetzen. Eine neue Sitzung beginnst du mit „Ordner öffnen …“.";

    public override string CentralRecoveryFailedText =>
        "Die Anzeige der Zentrale konnte nicht wiederhergestellt werden. Laufende Cockpits sind davon nicht betroffen.";

    public override string CentralStartBusy => "Ein Cockpit startet noch – gleich noch einmal versuchen.";

    public override string CentralArtifactUnknown => "Dieses Artefakt kennt das Verzeichnis nicht mehr – die Liste wird gleich neu gelesen.";

    public override string CentralArchiveUnreadable => "Das Agenten-Archiv lässt sich gerade nicht lesen. „Im Archiv öffnen“ geht wieder, sobald ein Ablageort erreichbar ist.";

    public override string CentralDisplayFailedText =>
        "Die Anzeige der Zentrale ließ sich nicht einrichten. „Erneut versuchen“ baut sie neu auf; hilft das nicht, die Zentrale " +
        "schließen und neu starten. Laufende Cockpits sind davon nicht betroffen.";

    public override string CentralSideFull(int columns) =>
        $"Mehr passt nicht nebeneinander – höchstens {N(columns)} Spalten im Rahmen.";

    public override string CentralSideTerminal => "Diese Sitzung läuft in einem anderen Programm – nebeneinander geht nur mit Cockpits.";

    public override string CentralSideBackground => "Eine Hintergrund-Sitzung kommt erst nach „Anhängen“ ins Nebeneinander.";

    public override string CentralSideNoFolder => "Ordner unbekannt – diese Sitzung kann nicht nebeneinander liegen.";

    public override string CentralSideTooNarrow => "Der Rahmen ist zu schmal für ein Nebeneinander.";

    public override string CentralFrameShrunk(int first, int last)
    {
        if (last <= first) return $"Der Rahmen ist schmaler geworden – Spalte {N(first)} liegt jetzt dahinter im Rahmen.";
        var columns = Enumerable.Range(first, last - first + 1).Select(N).ToList();
        var list = string.Join(", ", columns.Take(columns.Count - 1)) + " und " + columns[^1];
        return $"Der Rahmen ist schmaler geworden – Spalten {list} liegen jetzt dahinter im Rahmen.";
    }

    public override string CentralFrameNoAnswer => "Das Cockpit hat nicht geantwortet – es ist vielleicht schon geschlossen.";

    public override string CentralFrameRefused =>
        "Das Cockpit passt nicht in den Rahmen – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.";

    public override string CentralFrameStartOutside =>
        "Das Cockpit startet außerhalb des Rahmens – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.";

    public override string CentralFileOutsideFolder => "Die Zentrale öffnet nur Dateien im Ordner des gewählten Projekts.";

    public override string CentralFilesUnavailable =>
        "Die Dateien sind gerade nicht verfügbar – im Bereich „Dateien“ ein Projekt mit bekanntem Ordner wählen.";
}
