// ArchiveTexts.De.cs – deutsche Texte des Archivs im Kern (wörtlich aus den Konstanten und HostTexts, Stand main)
// Stand: 2026-12-07
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Texts;

internal sealed class ArchiveTextsDe : ArchiveTexts
{
    public override string NotRunningText => "Der Archivdienst läuft nicht.";

    public override string BusyText => "Den Ablageort benutzt gerade ein anderes Cockpit.";

    public override string UnreachableText => "Der Ablageort ist nicht erreichbar.";

    public override string InvalidPathText => "Ungültiger Pfad.";

    public override string PackedLaterText =>
        "Den Index dieses gepackten Archivs legt gerade ein anderes Cockpit an; bitte später erneut öffnen.";

    public override string OtherVersionText => "Dieses Archiv hat einen anderen Stand als dieses Cockpit.";

    public override string FutureRefusal => "Der Zeitraum muss vor heute enden.";

    public override string EmptyRefusal => "Im Zeitraum liegen keine Sitzungen.";

    public override string SpaceError => "Zu wenig Platz zum Packen.";

    public override string IndexSpaceRefusal(long neededBytes) =>
        $"Zu wenig Platz: Für das Aufräumen des Index werden {ArchivePacker.Gigabytes(neededBytes)} GB gebraucht.";

    public override string NestedError => "Das Ziel darf weder der Ablageort sein noch in ihm liegen oder ihn enthalten.";

    public override string MissingError => "Den Ablageort gibt es nicht.";

    public override string TargetArchiveError => "Am Ziel liegt schon ein Archiv.";

    public override string TargetBusyError => "Das Ziel ist belegt.";

    public override string OpenDatabaseError => "Eine Datenbank am Ablageort ist noch geöffnet.";

    public override string UnderClaudeFolder => "Das Ziel liegt in Claudes Ordner; dort legt das Cockpit nichts an.";

    public override string UnderClaudeZip =>
        "Dieses gepackte Archiv liegt in Claudes Ordner. Dort legt das Cockpit nichts an – bitte die Datei zuerst an einen anderen Ort kopieren.";

    public override string TargetNeedsRoom(long neededBytes) =>
        $"Am Ziel ist nicht genug Platz: Gebraucht werden {ArchivePacker.Gigabytes(neededBytes)} GB.";

    public override string TargetNoRoom => "Am Ziel ist nicht genug Platz.";

    public override string TargetNameTaken => "Am Ziel liegt schon eine Datei mit demselben Namen.";

    public override string CopyMismatch => "Die Kopie am Ziel stimmt nicht mit dem Original überein.";

    public override string MoveFailedDetail(string detail) => "Verschieben fehlgeschlagen: " + detail;

    public override string MoveLeftovers(int failed) => $"Verschoben; am alten Ort ließen sich {N(failed)} Dateien nicht löschen.";

    public override string NotLocalText => "Als Ablageort gehen nur Ordner auf einem lokalen Laufwerk.";

    public override string NetworkFolderText =>
        "Netzlaufwerke gehen nicht als Ablageort: Die Datenbank des Archivs braucht ein lokales Laufwerk.";

    public override string NetworkZipText =>
        "Gepackte Archive auf einem Netzlaufwerk öffnet das Cockpit nicht – bitte die Datei zuerst auf ein lokales Laufwerk kopieren.";

    public override string ZipNotLocalText => "Gepackte Archive öffnet das Cockpit nur von einem lokalen Laufwerk.";

    public override string ChangedText => "Das Archiv hat sich gerade geändert – bitte erneut suchen.";

    public override string FailedText => "Die Anfrage an das Archiv ist gescheitert; Einzelheiten stehen im Protokoll.";

    public override string UnknownAgentText => "Dieser Agent liegt nicht (mehr) im Archiv.";

    public override string TermTooShort => "Jeder Suchbegriff braucht mindestens 3 Zeichen.";

    public override string SetUpText(string folder) =>
        $"Archiv eingerichtet: Gespräche werden in {folder} gesichert und sind in der Zentrale durchsuchbar – ändern über „Archiv“ › „Ablageorte …“.";

    public override string SpaceText(long? freeBytes, string drive) => freeBytes is { } free
        ? $"Wenig Platz für das Archiv: {ArchiveSchedule.Size(free)} frei auf {drive} – Zeitraum packen oder Ablageort ändern"
        : $"Wenig Platz für das Archiv auf {drive} – Zeitraum packen oder Ablageort ändern";

    public override string RoomText(ArchiveRoom room)
    {
        var (free, needed) = RoomFigures(room);
        // Endet das Laufwerk schon auf „:“ („C:“), steht kein zweiter Doppelpunkt dahinter.
        var separator = room.Drive.EndsWith(':') ? " " : ": ";
        return $"Zu wenig Platz für das Archiv auf {room.Drive}{separator}{free} GB frei, etwa {needed} GB nötig – anderen Ordner wählen";
    }

    public override string ArchiveFileGone(string name) => $"Die Datei gibt es nicht mehr: {name}";

    public override string ArchivePackFailed => "Packen gescheitert; Einzelheiten stehen im Protokoll.";

    public override string ArchiveOpenPackedFailed => "Das gepackte Archiv ließ sich nicht öffnen; Einzelheiten stehen im Protokoll.";

    public override string ArchiveMoveFailed => "Verschieben gescheitert; Einzelheiten stehen im Protokoll.";

    public override string ArchiveMoved(int files) => $"Archiv verschoben ({N(files)} Dateien).";

    public override string ArchiveMovedNotSaved(string target, string reason) =>
        $"Das Archiv liegt jetzt in {target}, aber die Ablageorte wurden nicht gespeichert ({reason}). Bitte {target} unter „Ablageorte …“ als Ort wählen.";

    public override string ArchiveMoveNoRoom => "Am Ziel ist zu wenig Platz zum Mitnehmen – nichts verschoben.";

    public override string EventCommand => "Befehl";

    public override string EventThinking => "Überlegung";

    public override string EventText => "Text";

    public override string EventApiError => "API-Fehler";

    public override string EventSummary => "Zusammenfassung";

    public override string EventNote => "Hinweis";

    public override string EventYou => "Du";

    public override string EventPrompt => "Auftrag";

    public override string EventLogMessage => "Protokollnachricht";

    public override string EventBackgroundTask => "Hintergrundaufgabe";

    public override string EventAgent => "Agent";

    public override string EventResult => "Ergebnis";

    public override string EventMessage => "Nachricht";

    public override string EventInterrupted => "unterbrochen";

    public override string EventRejected => "abgelehnt";

    public override string EventOther => "Sonstiges";

    public override string EventUnknown => "unbekannt";

    public override string EventBlock => "Block";

    public override string OpenPackedTitle => "Gepacktes Archiv öffnen";

    public override string PackedFilter => "Gepackte Archive (*.zip)|*.zip";

    public override string ChooseProjectFolderTitle => "Projektordner wählen";

    public override string ChooseProjectLocationTitle => "Ablageort für dieses Projekt wählen";
}
