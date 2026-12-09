// ArchiveTexts.cs – Texte des Archivs im Kern (Verweigerungen, Hinweise, Meldungen), je Sprache eine Klasse
// Zweck: Muster wie BadgeTexts und CentralTexts. Ein Mitglied heißt wie die ersetzte
//        Konstante bzw. das ersetzte HostTexts-Mitglied und hat dieselben Parameter; die alten Konstanten sind statische
//        Eigenschaften gleichen Namens (=> ArchiveTexts.Current.X), HostTexts bleibt Fassade. Nicht zu verwechseln mit
//        ArchiveText (Namensraum Archive: Textteile des Index, Normalisieren). Zahlen formatiert der Texttyp mit
//        UiText.FormatCulture wie ArchivePacker.Gigabytes. Eigene Verweigerungen tragen einen Code;
//        verglichen wird nie ein Text. Das Protokoll des Archivs gehört nie hierher.
// Stand: 2026-12-07
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte des Archivs im Kern in der aktuellen Sprache.</summary>
public abstract class ArchiveTexts
{
    private static readonly ArchiveTexts De = new ArchiveTextsDe();
    private static readonly ArchiveTexts En = new ArchiveTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static ArchiveTexts Current => UiText.Pick(De, En);

    // ---- Archivdienst (ArchiveWorker)

    /// <summary>Der Dienst läuft nicht.</summary>
    public abstract string NotRunningText { get; }

    /// <summary>Ein anderes Cockpit benutzt den Ablageort.</summary>
    public abstract string BusyText { get; }

    /// <summary>Der Ablageort ist nicht erreichbar.</summary>
    public abstract string UnreachableText { get; }

    /// <summary>Ungültiger Pfad.</summary>
    public abstract string InvalidPathText { get; }

    /// <summary>Ein anderes Cockpit legt den Index des gepackten Archivs an.</summary>
    public abstract string PackedLaterText { get; }

    /// <summary>Das Archiv hat einen anderen Stand (Schemaversion) als dieses Cockpit.</summary>
    public abstract string OtherVersionText { get; }

    // ---- Packen (ArchivePacker)

    /// <summary>Der Zeitraum reicht bis heute oder weiter.</summary>
    public abstract string FutureRefusal { get; }

    /// <summary>Im Zeitraum liegen keine Sitzungen.</summary>
    public abstract string EmptyRefusal { get; }

    /// <summary>Meldung der <see cref="IOException"/>, wenn der Platz beim Schreiben unter die Pause-Reserve fiele
    /// (erreicht das Fenster nur als Ersatztext, kein Code).</summary>
    public abstract string SpaceError { get; }

    /// <summary>Zu wenig Platz für das Aufräumen des Index; <paramref name="neededBytes"/> = Größe der Datenbank plus Reserve.</summary>
    public abstract string IndexSpaceRefusal(long neededBytes);

    // ---- Verschieben (ArchiveMover)

    /// <summary>Das Ziel ist der Ablageort oder liegt in ihm oder enthält ihn.</summary>
    public abstract string NestedError { get; }

    /// <summary>Den Ablageort gibt es nicht.</summary>
    public abstract string MissingError { get; }

    /// <summary>Am Ziel liegt schon ein Archiv.</summary>
    public abstract string TargetArchiveError { get; }

    /// <summary>Das Ziel ist belegt (Sperre).</summary>
    public abstract string TargetBusyError { get; }

    /// <summary>Eine Datenbank am Ablageort ist noch geöffnet.</summary>
    public abstract string OpenDatabaseError { get; }

    /// <summary>Das Ziel liegt in Claudes Ordner (Ordner als Ablageort bzw. Ziel des Verschiebens).</summary>
    public abstract string UnderClaudeFolder { get; }

    /// <summary>Ein gepacktes Archiv liegt in Claudes Ordner.</summary>
    public abstract string UnderClaudeZip { get; }

    /// <summary>Am Ziel reicht der Platz nicht; <paramref name="neededBytes"/> = Größe plus Reserve.</summary>
    public abstract string TargetNeedsRoom(long neededBytes);

    /// <summary>Die Platte am Ziel ist voll gelaufen.</summary>
    public abstract string TargetNoRoom { get; }

    /// <summary>Am Ziel liegt schon eine Datei mit demselben Namen.</summary>
    public abstract string TargetNameTaken { get; }

    /// <summary>Die Prüfung der Kopie am Ziel schlug fehl.</summary>
    public abstract string CopyMismatch { get; }

    /// <summary>Anderer Fehler beim Verschieben; <paramref name="detail"/> ist die Meldung des Systems.</summary>
    public abstract string MoveFailedDetail(string detail);

    /// <summary>Verschoben, aber <paramref name="failed"/> Dateien am alten Ort ließen sich nicht löschen.</summary>
    public abstract string MoveLeftovers(int failed);

    // ---- Prüfung gewählter Pfade (ArchivePathRules)

    /// <summary>Als Ablageort gehen nur lokale Ordner.</summary>
    public abstract string NotLocalText { get; }

    /// <summary>Netzlaufwerke gehen nicht als Ablageort.</summary>
    public abstract string NetworkFolderText { get; }

    /// <summary>Gepackte Archive auf einem Netzlaufwerk öffnet das Cockpit nicht.</summary>
    public abstract string NetworkZipText { get; }

    /// <summary>Gepackte Archive öffnet das Cockpit nur von einem lokalen Laufwerk.</summary>
    public abstract string ZipNotLocalText { get; }

    // ---- Anfragen der Seite (ArchiveRequests, ArchiveQuery)

    /// <summary>Das Archiv hat sich während der Anfrage geändert.</summary>
    public abstract string ChangedText { get; }

    /// <summary>Die Anfrage ist gescheitert (Einzelheiten im Protokoll).</summary>
    public abstract string FailedText { get; }

    /// <summary>Der Agent liegt nicht (mehr) im Archiv.</summary>
    public abstract string UnknownAgentText { get; }

    /// <summary>Ein Suchbegriff ist kürzer als <see cref="ArchiveQuery.MinTermChars"/>.</summary>
    public abstract string TermTooShort { get; }

    // ---- Hinweise des Archivdienstes (ArchiveSchedule)

    /// <summary>Das Archiv wurde am Standardort eingerichtet.</summary>
    public abstract string SetUpText(string folder);

    /// <summary>Wenig Platz; <paramref name="freeBytes"/> null = voller Datenträger (ohne Zahl).</summary>
    public abstract string SpaceText(long? freeBytes, string drive);

    /// <summary>Zu wenig Platz für das Archiv am Standardort.</summary>
    public abstract string RoomText(ArchiveRoom room);

    // ---- Meldungen des Archivfensters (Fassade HostTexts)

    /// <summary>Hinweis vor dem Öffnen einer Datei, die es nicht mehr gibt (nur der Name).</summary>
    public abstract string ArchiveFileGone(string name);

    /// <summary>Packen scheiterte (Ersatztext).</summary>
    public abstract string ArchivePackFailed { get; }

    /// <summary>Das gepackte Archiv ließ sich nicht öffnen (Ersatztext).</summary>
    public abstract string ArchiveOpenPackedFailed { get; }

    /// <summary>Verschieben scheiterte (Ersatztext).</summary>
    public abstract string ArchiveMoveFailed { get; }

    /// <summary>Archiv verschoben (<paramref name="files"/> Dateien).</summary>
    public abstract string ArchiveMoved(int files);

    /// <summary>Verschoben, aber die Ablageorte wurden nicht gespeichert.</summary>
    public abstract string ArchiveMovedNotSaved(string target, string reason);

    /// <summary>„Ja“ beim Ordnerwechsel, aber am Ziel reicht der Platz nicht mehr.</summary>
    public abstract string ArchiveMoveNoRoom { get; }

    // ---- Ereignistitel des Archivs (ArchiveEvents, ArchiveStrand; Titel aus Claudes Daten bleiben unverändert)

    /// <summary>Ereignistitel „Befehl“.</summary>
    public abstract string EventCommand { get; }

    /// <summary>Ereignistitel „Überlegung“.</summary>
    public abstract string EventThinking { get; }

    /// <summary>Ereignistitel „Text“.</summary>
    public abstract string EventText { get; }

    /// <summary>Ereignistitel „API-Fehler“.</summary>
    public abstract string EventApiError { get; }

    /// <summary>Ereignistitel „Zusammenfassung“.</summary>
    public abstract string EventSummary { get; }

    /// <summary>Ereignistitel „Hinweis“.</summary>
    public abstract string EventNote { get; }

    /// <summary>Ereignistitel „Du“.</summary>
    public abstract string EventYou { get; }

    /// <summary>Ereignistitel „Auftrag“.</summary>
    public abstract string EventPrompt { get; }

    /// <summary>Ereignistitel „Protokollnachricht“.</summary>
    public abstract string EventLogMessage { get; }

    /// <summary>Ereignistitel „Hintergrundaufgabe“.</summary>
    public abstract string EventBackgroundTask { get; }

    /// <summary>Ereignistitel „Agent“.</summary>
    public abstract string EventAgent { get; }

    /// <summary>Ereignistitel „Ergebnis“.</summary>
    public abstract string EventResult { get; }

    /// <summary>Ereignistitel „Nachricht“.</summary>
    public abstract string EventMessage { get; }

    /// <summary>Ereignistitel „unterbrochen“.</summary>
    public abstract string EventInterrupted { get; }

    /// <summary>Ereignistitel „abgelehnt“.</summary>
    public abstract string EventRejected { get; }

    /// <summary>Ereignistitel „Sonstiges“.</summary>
    public abstract string EventOther { get; }

    /// <summary>Ereignistitel „unbekannt“.</summary>
    public abstract string EventUnknown { get; }

    /// <summary>Ereignistitel „Block“.</summary>
    public abstract string EventBlock { get; }

    // ---- Dialoge des Archivfensters (ArchiveWindow)

    /// <summary>Titel des Dialogs „Gepacktes Archiv öffnen“.</summary>
    public abstract string OpenPackedTitle { get; }

    /// <summary>Dateifilter des Dialogs (Anzeige|Muster).</summary>
    public abstract string PackedFilter { get; }

    /// <summary>Titel des Dialogs für den Ordner eines neuen Projekts.</summary>
    public abstract string ChooseProjectFolderTitle { get; }

    /// <summary>Titel des Dialogs für den Ablageort eines Projekts.</summary>
    public abstract string ChooseProjectLocationTitle { get; }


    /// <summary>Ganze Zahl ohne Kultur (InvariantCulture), wie bisher in den Meldungen.</summary>
    protected static string N(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>frei in GiB mit einer Stelle (abgerundet), nötig in ganzen GiB (aufgerundet).</summary>
    protected static (string Free, string Needed) RoomFigures(ArchiveRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        const long gib = 1L << 30;
        var needed = Math.Max(0, room.NeededBytes);
        var neededGib = needed / gib + (needed % gib == 0 ? 0 : 1);
        return (ArchiveSchedule.Gigabytes(room.FreeBytes), neededGib.ToString(UiText.FormatCulture));
    }
}
