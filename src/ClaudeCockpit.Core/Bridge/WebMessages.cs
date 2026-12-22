// WebMessages.cs – Nachrichtenprotokoll zwischen WebView2-Oberfläche (JS) und Host (C#)
// Zweck: Eine Stelle für alle Nachrichtentypen; testbar ohne WPF.
//        JS → Host: chrome.webview.postMessage(JSON-String)
//        Host → JS: CoreWebView2.PostWebMessageAsString(JSON-String)
//        agent-window-open und agent-window-target tragen optional bzw. immer „frame“ (null oder „background“).
//        Terminalbezogene Nachrichten tragen die Terminal-Kennung `term`.
//        Die Link-Regeln stehen in UrlPolicy.cs.
// Stand: 2026-12-22
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Guide;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Bridge;

public abstract record WebMessage;
public sealed record ReadyMessage(string Term, int Cols, int Rows) : WebMessage;
public sealed record InputMessage(string Term, string Data) : WebMessage;
/// <summary>Binärdaten (z. B. Maus im X10-Format) als Latin-1-String.</summary>
public sealed record BinaryMessage(string Term, string Data) : WebMessage;
public sealed record ResizeMessage(string Term, int Cols, int Rows) : WebMessage;
public sealed record TitleMessage(string Term, string Title) : WebMessage;
public sealed record NotifyMessage(string Term, string? Title, string Body) : WebMessage;
/// <summary>OSC 9;4: State 0 = aus, 1 = normal, 2 = Fehler, 3 = unbestimmt, 4 = pausiert.</summary>
public sealed record ProgressMessage(string Term, int State, int Value) : WebMessage;
/// <summary>OSC 7501: <c>Data</c> roh, so wie nach „7501;“ geschrieben (aus Claudes Ausgabe, nie ins
/// Protokoll); der Host liest sie mit <see cref="ClaudeCockpit.Core.Session.ProgramStatus.Parse"/>. Die Abfrage <c>?</c> beantwortet die Seite
/// selbst.</summary>
public sealed record ProgramStatusMessage(string Term, string Data) : WebMessage;
public sealed record ClipboardWriteMessage(string Term, string Text) : WebMessage;
public sealed record PasteRequestMessage(string Term) : WebMessage;
public sealed record BellMessage(string Term) : WebMessage;
/// <summary>Dateien ins Terminal gezogen; die Pfade liest der Host aus den AdditionalObjects der Nachricht.</summary>
public sealed record DropFilesMessage(string Term) : WebMessage;
/// <summary>Link öffnen (Strg+Klick); was geschieht, entscheidet <see cref="UrlPolicy.Classify"/>.</summary>
public sealed record OpenLinkMessage(string Uri) : WebMessage;
public sealed record AgentDetailRequest(string Id) : WebMessage;
public sealed record LogMessage(string Level, string Text) : WebMessage;
public sealed record CommandMessage(string Name) : WebMessage;

// ---- Pfade so, wie die Seite sie schickt; der Host prüft jeden selbst
//      (UrlPolicy.CheckLocalPath, Regel 13.6), bevor er ihn benutzt.

/// <summary>Datei im Editor öffnen; <c>Line</c> und <c>Column</c> 1-basiert, 1–10 000 000. Die Seite
/// schickt nie einen Befehl oder Programmpfad.</summary>
public sealed record OpenFileMessage(string Path, int Line, int Column) : WebMessage;
/// <summary>Datei im Explorer zeigen (<c>ShellActions.RevealInExplorer</c>).</summary>
public sealed record RevealFileMessage(string Path) : WebMessage;
/// <summary>Patches einer Datei aus der Sitzung anfordern.</summary>
public sealed record FileChangesRequest(string Path) : WebMessage;
/// <summary>Diff gegen HEAD für eine Datei ohne Patch aus den Workfiles.</summary>
public sealed record GitDiffRequest(string Path) : WebMessage;
/// <summary>Datei im Vorschau-Reiter <c>Tab</c> zeigen; der Host antwortet mit <c>preview</c>.</summary>
public sealed record PreviewOpenMessage(string Tab, string Path) : WebMessage;
/// <summary>Vorschau-Reiter geschlossen.</summary>
public sealed record PreviewCloseMessage(string Tab) : WebMessage;
/// <summary>Bild <c>Id</c> einer Markdown-Vorschau; <c>Path</c> hat die Seite aufgelöst.</summary>
public sealed record PreviewImageRequest(string Tab, string Id, string Path) : WebMessage;
/// <summary>Ordnersuche <c>Id</c> (≥ 1); bricht die laufende ab, <c>Query</c> "" = nur abbrechen.</summary>
public sealed record SearchRequest(int Id, string Query) : WebMessage;
/// <summary>Wahl aus „Öffnen mit …“ zur Anfrage <c>Request</c>: "" = abgebrochen, sonst Preset-Kennung oder
/// <c>other</c>; ob sie ein Editor ist, prüft der Host.</summary>
public sealed record EditorChosenMessage(int Request, string Choice) : WebMessage;
/// <summary>Nur Agentenfenster: Datei in der Vorschau des Hauptfensters zeigen.</summary>
public sealed record ShowInMainMessage(string Path, int? Line, string? Query, string? Anchor = null) : WebMessage;

// ---- Vorschau-Reiter abdocken; ohne Terminalbezug

/// <summary>Hauptseite: Reiter <c>Tab</c> mit der Datei <c>Path</c> in ein eigenes Fenster lösen. <c>Kind</c> genau
/// <c>doc</c>/<c>text</c>/<c>program</c>/<c>unknown</c>, sonst null; <c>State</c> die Ansicht (fehlend oder ungültig:
/// <see cref="PreviewViewState.Default"/>). Der Host prüft den Pfad mit <c>SessionPaths.CheckFilePath</c>.</summary>
public sealed record PreviewUndockMessage(string Tab, string Path, string? Kind, PreviewViewState State) : WebMessage;
/// <summary>Hauptseite: die Datei eines abgedockten Reiters im Vorschaufenster zeigen (Sprung zu Ansicht, Zeile, Suche,
/// Sprungmarke, Quelle); jedes Feld außer <c>Tab</c> optional (<c>View</c> genau <c>preview</c>/<c>changes</c>,
/// <c>DiffSource</c> genau <c>session</c>/<c>head</c>, sonst null).</summary>
public sealed record PreviewRevealRequest(string Tab, string? View, int? Line, string? Query, string? Anchor, string? DiffSource) : WebMessage;
/// <summary>Vorschauseite geladen (einmal je Laden); der Host antwortet mit dem Handschlag (<c>preview-init</c>). Ohne Felder.</summary>
public sealed record PreviewReadyMessage : WebMessage;
/// <summary>Vorschauseite: den Reiter <c>Tab</c> zurück in die Reiterleiste des Hauptfensters holen, mit der Ansicht
/// <c>State</c> (fehlend oder ungültig: <see cref="PreviewViewState.Default"/>).</summary>
public sealed record PreviewDockMessage(string Tab, PreviewViewState State) : WebMessage;

// ---- nur Hauptseite

/// <summary>Farbschema aus „⚙“ (<c>system</c>, <c>dark</c> oder <c>light</c>): der Host setzt es sofort für alle Fenster
/// und speichert <c>theme</c> in config.json.</summary>
public sealed record SetThemeMessage(string Theme) : WebMessage;
/// <summary>Menü ⚙ „Farben des Terminals“: <c>Scheme</c> = neuer Wert von <c>terminal.colorScheme</c>.</summary>
public sealed record SetTermSchemeMessage(string Scheme) : WebMessage;
/// <summary>Menü ⚙ „Fokus-Ansicht“: <c>On</c> = neuer Wert von <c>terminal.focusView</c>.</summary>
public sealed record FocusViewMessage(bool On) : WebMessage;
/// <summary>„Nicht mehr fragen“ am Hinweis der Fokus-Ansicht: <c>terminal.focusViewHint</c> aus.</summary>
public sealed record FocusViewHintOffMessage : WebMessage;

// ---- Links im Hauptterminal; nur die Hauptseite

/// <summary>Prüfung von Pfaden unter der Maus: <c>Id</c> ≥ 1 ordnet die Antwort <c>link-check-result</c> zu; höchstens
/// <see cref="WebMessageParser.MaxLinkCheckItems"/> Einträge (Pfadtext oder <c>file:</c>-Adresse) zu je höchstens
/// <see cref="WebMessageParser.MaxLinkChars"/> Zeichen, sonst wird die ganze Nachricht verworfen.</summary>
public sealed record LinkCheckMessage(int Id, IReadOnlyList<string> Items) : WebMessage;
/// <summary>Strg+Klick auf einen erkannten Link: genau eines von <c>Uri</c> (Web-, Artefakt- oder <c>file:</c>-Link)
/// und <c>Path</c> (Pfadtext, auch mit <c>:Zeile:Spalte</c>), je höchstens <see cref="WebMessageParser.MaxLinkChars"/> Zeichen.</summary>
public sealed record TerminalLinkOpenMessage(string? Uri, string? Path) : WebMessage;
/// <summary>Ein Eintrag von <c>link-check-result</c>: <c>Text</c> wie angefragt, <c>Kind</c> <c>markdown</c>, <c>file</c>, <c>folder</c> oder null.</summary>
public sealed record LinkCheckItem(string Text, string? Kind);
/// <summary>config.json im Editor öffnen (wie <c>open-file</c>, Zeile 1); fehlt sie, legt der Host <c>{}</c> an. Den Pfad
/// kennt nur der Host.</summary>
public sealed record OpenConfigMessage : WebMessage;

// ---- nur Hauptseite

/// <summary>Interesse an der Zeitleiste der Seitenleiste: Die Seite schickt sie beim ersten Zeigen
/// des Reiters „Nachrichten“; der Host antwortet mit <c>messages</c> und schiebt danach neue Versionen. Ohne Felder –
/// kein <c>agentId</c>: Die Runden eines Agenten reisen im <c>agent-detail</c>.</summary>
public sealed record MessagesRequest : WebMessage;

// ---- Agentenfenster

/// <summary>Rahmen als Ziel von <c>agent-window-open</c>; bisher nur „Hintergrund“.</summary>
public static class AgentWindowFrames { public const string Background = "background"; }
public sealed record AgentWindowOpenMessage(string? RunKey, string? AgentId, string? Frame = null) : WebMessage;
public sealed record AgentsReadyMessage : WebMessage;

// ---- Agentenfenster

/// <summary>Agentenseite: Interesse am Verlauf der Sitzung (Ansicht „Verlauf“; Muster <see cref="MessagesRequest"/>).
/// Die Seite schickt sie beim ersten Zeigen der Ansicht; der Host antwortet mit <c>history</c> und schiebt danach neue
/// Versionen. Ohne Felder; das Hauptfenster verwirft sie („gehört zum Agentenfenster“).</summary>
public sealed record HistoryRequest : WebMessage;

// ---- nur Hauptseite

/// <summary>Antwort der Hauptseite auf <c>close-background</c> mit derselben <c>Request</c>: <c>Choice</c> genau
/// <see cref="CloseBackgroundChoices.Keep"/>, <see cref="CloseBackgroundChoices.Stop"/> oder
/// <see cref="CloseBackgroundChoices.Cancel"/>. Ob die Anfrage offen ist, prüft der Host.</summary>
public sealed record CloseBackgroundChosenMessage(int Request, string Choice) : WebMessage;

/// <summary>Die drei Antworten des Dialogs beim Schließen.</summary>
public static class CloseBackgroundChoices
{
    /// <summary>„Weiterlaufen lassen“ (Standard, Enter).</summary>
    public const string Keep = "keep";
    /// <summary>„Stoppen“: <c>claude stop</c> je Kurzkennung nach dem Ausblenden.</summary>
    public const string Stop = "stop";
    /// <summary>„Abbrechen“ (Esc): das Cockpit bleibt offen.</summary>
    public const string Cancel = "cancel";
}

// ---- Agenten-Archiv: Archivfenster

/// <summary>Hauptseite: Archivfenster öffnen bzw. nach vorn holen (Knopf „🗄 Archiv“). Ohne Felder; das Archivfenster
/// verwirft sie („nur im Hauptfenster“).</summary>
public sealed record ArchiveOpenMessage : WebMessage;
/// <summary>Archivseite geladen (einmal je Laden); der Host antwortet mit dem Handschlag. Ohne Felder.</summary>
public sealed record ArchiveReadyMessage : WebMessage;
/// <summary>Volltextsuche: <c>Query</c> 1–200 Zeichen, <c>Project</c> = Name von Claudes Projektordner, <c>From</c>/<c>To</c>
/// ganze Tage (<c>yyyy-MM-dd</c>, From ≤ To), <c>Cursor</c> der Folgeseite (nur <c>!</c>–<c>~</c>, höchstens 65 536 Zeichen).
/// <c>Standard</c>: statt der Treffer die Agenten nur mit Treffern in
/// Standard-Anhängen auf der Seite dieses Cursors.</summary>
public sealed record ArchiveSearchRequest(string Query, string? Project, DateOnly? From, DateOnly? To, string? Cursor,
    bool Standard = false) : WebMessage;
/// <summary>Sitzungsliste ohne Suchtext; Felder wie <see cref="ArchiveSearchRequest"/> ohne <c>Query</c>.</summary>
public sealed record ArchiveSessionsRequest(string? Project, DateOnly? From, DateOnly? To, string? Cursor) : WebMessage;
/// <summary>Ansicht eines Agenten: <c>Key</c> = <c>‹sitzung›/‹agent›[#‹JJJJMMTT-hhmmss›]</c> (Regel
/// <see cref="WebMessageParser.IsValidArchiveKey"/>), <c>Query</c> optional (1–200 Zeichen) für Fundstellen im Agenten.</summary>
public sealed record ArchiveAgentRequest(string Key, string? Query) : WebMessage;
/// <summary>Trefferzahlen je Agent: 1–200 Schlüssel, <c>Query</c> 1–200 Zeichen.</summary>
public sealed record ArchiveCountsRequest(IReadOnlyList<string> Keys, string Query) : WebMessage;
/// <summary>Rohdaten (JSON-Zeile) eines Eintrags eines Agenten; <c>Item</c> ≥ 0.</summary>
public sealed record ArchiveRawRequest(string Key, int Item) : WebMessage;
/// <summary>Vorschau „Zeitraum packen“: beide Tage Pflicht, From ≤ To.</summary>
public sealed record ArchivePackPreviewRequest(DateOnly From, DateOnly To) : WebMessage;
/// <summary>Zeitraum packen: beide Tage Pflicht, From ≤ To.</summary>
public sealed record ArchivePackRequest(DateOnly From, DateOnly To) : WebMessage;
/// <summary>Packen abbrechen. Ohne Felder.</summary>
public sealed record ArchivePackCancelMessage : WebMessage;
/// <summary>Liste der gepackten Archive anfordern. Ohne Felder.</summary>
public sealed record ArchivePackedListRequest : WebMessage;
/// <summary>Gepacktes Archiv öffnen; ohne <c>Path</c> öffnet der Host eine Dateiauswahl.</summary>
public sealed record ArchiveOpenPackedMessage(string? Path) : WebMessage;
/// <summary>Gepacktes Archiv schließen. Ohne Felder.</summary>
public sealed record ArchiveClosePackedMessage : WebMessage;
/// <summary>Ablageorte anfordern. Ohne Felder.</summary>
public sealed record ArchiveLocationsRequest : WebMessage;
/// <summary>Ablageordner wählen: <c>Target</c> genau <c>default</c>, <c>project-new</c> oder <c>project</c>;
/// <c>Project</c> (Pfad) Pflicht bei <c>project</c>, sonst verboten. Seit Archiv-Standardort ohne <c>move</c>
/// (der Parser überliest das Feld): Ob das Archiv mitkommt, fragt der Host nach der Ordnerwahl (<c>archive-folder-ask</c>).</summary>
public sealed record ArchiveChooseFolderMessage(string Target, string? Project) : WebMessage;
/// <summary>Ablageort eines Projekts entfernen (zurück zum Standard).</summary>
public sealed record ArchiveRemoveProjectMessage(string Path) : WebMessage;
/// <summary>Archiv von <c>From</c> nach <c>To</c> verschieben (zwei Ordnerpfade; der Host prüft sie).</summary>
public sealed record ArchiveMoveMessage(string From, string To) : WebMessage;
/// <summary>Index neu aufbauen. Ohne Felder.</summary>
public sealed record ArchiveRebuildMessage : WebMessage;
/// <summary>Antwort auf die Frage beim Ordnerwechsel: <c>Id</c> =
/// Kennung der Frage (ganze JSON-Zahl 1 … <see cref="int.MaxValue"/>; nur die offene Frage mit genau dieser Kennung zählt,
/// ArchiveFolderPending), <c>Choice</c> genau <see cref="Move"/> („Ja“), <see cref="Keep"/> („Nein“) oder
/// <see cref="Cancel"/> („Abbrechen“). Eine Werkzeug-Nachricht (ArchiveWindowMessages.IsToolMessage).</summary>
public sealed record ArchiveFolderAnswerMessage(int Id, string Choice) : WebMessage
{
    public const string Move = "move", Keep = "keep", Cancel = "cancel";
}

// ---- Reiter „Nutzung“

/// <summary>Reiter „Nutzung“ (oder sein Fenster) ist offen: Der Host liest die Sitzung nach und weiter und schickt
/// <c>usage-report</c>. <c>Section</c> genau „top“ oder „context“ (Ziel beim Öffnen aus den Balken), sonst null.</summary>
public sealed record UsageOpenMessage(string? Section) : WebMessage;
/// <summary>Reiter „Nutzung“ geschlossen: Der Host hört auf zu lesen. Ohne Felder.</summary>
public sealed record UsageCloseMessage : WebMessage;

// ---- Reiter „Nutzung“ abdocken und andocken

/// <summary>„⧉ Abdocken“ im Reiter „Nutzung“ der Hauptseite: Der Host öffnet höchstens ein Nutzungsfenster (ein offenes
/// kommt nur nach vorn) und schickt der Hauptseite <c>usage-docked-out</c>. <c>Section</c> wie bei
/// <see cref="UsageOpenMessage"/> (genau „top“ oder „context“, sonst null).</summary>
public sealed record UsageUndockMessage(string? Section) : WebMessage;
/// <summary>„⇤ Andocken“ im Nutzungsfenster: Der Host schließt das Fenster und schickt der Hauptseite
/// <c>usage-docked-in</c> mit dem Abschnitt. <c>Section</c> wie bei <see cref="UsageOpenMessage"/>.</summary>
public sealed record UsageDockMessage(string? Section) : WebMessage;
/// <summary>Seite des Nutzungsfensters geladen (einmal je Laden): Der Host antwortet mit dem Handschlag. Ohne Felder.</summary>
public sealed record UsageReadyMessage : WebMessage;
public sealed record ArtifactSeenMessage(string Key) : WebMessage;

// ---- Anzeige claude.ai

/// <summary>Artefakt in der Anzeige claude.ai zeigen (Liste, „Anzeigen“ der Hinweisleiste): nur der Schlüssel des Eintrags,
/// nie eine Adresse zum Laden – den Link holt der Host aus dem Tracker (ein Schlüssel in Linkform wird dort nur
/// nachgeschlagen). <c>Key</c> 1–1024 Zeichen ohne Steuerzeichen.</summary>
public sealed record ArtifactViewOpenMessage(string Key) : WebMessage;
/// <summary>„Öffnen ↗“ und „Öffnen“ im Kontextmenü der Liste bei <c>artifacts.inApp</c>: den Eintrag im
/// Browser öffnen, nie in der Anzeige – nur der Schlüssel wie bei <see cref="ArtifactViewOpenMessage"/> (gleiche Regeln und
/// Grenze), den Link holt der Host aus dem Tracker. Nur Hauptseite.</summary>
public sealed record ArtifactOpenBrowserMessage(string Key) : WebMessage;
/// <summary>Fläche der Anzeige in der Hauptseite: <c>Visible</c> false = ausblenden (dann zählt
/// das Rechteck nicht, alle Werte 0); sonst jeder Wert endlich, 0–100 000.</summary>
public sealed record ArtifactViewBoundsMessage(bool Visible, double X, double Y, double Width, double Height) : WebMessage;
/// <summary>„← Liste“: Anzeige schließen, Steuerelement freigeben. Ohne Felder.</summary>
public sealed record ArtifactViewCloseMessage : WebMessage;
/// <summary>„Weiter“ im Hinweis vor der ersten Anmeldung. Ohne Felder.</summary>
public sealed record ArtifactViewConsentMessage : WebMessage;
/// <summary>„Im Browser öffnen ↗“: den Link der Anzeige über UrlPolicy im Browser öffnen. Ohne Felder.</summary>
public sealed record ArtifactViewBrowserMessage : WebMessage;
/// <summary>„Neu laden“ nach einem Fehler oder Absturz. Ohne Felder.</summary>
public sealed record ArtifactViewReloadMessage : WebMessage;
/// <summary>„⧉ Abdocken“ in der Schublade. Ohne Felder.</summary>
public sealed record ArtifactViewUndockMessage : WebMessage;
/// <summary>„⇤ Andocken“. Ohne Felder.</summary>
public sealed record ArtifactViewDockMessage : WebMessage;
/// <summary>Menü ⚙ „claude.ai im Cockpit: abmelden und Daten löschen“. Ohne Felder.</summary>
public sealed record ArtifactViewSignOutMessage : WebMessage;
/// <summary>Reiter der Anzeige claude.ai in der Zentrale: <c>Action</c> eine der zehn Aktionen
/// aus <see cref="ArtifactTabActions"/>; <c>Key</c> 1–1024 Zeichen ohne Steuerzeichen, Pflicht außer bei
/// <see cref="ArtifactTabActions.Window"/>, <see cref="ArtifactTabActions.MenuOpen"/> und <see cref="ArtifactTabActions.MenuClose"/>
/// (dort immer null). Welche Tür welche Aktion nimmt, prüfen die Router der App.</summary>
public sealed record ArtifactTabMessage(string Action, string? Key) : WebMessage;
/// <summary>Die zehn Aktionen von <see cref="ArtifactTabMessage"/>; <c>menu-open</c> und <c>menu-close</c> meldet die Kopfseite, solange ihr Kontextmenü eines Reiters offen ist (der Host verbirgt dann den vorderen Reiter).</summary>
public static class ArtifactTabActions
{
    public const string Select = "select", Load = "load", Reload = "reload", Browser = "browser",
                        Close = "close", CloseOthers = "close-others", Window = "window", ToCentral = "to-central",
                        MenuOpen = "menu-open", MenuClose = "menu-close";

    /// <summary>Alle Aktionen, in der Reihenfolge der Deklaration.</summary>
    public static readonly IReadOnlyList<string> All = [Select, Load, Reload, Browser, Close, CloseOthers, Window, ToCentral, MenuOpen, MenuClose];
}
/// <summary>Menü ⚙ „Artefakte im Cockpit anzeigen“: <c>On</c> = neuer
/// Wert von <c>artifacts.inApp</c>.</summary>
public sealed record ArtifactsInAppMessage(bool On) : WebMessage;
/// <summary>Menü ⚙ „Aufgaben für Claude freigeben (MCP)“: <c>On</c> = neuer Wert von <c>tasks.mcp</c>.</summary>
public sealed record TasksMcpMessage(bool On) : WebMessage;
/// <summary>Menü ⚙ „Statistik für Claude freigeben (MCP)“: <c>On</c> = neuer Wert von <c>stats.mcp</c>.</summary>
public sealed record StatsMcpMessage(bool On) : WebMessage;

/// <summary><c>update-check-now</c>: „Jetzt nach Updates suchen“; keine Felder.</summary>
public sealed record UpdateCheckNowMessage : WebMessage;

/// <summary><c>update-auto-check</c> { on }: Menü ⚙ „Automatisch nach Updates suchen“ (<c>updates.autoCheck</c>); <c>on</c> Pflicht als JSON-Wahrheitswert.</summary>
public sealed record UpdateAutoCheckMessage(bool On) : WebMessage;

/// <summary><c>update-open-notes</c>: Knopf „Alle Neuerungen“; trägt nie eine Adresse von der Seite (der Host nimmt die gespeicherte Seite des Angebots).</summary>
public sealed record UpdateOpenNotesMessage : WebMessage;

/// <summary><c>update-install</c>: „Jetzt installieren“; keine Felder, nie ein Pfad von der Seite.</summary>
public sealed record UpdateInstallMessage : WebMessage;

/// <summary><c>update-wait</c>: „Installieren, sobald Ruhe ist“ (warten auf Ruhe); keine Felder.</summary>
public sealed record UpdateWaitMessage : WebMessage;

/// <summary><c>update-wait-cancel</c>: das Warten auf Ruhe abbrechen; keine Felder.</summary>
public sealed record UpdateWaitCancelMessage : WebMessage;

/// <summary><c>update-dialog</c> { open }: der Dialog der Update-Funktion ist offen bzw. zu; <c>open</c> Pflicht als JSON-Wahrheitswert.</summary>
public sealed record UpdateDialogMessage(bool Open) : WebMessage;

/// <summary><c>update-idle-facts</c> { promptEmpty, lastInputAt }: Tatsachen der Seite für die Ruhe: ist die Eingabezeile leer
/// (<c>null</c> = unbekannt) und wann war die letzte Eingabe des Nutzers (Unix-Millisekunden ≥ 0, <c>null</c> = unbekannt).</summary>
public sealed record UpdateIdleFactsMessage(bool? PromptEmpty, long? LastInputAt) : WebMessage;
/// <summary>Anleitung: Die Seite fragt den Stand der Datei <c>guide.json</c> an und nennt dabei alle
/// Hinweise, die sie kennt (<paramref name="Known"/>: nur Kennung und Version, 1–64); <paramref name="Series"/> (<c>central</c>,
/// <c>cockpit</c> oder <c>agents</c>) bittet um die Freigabe einer Folge, <paramref name="Force"/> nimmt sie auch gegen einen anderen
/// Besitzer (vom Nutzer angestoßene Folgen).</summary>
public sealed record GuideRequestMessage(IReadOnlyList<GuideItem> Known, string? Series, bool Force) : WebMessage;
/// <summary>Anleitung: gesehene Hinweise (<paramref name="Items"/>, 0–64) und, mit <paramref name="Release"/>, das Ende der Folge.</summary>
public sealed record GuideSeenMessage(IReadOnlyList<GuideItem> Items, bool Release) : WebMessage;
/// <summary>Anleitung: das Angebot im Cockpit wurde gezeigt (<c>shown</c>) oder angenommen (<c>accepted</c>); <paramref name="V"/> = Version
/// des Angebots. Nur Hauptseite.</summary>
public sealed record GuideOfferMessage(string Action, int V) : WebMessage;
/// <summary>Anleitung: Hinweise erneut zeigen; leere Liste = alle.</summary>
public sealed record GuideResetMessage(IReadOnlyList<string> Ids) : WebMessage;
/// <summary>Anleitung: neuer Wert von <c>guide.enabled</c> (Menü ⚙, Dialog „Anleitung“).</summary>
public sealed record GuideEnabledMessage(bool On) : WebMessage;
/// <summary>Modus des Diktat-Knopfs „🎤“: <c>Mode</c> = neuer Wert von <c>voice.buttonMode</c>, genau
/// <c>hold</c> oder <c>toggle</c>.</summary>
public sealed record VoiceButtonModeMessage(string Mode) : WebMessage;
/// <summary>Gruppe „Ganzes Projekt“ im Reiter „Artefakte“ ist aufgeklappt und zu sehen (<paramref name="Visible"/> true:
/// Schublade offen, Reiter vorn, nicht von der Anzeige claude.ai belegt) bzw. nicht mehr: Nur solange sie sichtbar ist, liest das Cockpit Claudes Protokolle des Projekts. Nur Hauptseite.</summary>
public sealed record ArtifactsProjectVisibleMessage(bool Visible) : WebMessage;
/// <summary>Sortierung (<paramref name="Sort"/> genau einer der <see cref="CockpitConfig.ArtifactsProjectSortValues"/>) und
/// Auf-/Zugeklappt (<paramref name="Open"/>) der Gruppe „Ganzes Projekt“: neue Werte
/// von <c>artifacts.projectSort</c> und <c>artifacts.projectOpen</c>. Nur Hauptseite.</summary>
public sealed record ArtifactsProjectPrefsMessage(string Sort, bool Open) : WebMessage;
/// <summary>Seite des Fensters der abgedockten Anzeige (<c>artifact-window.html</c>) geladen (einmal je Laden). Ohne Felder.</summary>
public sealed record ArtifactWindowReadyMessage : WebMessage;

// ---- Knopf „⏱ Aufgaben“ der Hauptseite und Fenster „Aufgaben“ (tasks.html). Kennungen streng:
//      taskId = AutoTask.IsValidId, runId = AutoTaskRunFolders.IsRunId; eine runId wird nie zu einem Pfad (nur vergleichen).

/// <summary>Knopf „⏱ Aufgaben“ der Hauptseite: Fenster öffnen bzw. nach vorn holen.</summary>
public sealed record TasksOpenMessage : WebMessage;

/// <summary>Seite des Fensters „Aufgaben“ geladen (einmal je Laden; Handschlag).</summary>
public sealed record TasksReadyMessage : WebMessage;

/// <summary>„▶ Jetzt starten“.</summary>
public sealed record TaskRunNowMessage(string TaskId) : WebMessage;

/// <summary>„■ Stoppen“ eines laufenden Laufs (der Ausführer stoppt nur bei genau passender Aufgabe und Lauf).</summary>
public sealed record TaskStopMessage(string TaskId, string RunId) : WebMessage;

/// <summary>„⏸ Pausieren“ (<paramref name="Active"/> false) bzw. „▶ Fortsetzen“ (true). <paramref name="ChangedAt"/> =
/// Stand „von Claude“, den die Seite gezeigt hat.</summary>
public sealed record TaskSetActiveMessage(string TaskId, bool Active, DateTimeOffset? ChangedAt = null) : WebMessage;

/// <summary>Aufgabe samt Läufen löschen (die Rückfrage macht die Seite).</summary>
public sealed record TaskDeleteMessage(string TaskId) : WebMessage;

/// <summary>Formular speichern: <paramref name="TaskId"/> null = neue Aufgabe, sonst die Kennung der Seite. <paramref name="Draft"/> = der Entwurf (Id = TaskId oder "", CreatedAt = ActiveSince =
/// default; AutoTask.ForSave setzt sie), null bei Formfehlern, dann stehen sie in <paramref name="Errors"/> (Feld →
/// Satz; AutoTaskStore.TryReadDraft). Die eigentliche Prüfung macht der Host (AutoTask.Validate, eindeutiger Name).</summary>
public sealed record TaskSaveMessage(string? TaskId, AutoTask? Draft, IReadOnlyDictionary<string, string> Errors) : WebMessage;

/// <summary>Vorschau des Takts im Formular: der Takt (Form ohne Validate) oder null mit dem Grund, warum seine Form nicht
/// stimmt (<paramref name="Error"/>); Antwort task-preview-result (AutoTaskView.Preview). <paramref name="Folder"/> = Ordner
/// der Aufgabe im Formular nach <see cref="UrlPolicy.CheckLocalPath"/>, für den geerbten Freigabemodus in der Antwort.</summary>
public sealed record TaskPreviewRequest(AutoTaskSchedule? Schedule, string? Error, string? Folder = null) : WebMessage;

/// <summary>„Erlauben und erneut starten“: Regeln für „Erlaubte Werkzeuge“ (1–100, je 1–500 Zeichen, nicht nur Leerraum,
/// ohne Steuerzeichen), dann ein Lauf. Gespeichert als <see cref="ValueList"/> (Vergleich nach Inhalt). <paramref name="RunId"/> =
/// der Lauf, in dessen Detail der Knopf steht; null = keiner genannt.</summary>
public sealed record TaskAllowMessage(string TaskId, IReadOnlyList<string> Rules, string? RunId = null, ApprovalMode? Approval = null) : WebMessage
{
    public IReadOnlyList<string> Rules { get; init => field = new ValueList(value ?? throw new ArgumentNullException(nameof(Rules))); } =
        new ValueList(Rules ?? throw new ArgumentNullException(nameof(Rules)));
}

/// <summary>Prüf-Aktion im Dialog „Auftrag prüfen“.</summary>
public sealed record TaskReviewMessage(string TaskId, AutoTaskReviewAction Action, DateTimeOffset? ChangedAt = null, IReadOnlyList<string>? Tools = null) : WebMessage
{
    /// <summary>Gewählte Regeln aus dem Vorschlag; null = Schlüssel fehlte. Gleichheit nach Inhalt.</summary>
    public IReadOnlyList<string>? Tools { get; init => field = value is null ? null : new ValueList(value); } =
        Tools is null ? null : new ValueList(Tools);
}

/// <summary>Regelhinweise für Entwurfsregeln.</summary>
public sealed record TaskRuleCheckMessage(IReadOnlyList<string> Rules) : WebMessage
{
    public IReadOnlyList<string> Rules { get; init => field = new ValueList(value ?? throw new ArgumentNullException(nameof(Rules))); } =
        new ValueList(Rules ?? throw new ArgumentNullException(nameof(Rules)));
}

public sealed record TaskSeenMessage(string TaskId, string RunId) : WebMessage;

/// <summary>Detail eines Laufs anfordern; Antwort task-run-detail.</summary>
public sealed record TaskDetailRequest(string TaskId, string RunId) : WebMessage;

/// <summary>„Im Gespräch fortsetzen“: neues Cockpit mit --resume ‹session_id› des Laufs.</summary>
public sealed record TaskContinueMessage(string TaskId, string RunId) : WebMessage;

/// <summary>Knopf „Ordner“: den Ordner der Aufgabe im Explorer zeigen. Nur die Kennung – den Ordner liest der
/// Host aus tasks.json, nie einen Pfad aus der Seite.</summary>
public sealed record TaskOpenFolderMessage(string TaskId) : WebMessage;

/// <summary>Aktionsknopf einer Hinweisleiste der Hauptseite: <paramref name="Id"/> nur eine
/// bekannte Aktion (<see cref="BannerActions"/>), <paramref name="Data"/> nur eine Kennung, die der Host selbst vergeben
/// hat (Form wie <c>term</c>: 1–40 Zeichen <c>A–Z a–z 0–9 _ -</c>); der Host löst sie auf, nie einen Text der Seite.</summary>
public sealed record BannerActionMessage(string Id, string Data) : WebMessage;

/// <summary>Kennungen der Aktionsknöpfe der Hinweisleiste (<see cref="BannerAction.Id"/>, <c>banner-action</c>).</summary>
public static class BannerActions
{
    /// <summary>„Als Aufgabe behalten“ einer Planung von Claude; <c>data</c> = Kennung der Planung
    /// beim Host (TrackerPublisher.OfferedCron).</summary>
    public const string KeepCron = "keep-cron";

    /// <summary>„Ordner wählen …“ der Hinweisleiste „zu wenig Platz für das Archiv“;
    /// <c>data</c> genau <c>default</c> (der Standardort), sonst verwirft der Parser die Nachricht.</summary>
    public const string ArchiveFolder = "archive-folder";
}

/// <summary>Werte von <c>target</c> in <c>artifact-view-focus</c>.</summary>
public static class ArtifactViewFocusTargets
{
    /// <summary>In den Kopf des Fensters der abgedockten Anzeige („Im Browser öffnen ↗“; F6 dort).</summary>
    public const string Head = "head";

    /// <summary>Auf den Knopf zurück: „← Liste“ in der Schublade bzw. „⇤ Andocken“ im Fenster (Umschalt+F6).</summary>
    public const string Back = "back";

    /// <summary>Nur Hauptseite (Mehrfachklick, 2026-12-01): ein Link auf das schon angedockt offene Artefakt. Die Seite öffnet die
    /// Schublade mit dem Reiter „Artefakte“ und lässt den Kopf der Anzeige kurz aufleuchten; der Fokus bleibt
    /// (<see cref="ArtifactViewRules.RevealAfterRequest"/>).</summary>
    public const string Reveal = "reveal";
}

// ---- Seite der Zentrale. Ohne Terminalbezug; Kennungen
//      streng (sessionId = HandoffArguments.IsSessionId, backgroundId = HookOrigin.IsValidJobId), Ordner nach der Pfadregel
//      des Parsers (1–32 767 Zeichen, kein NUL; der Host prüft jeden danach mit UrlPolicy.CheckLocalPath). Feste Liste der
//      Zentrale: CentralMessages.

/// <summary>Seite der Zentrale geladen (einmal je Laden): Der Host antwortet mit dem Handschlag (<c>config</c>,
/// <c>central-state</c>). Ohne Felder.</summary>
public sealed record CentralReadyMessage : WebMessage;

/// <summary>Auswahl links: <paramref name="Scope"/> genau <see cref="CentralScopes"/>; <paramref name="Key"/> bei
/// <c>all</c> null, bei <c>project</c> der Ordner (Pfadregel des Parsers), bei <c>session</c> die Kennung der Zeile (GUID oder
/// <c>pid:‹n›</c>). Der Host liest danach nur, was gewählt ist (Nachlesen, Branch).</summary>
public sealed record CentralSelectMessage(string Scope, string? Key) : WebMessage;

/// <summary>„⧉ Cockpit nach vorn“: genau eins von <paramref name="SessionId"/> (GUID) und
/// <paramref name="Pid"/> (≥ 1, Zeile ohne Kennung). Fenster und Nummer nimmt der Host aus den Statusdateien, nie aus der Seite.</summary>
public sealed record CentralFrontMessage(string? SessionId, int? Pid) : WebMessage;

/// <summary>„▶ Fortsetzen“: die Sitzung <paramref name="SessionId"/> (GUID) mit <c>--resume</c>; der Host prüft
/// vorher frisch, ob sie offen ist.</summary>
public sealed record CentralResumeMessage(string SessionId) : WebMessage;

/// <summary>„▶ Neue Sitzung“ im Ordner <paramref name="Cwd"/>.</summary>
public sealed record CentralNewMessage(string Cwd) : WebMessage;

/// <summary>„↻ Letzte fortsetzen“ im Ordner <paramref name="Cwd"/>.</summary>
public sealed record CentralContinueLastMessage(string Cwd) : WebMessage;

/// <summary>„⇢ Anhängen“ an die laufende Hintergrund-Sitzung <paramref name="BackgroundId"/> (Kurzkennung nach
/// <c>HookOrigin.IsValidJobId</c>) im Ordner <paramref name="Cwd"/>.</summary>
public sealed record CentralAttachMessage(string BackgroundId, string Cwd) : WebMessage;

/// <summary>„＋ Ordner öffnen …“: Ordnerdialog des Hosts. Ohne Felder.</summary>
public sealed record CentralOpenFolderMessage : WebMessage;

/// <summary>Ordner auf die Zentrale gezogen: die Pfade liest der Host aus den AdditionalObjects der Nachricht (wie
/// <c>drop-files</c>); der erste vorhandene Ordner zählt. Ohne Felder – einen Pfad aus der Seite gibt es nicht.</summary>
public sealed record CentralDropFolderMessage : WebMessage;

/// <summary>„Projekt ausblenden“: das Projekt <paramref name="Cwd"/> verschwindet aus Liste, Übersicht und Sprungliste, bis
/// dort wieder gearbeitet wird; den Zeitpunkt setzt der Host.</summary>
public sealed record CentralHideMessage(string Cwd) : WebMessage;

/// <summary>„Wieder einblenden“: das Projekt <paramref name="Cwd"/> steht wieder in der Liste.</summary>
public sealed record CentralUnhideMessage(string Cwd) : WebMessage;

/// <summary>„📁 Explorer“: Ordner <paramref name="Cwd"/> im Explorer zeigen.</summary>
public sealed record CentralRevealMessage(string Cwd) : WebMessage;

/// <summary>„⧉ Kennung kopieren“: <paramref name="SessionId"/> (GUID) in die Zwischenablage.</summary>
public sealed record CentralCopyIdMessage(string SessionId) : WebMessage;

/// <summary>„Letzte Nachrichten“ aufgeklappt: Antwort <c>central-messages</c> für <paramref name="SessionId"/> (GUID).</summary>
public sealed record CentralMessagesRequest(string SessionId) : WebMessage;

/// <summary>„Aktualisieren“: Statusdateien und <c>claude agents --json</c> neu lesen. Ohne Felder.</summary>
public sealed record CentralRefreshMessage : WebMessage;

public sealed record CentralPrefsMessage(string ListMode, string Period, bool OnlyActive, string? ArtifactsSort = null) : WebMessage;

/// <summary>„Erneut prüfen“ der Voraussetzungen. Ohne Felder.</summary>
public sealed record CentralRecheckMessage : WebMessage;


/// <summary>„Im Gespräch fortsetzen“ im Bereich „Aufgaben“ der Zentrale: neues Cockpit mit --resume ‹session_id› des Laufs;
/// Kennungen wie bei <see cref="TaskContinueMessage"/>. Nur die Zentrale nimmt sie an.</summary>
public sealed record CentralTaskContinueMessage(string TaskId, string RunId) : WebMessage;

/// <summary>Knopf „◈ Zentrale“ der Hauptseite: die laufende Zentrale nach vorn holen
/// bzw. eine starten. Ohne Felder; nur Hauptfenster (gehört trotz des Namens nicht zur Seite der Zentrale).</summary>
public sealed record CentralOpenMessage : WebMessage;

// ---- Rahmen der Zentrale. frame-release und frame-request kommen von der
//      Hauptseite, die übrigen sieben von der Seite der Zentrale. Eine Zeile wie
//      bei central-front: genau eins von sessionId (GUID-Form, HandoffArguments.IsSessionId) und pid (≥ 1,
//      Zeile pid:‹n› eines Cockpits ohne Kennung); Fenster und Rechteck eines Cockpits nimmt der Host nie aus der Seite, die
//      Nummer nur als Schlüssel für seine Statusdateien.

/// <summary>Knopf „Lösen“ der Hauptseite: das Cockpit löst sich aus dem Rahmen und geht an seine Lage davor. Ohne
/// Felder; nur Hauptfenster.</summary>
public sealed record FrameReleaseMessage : WebMessage;

/// <summary>Knopf „In den Rahmen“ der Hauptseite: ein gelöstes Cockpit bittet die laufende Zentrale um den Rahmen
/// (Befehl <c>CentralFrameMe</c>). Ohne Felder; nur Hauptfenster.</summary>
public sealed record FrameRequestMessage : WebMessage;

/// <summary>Rechteck des Rahmens in der Seite der Zentrale: CSS-Pixel relativ zum Viewport, je endliche JSON-Zahl
/// 0–100 000 (wie <c>artifact-view-bounds</c>). Lage auf dem Bildschirm, Umrechnung und Mindestgröße prüft der Host
/// (<see cref="FrameLayout.Check"/>).</summary>
public sealed record CentralFrameBoundsMessage(double X, double Y, double Width, double Height) : WebMessage;

/// <summary>Strg+Klick bzw. Strg+Leertaste auf eine Zeile: die Sitzung ins Nebeneinander aufnehmen bzw.
/// herausnehmen – genau eins von <paramref name="SessionId"/> (GUID) und <paramref name="Pid"/> (≥ 1, Zeile ohne Kennung) wie
/// bei <see cref="CentralFrontMessage"/>; <paramref name="Raise"/> = Wunsch der Seite, die Spalten danach nach vorn zu
/// holen.</summary>
public sealed record CentralSideToggleMessage(string? SessionId, int? Pid, bool Raise) : WebMessage;

/// <summary>Alle Spalten des Nebeneinanders nach vorn holen; die Spalte mit <paramref name="SessionId"/> (GUID) bzw.
/// <paramref name="Pid"/> (≥ 1) bekommt den Fokus – höchstens eins von beiden, beide null = keine Fokusspalte.</summary>
public sealed record CentralSideFrontMessage(string? SessionId, int? Pid) : WebMessage;

/// <summary>„Nebeneinander mit“ der Detailseite einer Sitzung: Spalte 1 = die
/// Zeile <paramref name="SessionId"/> bzw. <paramref name="Pid"/> (diese Sitzung), Spalte 2 = die gewählte
/// <paramref name="WithSessionId"/> bzw. <paramref name="WithPid"/> – je Seite genau eins von Kennung (GUID) und
/// Prozessnummer (≥ 1) wie bei <see cref="CentralFrontMessage"/>; dieselbe Kennung bzw. Nummer auf beiden Seiten verwirft
/// der Parser.</summary>
public sealed record CentralSideWithMessage(string? SessionId, int? Pid, string? WithSessionId, int? WithPid) : WebMessage;

/// <summary>Nebeneinander beenden; die übrigen Cockpits bleiben im Rahmen. Ohne Felder.</summary>
public sealed record CentralSideEndMessage : WebMessage;

/// <summary>„Lösen“ im Kontextmenü einer Zeile: das Cockpit der Zeile lösen (Befehl <c>Release</c>); genau eins von
/// <paramref name="SessionId"/> (GUID) und <paramref name="Pid"/> (≥ 1) wie bei <see cref="CentralFrontMessage"/>.</summary>
public sealed record CentralReleaseMessage(string? SessionId, int? Pid) : WebMessage;

/// <summary>„In den Rahmen“ im Kontextmenü einer Zeile: das gelöste Cockpit der Zeile wieder in den Rahmen legen
/// (Befehl <c>Frame</c>); genau eins von <paramref name="SessionId"/> (GUID) und <paramref name="Pid"/> (≥ 1) wie bei
/// <see cref="CentralFrontMessage"/>.</summary>
public sealed record CentralReframeMessage(string? SessionId, int? Pid) : WebMessage;

/// <summary>Bereich der Zentrale gewechselt: <paramref name="Area"/> genau einer der
/// <see cref="CentralAreas"/>; der Host liest danach nur, was der Bereich braucht.</summary>
public sealed record CentralAreaMessage(string Area) : WebMessage;

/// <summary>Handlung im Abschnitt „Hinweise“ der Statistik: <paramref name="N"/> = laufende Nummer der Seite, <paramref name="Action"/> genau
/// einer der <see cref="CentralStatsHintActions"/>, <paramref name="Items"/> 1–500 Einträge aus dem Schlüssel der Meldung (1–4096
/// Zeichen) und der gezeigten Stufe (<c>warn</c> | <c>info</c>); jede Abweichung verwirft die ganze Nachricht. Nur Zentrale.</summary>
public sealed record CentralStatsHintMessage(long N, string Action, IReadOnlyList<(string Key, string Level)> Items) : WebMessage;

/// <summary>Werte von <c>action</c> in <c>central-stats-hint</c>.</summary>
public static class CentralStatsHintActions
{
    /// <summary>„Gesehen“: ausblenden, solange die Stufe nicht höher wird als die gezeigte.</summary>
    public const string Seen = "seen";

    /// <summary>„Wieder zeigen“: den gesehenen Eintrag löschen.</summary>
    public const string Restore = "restore";
}

/// <summary>Werte von <c>area</c> in <c>central-area</c>.</summary>
public static class CentralAreas
{
    /// <summary>Bereich „Sitzungen“ (Liste und Rahmen).</summary>
    public const string Sessions = "sessions";

    /// <summary>Bereich „Dateien“ des gewählten Projekts.</summary>
    public const string Files = "files";

    /// <summary>Bereich „Artefakte“.</summary>
    public const string Artifacts = "artifacts";

    /// <summary>Bereich „Aufgaben“.</summary>
    public const string Tasks = "tasks";

    /// <summary>Bereich „Statistik“.</summary>
    public const string Stats = "stats";
}

/// <summary>Werte von <c>state</c> in Host → JS <c>central-files</c>.</summary>
public static class CentralFilesStates
{
    /// <summary>Die Dienste des Ordners der Auswahl sind angelegt (nach jedem gelungenen Anlegen, vor <c>git</c> mit Version 0).</summary>
    public const string Ready = "ready";

    /// <summary>Der Host hat Suche bzw. Vorschau vergessen, weil der Ordner der Auswahl unbekannt wurde; die Seite fragt nach dem
    /// nächsten <see cref="Ready"/> neu.</summary>
    public const string Lost = "lost";
}

/// <summary>Werte von <c>scope</c> in <c>central-select</c> und <c>central-state.selected</c>.</summary>
public static class CentralScopes
{
    /// <summary>„◈ Alle Projekte“ (ohne <c>key</c>).</summary>
    public const string All = "all";

    /// <summary>Ein Projekt; <c>key</c> = Ordner.</summary>
    public const string Project = "project";

    /// <summary>Eine Sitzung; <c>key</c> = Kennung der Zeile (GUID oder <c>pid:‹n›</c>).</summary>
    public const string Session = "session";

    /// <summary>„Nebeneinander“: Der Host nimmt die Spalten aus
    /// <c>CentralFrameBook</c>. In den übrigen Bereichen gilt es wie <see cref="All"/>.</summary>
    public const string Side = "side";
}

/// <summary>Werte von <c>agents</c> in <c>central-state</c>: Stand der Abfrage <c>claude agents --json</c>.</summary>
public static class CentralAgentsStates
{
    /// <summary>Noch nicht abgefragt (die erste Abfrage läuft).</summary>
    public const string Pending = "pending";

    /// <summary>Letzte Abfrage gelungen.</summary>
    public const string Ok = "ok";

    /// <summary>Letzte Abfrage gescheitert (Exit ≠ 0, Zeitlimit 5 s, kein JSON): Sitzungen außerhalb fehlen (leiser Hinweis).</summary>
    public const string Failed = "failed";

    /// <summary>Keine Abfrage: <c>central.agentsPoll</c> = 0, Claude nicht gefunden oder nur über cmd.exe startbar.</summary>
    public const string Off = "off";

    internal static bool IsKnown(string? value) => value is Pending or Ok or Failed or Off;
}

/// <summary>Werte von <c>role</c> der Einträge in <c>central-messages</c>.</summary>
public static class CentralMessageRoles
{
    public const string User = "user";

    /// <summary>Antwort von Claude.</summary>
    public const string Assistant = "assistant";
}

/// <summary>Werte von <c>error</c> in <c>central-messages</c> (sonst null).</summary>
public static class CentralMessagesErrors
{
    /// <summary>Kein Protokoll zu dieser Sitzung gefunden.</summary>
    public const string NotFound = "not-found";

    /// <summary>Lesen gescheitert (Einzelheiten nur im Protokoll des Cockpits, ohne Pfad).</summary>
    public const string Failed = "failed";
}

/// <summary>Eine Zeile der Liste für <c>central-state</c>: die zusammengeführte Zeile und wie offen ihre Sitzung ist. <paramref name="Front"/>
/// = das Cockpit der Zeile liegt im Rahmen vorn, <paramref name="Column"/> = seine Spalte im Nebeneinander oder null; beide setzt die Zentrale.</summary>
public sealed record CentralRowView(CentralSessionRow Row, OpenKind Open, bool Front = false, int? Column = null);

/// <summary>Rahmen der Zentrale für <c>central-state.frame</c>: <paramref name="MaxColumns"/> = so viele Spalten,
/// wie mit der Mindestbreite ins Rechteck passen (1 bis <see cref="FrameLayout.MaxColumns"/>,
/// <see cref="FrameLayout.MaxColumnsFor"/>), <paramref name="Columns"/> = Kennungen der Zeilen im Nebeneinander in
/// Spaltenfolge (höchstens <see cref="FrameLayout.MaxColumns"/>; leer = kein Nebeneinander).</summary>
public sealed record CentralFrameView(int MaxColumns, IReadOnlyList<string> Columns);

/// <summary>Kontingent für <c>central-state</c>: der jüngste Stand; <paramref name="Live"/> = aus einem laufenden
/// Cockpit mit Weiterleitung, sonst der gemerkte Stand der Zentrale („Stand Fr 11:43“).</summary>
public sealed record CentralQuotaView(StatusQuota Quota, bool Live);

/// <summary>Nachlesen: <paramref name="Done"/> von <paramref name="Total"/> Projekten, <paramref name="Percent"/> des
/// laufenden Projekts (0–100) oder null; <paramref name="Paused"/> = der Durchgang ruht, weil die Zentrale
/// nicht aktiv ist, der letzte Stand bleibt stehen.</summary>
public sealed record CentralReading(int Done, int Total, int? Percent, bool Paused = false);

/// <summary>Echo der letzten <c>central-select</c> mit dem Branch ihres Ordners (nur lesend, 4.6) oder null.</summary>
public sealed record CentralSelection(string Scope, string? Key, string? Branch);

/// <summary>Ganzer Stand der Zentrale für <c>central-state</c>. <paramref name="Agents"/>
/// genau einer der <see cref="CentralAgentsStates"/>; <paramref name="Hidden"/> = ausgeblendete Projekte mit Zeitpunkt (null =
/// keine).</summary>
public sealed record CentralStateView(
    string Version,
    IReadOnlyList<CentralRowView> Sessions,
    IReadOnlyList<StartFolderView> Folders,
    IReadOnlyList<PrerequisiteItem> Prerequisites,
    bool CanStart,
    CentralQuotaView? Quota,
    CentralReading? Reading,
    string Agents,
    CentralSelection? Selected,
    CentralFrameView? Frame = null,
    IReadOnlyList<HiddenProject>? Hidden = null);

/// <summary>Ein Eintrag von „Letzte Nachrichten“: <paramref name="Role"/> genau
/// <see cref="CentralMessageRoles"/>, <paramref name="Text"/> Markdown aus Claudes Protokoll (die Seite baut es über die
/// Positivliste von markdown-dom.js, nie als HTML).</summary>
public sealed record CentralMessageItem(string Role, DateTimeOffset? At, string Text);

public static partial class WebMessageParser
{
    private const string MainTerm = "main";

    // längster Pfad der Windows-API (32 767 Zeichen, Microsoft Learn „Maximum
    // Path Length Limitation“), Zeile/Spalte, Suchtext.
    internal const int MaxPathChars = 32_767;
    internal const int MaxPosition = 10_000_000;
    internal const int MaxQueryChars = 200;
    internal const int MaxArtifactKeyChars = 2048;
    // Schlüssel von artifact-view-open und Grenze der Fläche (CSS-Pixel) von artifact-view-bounds.
    // 1024: artifact_id aus tool_response hat keine Längengrenze (ArtifactCalls.Keys); bekannte Kennungen sind
    // UUIDs (36), Links (≈ 70) oder link:‹Hex› (21) – 1024 lässt Luft, ohne beliebig lange Texte anzunehmen. Ein längerer
    // Schlüssel ließe sich nur nicht in der Anzeige öffnen (Browser über „Öffnen ↗“ bleibt).
    internal const int MaxArtifactViewKeyChars = 1024;
    internal const double MaxArtifactViewExtent = 100_000;

    // längste Kennung eines Agenten im Ziel von agent-window-open. Die Kennungen des
    // Trackers sind kurz (sichere Kennungen höchstens 128 Zeichen); 200 lässt Luft, ohne beliebig lange Texte anzunehmen.
    internal const int MaxAgentIdChars = 200;

    public static WebMessage? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            var type = m.Str("type");
            return type switch
            {
                // ohne Terminalbezug: `term` wird nicht gelesen
                "open-link" => new OpenLinkMessage(m.StrictStr("uri") ?? string.Empty),
                "agent-detail" => new AgentDetailRequest(m.Str("id") ?? string.Empty),
                "log" => new LogMessage(m.Str("level") ?? "info", m.Str("text") ?? string.Empty),
                "command" => new CommandMessage(m.Str("name") ?? string.Empty),
                // ohne Terminalbezug; ungültiger path, tab, id, request oder choice verwirft die Nachricht.
                "open-file" => ReadPath(m) is { } openPath
                    ? new OpenFileMessage(openPath, ReadPosition(m, "line") ?? 1, ReadPosition(m, "column") ?? 1)
                    : null,
                "reveal-file" => ReadPath(m) is { } revealPath ? new RevealFileMessage(revealPath) : null,
                "file-changes" => ReadPath(m) is { } changesPath ? new FileChangesRequest(changesPath) : null,
                "git-diff" => ReadPath(m) is { } diffPath ? new GitDiffRequest(diffPath) : null,
                "preview-open" => ReadKey(m, "tab") is { } openTab && ReadPath(m) is { } previewPath
                    ? new PreviewOpenMessage(openTab, previewPath)
                    : null,
                "preview-close" => ReadKey(m, "tab") is { } closeTab ? new PreviewCloseMessage(closeTab) : null,
                "preview-image" => ReadKey(m, "tab") is { } imageTab && ReadKey(m, "id") is { } imageId && ReadPath(m) is { } imagePath
                    ? new PreviewImageRequest(imageTab, imageId, imagePath)
                    : null,
                "search" => ReadCount(m, "id") is { } searchId && ReadQuery(m) is { } query
                    ? new SearchRequest(searchId, query)
                    : null,
                "editor-chosen" => ReadCount(m, "request") is { } request && ReadChoice(m) is { } choice
                    ? new EditorChosenMessage(request, choice)
                    : null,
                "show-in-main" => ReadPath(m) is { } showPath
                    ? new ShowInMainMessage(showPath, ReadPosition(m, "line"), ReadQuery(m) is { Length: > 0 } showQuery ? showQuery : null,
                        ReadAnchor(m, "anchor"))
                    : null,
                // ohne Terminalbezug; nur tab (bei preview-undock auch path) verwirft die Nachricht.
                "preview-undock" => ReadKey(m, "tab") is { } undockTab && ReadPath(m) is { } undockPath
                    ? new PreviewUndockMessage(undockTab, undockPath, ReadChoiceOf(m, "kind", "doc", "text", "program", "unknown"), ReadViewState(m))
                    : null,
                "preview-reveal" => ReadKey(m, "tab") is { } revealTab
                    ? new PreviewRevealRequest(revealTab, ReadChoiceOf(m, "view", "preview", "changes"), ReadPosition(m, "line"),
                        ReadQuery(m) is { Length: > 0 } revealQuery ? revealQuery : null, ReadAnchor(m, "anchor"),
                        ReadChoiceOf(m, "diffSource", "session", "head"))
                    : null,
                "preview-ready" => new PreviewReadyMessage(),
                "preview-dock" => ReadKey(m, "tab") is { } dockTab ? new PreviewDockMessage(dockTab, ReadViewState(m)) : null,
                // Kontextmenü und Farbschema: ohne Terminalbezug; ein ungültiges theme verwirft die Nachricht.
                "set-theme" => ReadTheme(m) is { } theme ? new SetThemeMessage(theme) : null,
                "set-term-scheme" => ReadTermScheme(m) is { } scheme ? new SetTermSchemeMessage(scheme) : null,
                "focus-view" => ReadFocusView(m),
                "focus-view-hint-off" => new FocusViewHintOffMessage(),
                "link-check" => ReadLinkCheck(m),
                "terminal-link-open" => ReadTerminalLinkOpen(m),
                "open-config" => new OpenConfigMessage(),
                // ohne Terminalbezug und ohne Felder.
                "messages-request" => new MessagesRequest(),
                // ohne Terminalbezug; Ziel optional, ein vorhandenes ungültiges verwirft die Nachricht.
                "agent-window-open" => ReadAgentWindowOpen(m),
                "agents-ready" => new AgentsReadyMessage(),
                // ohne Terminalbezug und ohne Felder (wie messages-request).
                "history-request" => new HistoryRequest(),
                // ohne Terminalbezug; ungültige request oder choice verwirft die Nachricht.
                "close-background-chosen" => ReadCount(m, "request") is { } closeRequest && ReadCloseChoice(m) is { } closeChoice
                    ? new CloseBackgroundChosenMessage(closeRequest, closeChoice)
                    : null,
                // Agenten-Archiv: ohne Terminalbezug; jedes ungültige Feld verwirft die Nachricht.
                // Nutzung und Kontext: ohne Terminalbezug; ein ungültiger Abschnitt ist nur kein Ziel.
                "usage-open" => new UsageOpenMessage(ReadChoiceOf(m, "section", "top", "context")),
                "usage-close" => new UsageCloseMessage(),
                // Ab- und Andocken; der Abschnitt wie bei usage-open (ungültig = kein Ziel, die Nachricht bleibt).
                "usage-undock" => new UsageUndockMessage(ReadChoiceOf(m, "section", "top", "context")),
                "usage-dock" => new UsageDockMessage(ReadChoiceOf(m, "section", "top", "context")),
                "usage-ready" => new UsageReadyMessage(),
                // Artefakte: ohne Terminalbezug; fehlender oder ungültiger key verwirft die Nachricht.
                "artifact-seen" => ReadArtifactKey(m) is { } seenKey ? new ArtifactSeenMessage(seenKey) : null,
                // Anzeige claude.ai: ohne Terminalbezug; nur der Schlüssel, nie eine Adresse zum Laden.
                "artifact-view-open" => ReadArtifactViewKey(m) is { } viewKey ? new ArtifactViewOpenMessage(viewKey) : null,
                "artifact-open-browser" => ReadArtifactViewKey(m) is { } browserKey ? new ArtifactOpenBrowserMessage(browserKey) : null,
                "artifact-view-bounds" => ReadArtifactViewBounds(m),
                "artifact-view-close" => new ArtifactViewCloseMessage(),
                "artifact-view-consent" => new ArtifactViewConsentMessage(),
                "artifact-view-browser" => new ArtifactViewBrowserMessage(),
                "artifact-view-reload" => new ArtifactViewReloadMessage(),
                "artifact-view-undock" => new ArtifactViewUndockMessage(),
                "artifact-view-dock" => new ArtifactViewDockMessage(),
                "artifact-view-signout" => new ArtifactViewSignOutMessage(),
                "artifact-tab" => ReadArtifactTab(m),
                "artifacts-in-app" => ReadArtifactsInApp(m),
                // ohne Terminalbezug; jedes fehlende oder ungültige Feld verwirft die Nachricht.
                "artifacts-project-visible" => ReadArtifactsProjectVisible(m),
                "artifacts-project-prefs" => ReadArtifactsProjectPrefs(m),
                "voice-button-mode" => ReadVoiceButtonMode(m),
                "tasks-mcp" => ReadTasksMcp(m),
                "stats-mcp" => ReadStatsMcp(m),
                // ohne Terminalbezug; nie eine Adresse von der Seite.
                "update-check-now" => new UpdateCheckNowMessage(),
                "update-auto-check" => ReadUpdateAutoCheck(m),
                "update-open-notes" => new UpdateOpenNotesMessage(),
                // ohne Terminalbezug; nie ein Pfad von der Seite.
                "update-install" => new UpdateInstallMessage(),
                "update-wait" => new UpdateWaitMessage(),
                "update-wait-cancel" => new UpdateWaitCancelMessage(),
                "update-dialog" => ReadUpdateDialog(m),
                "update-idle-facts" => ReadUpdateIdleFacts(m),
                // ohne Terminalbezug; eine Liste mit einem ungültigen Eintrag verwirft die ganze Nachricht.
                "guide-request" => ReadGuideRequest(m),
                "guide-seen" => ReadGuideSeen(m),
                "guide-offer" => ReadGuideOffer(m),
                "guide-reset" => ReadGuideReset(m),
                "guide-enabled" => ReadGuideEnabled(m),
                "artifact-window-ready" => new ArtifactWindowReadyMessage(),
                // Fenster „Aufgaben“; ohne Terminalbezug, Kennungen streng (ungültig verwirft).
                "tasks-open" => new TasksOpenMessage(),
                "tasks-ready" => new TasksReadyMessage(),
                // Aktionsknopf der Hinweisleiste; nur bekannte Aktion und Kennung in fester Form.
                "banner-action" => ReadBannerAction(m),
                // Knöpfe des Rahmens der Hauptseite; ohne Terminalbezug und ohne Felder.
                // ohne Terminalbezug; ungültige Felder verwerfen die Nachricht (SessionSwitchMessages.cs).
                "session-switch-report" => ReadSessionSwitchReport(m),
                "session-switch-action" => ReadSessionSwitchAction(m),
                "frame-release" => new FrameReleaseMessage(),
                "frame-request" => new FrameRequestMessage(),
                // Seite der Zentrale; ohne Terminalbezug, jedes fehlende oder ungültige Pflichtfeld verwirft.
                { } centralType when centralType.StartsWith("central-", StringComparison.Ordinal) => ParseCentral(centralType, m),
                { } taskType when taskType.StartsWith("task-", StringComparison.Ordinal) => ParseTask(taskType, m),
                { } archiveType when archiveType.StartsWith("archive-", StringComparison.Ordinal) => ParseArchive(archiveType, m),
                _ => ParseTerminalMessage(type, m),
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            // ArgumentException: rohes einsames Ersatzzeichen im Text (gemessen). InvalidOperationException: letzte
            // Sicherung, so meldet System.Text.Json ungültigen Text beim Lesen; eine Nachricht darf die Sitzung nie
            // beenden (WebViewHost reicht Ausnahmen an den Dispatcher weiter, dort folgt Shutdown).
            return null;
        }
    }

    private static WebMessage? ParseTerminalMessage(string? type, JsonElement m)
    {
        if (ReadTerm(m) is not { } term) return null;
        return type switch
        {
            "ready" => new ReadyMessage(term, Dim(m, "cols", 120), Dim(m, "rows", 30)),
            "input" => new InputMessage(term, m.Str("data") ?? string.Empty),
            "binary" => new BinaryMessage(term, m.StrictStr("data") ?? string.Empty),
            "resize" => new ResizeMessage(term, Dim(m, "cols", 120), Dim(m, "rows", 30)),
            "title" => new TitleMessage(term, m.Str("title") ?? string.Empty),
            "notify" => new NotifyMessage(term, m.Str("title"), m.Str("body") ?? string.Empty),
            "progress" => new ProgressMessage(term, (int)Math.Clamp(m.Long("state"), 0, 4), (int)Math.Clamp(m.Long("value"), 0, 100)),
            "program-status" => new ProgramStatusMessage(term, m.Str("data") ?? string.Empty),
            "clipboard-write" => new ClipboardWriteMessage(term, m.Str("text") ?? string.Empty),
            "paste-request" => new PasteRequestMessage(term),
            "bell" => new BellMessage(term),
            "drop-files" => new DropFilesMessage(term),
            _ => null,
        };
    }

    /// <summary>
    /// Typname einer Nachricht wie im Bridge-Protokoll, etwa „clipboard-write“ –
    /// die eine Tabelle der Namen neben <see cref="Parse"/>, für Protokollzeilen verworfener Nachrichten. Eine fremde
    /// Unterklasse liefert ihren CLR-Namen.
    /// </summary>
    public static string TypeName(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message switch
        {
            ReadyMessage => "ready",
            InputMessage => "input",
            BinaryMessage => "binary",
            ResizeMessage => "resize",
            TitleMessage => "title",
            NotifyMessage => "notify",
            ProgressMessage => "progress",
            ProgramStatusMessage => "program-status",
            ClipboardWriteMessage => "clipboard-write",
            PasteRequestMessage => "paste-request",
            BellMessage => "bell",
            DropFilesMessage => "drop-files",
            OpenLinkMessage => "open-link",
            AgentDetailRequest => "agent-detail",
            LogMessage => "log",
            CommandMessage => "command",
            OpenFileMessage => "open-file",
            RevealFileMessage => "reveal-file",
            FileChangesRequest => "file-changes",
            GitDiffRequest => "git-diff",
            PreviewOpenMessage => "preview-open",
            PreviewCloseMessage => "preview-close",
            PreviewImageRequest => "preview-image",
            SearchRequest => "search",
            EditorChosenMessage => "editor-chosen",
            ShowInMainMessage => "show-in-main",
            PreviewUndockMessage => "preview-undock",
            PreviewRevealRequest => "preview-reveal",
            PreviewReadyMessage => "preview-ready",
            PreviewDockMessage => "preview-dock",
            SetThemeMessage => "set-theme",
            SetTermSchemeMessage => "set-term-scheme",
            FocusViewMessage => "focus-view",
            FocusViewHintOffMessage => "focus-view-hint-off",
            LinkCheckMessage => "link-check",
            TerminalLinkOpenMessage => "terminal-link-open",
            OpenConfigMessage => "open-config",
            MessagesRequest => "messages-request",
            AgentWindowOpenMessage => "agent-window-open",
            AgentsReadyMessage => "agents-ready",
            HistoryRequest => "history-request",
            CloseBackgroundChosenMessage => "close-background-chosen",
            ArchiveOpenMessage => "archive-open",
            ArchiveReadyMessage => "archive-ready",
            ArchiveSearchRequest => "archive-search",
            ArchiveSessionsRequest => "archive-sessions",
            ArchiveAgentRequest => "archive-agent",
            ArchiveCountsRequest => "archive-counts",
            ArchiveRawRequest => "archive-raw",
            ArchivePackPreviewRequest => "archive-pack-preview",
            ArchivePackRequest => "archive-pack",
            ArchivePackCancelMessage => "archive-pack-cancel",
            ArchivePackedListRequest => "archive-packed-list",
            ArchiveOpenPackedMessage => "archive-open-packed",
            ArchiveClosePackedMessage => "archive-close-packed",
            ArchiveLocationsRequest => "archive-locations",
            ArchiveChooseFolderMessage => "archive-choose-folder",
            ArchiveRemoveProjectMessage => "archive-remove-project",
            ArchiveMoveMessage => "archive-move",
            ArchiveRebuildMessage => "archive-rebuild",
            ArchiveFolderAnswerMessage => "archive-folder-answer",
            UsageOpenMessage => "usage-open",
            UsageCloseMessage => "usage-close",
            UsageUndockMessage => "usage-undock",
            UsageDockMessage => "usage-dock",
            UsageReadyMessage => "usage-ready",
            ArtifactSeenMessage => "artifact-seen",
            ArtifactViewOpenMessage => "artifact-view-open",
            ArtifactOpenBrowserMessage => "artifact-open-browser",
            ArtifactViewBoundsMessage => "artifact-view-bounds",
            ArtifactViewCloseMessage => "artifact-view-close",
            ArtifactViewConsentMessage => "artifact-view-consent",
            ArtifactViewBrowserMessage => "artifact-view-browser",
            ArtifactViewReloadMessage => "artifact-view-reload",
            ArtifactViewUndockMessage => "artifact-view-undock",
            ArtifactViewDockMessage => "artifact-view-dock",
            ArtifactViewSignOutMessage => "artifact-view-signout",
            ArtifactTabMessage => "artifact-tab",
            ArtifactsInAppMessage => "artifacts-in-app",
            ArtifactsProjectVisibleMessage => "artifacts-project-visible",
            ArtifactsProjectPrefsMessage => "artifacts-project-prefs",
            TasksMcpMessage => "tasks-mcp",
            StatsMcpMessage => "stats-mcp",
            UpdateCheckNowMessage => "update-check-now",
            UpdateAutoCheckMessage => "update-auto-check",
            UpdateOpenNotesMessage => "update-open-notes",
            UpdateInstallMessage => "update-install",
            UpdateWaitMessage => "update-wait",
            UpdateWaitCancelMessage => "update-wait-cancel",
            UpdateDialogMessage => "update-dialog",
            UpdateIdleFactsMessage => "update-idle-facts",
            GuideRequestMessage => "guide-request",
            GuideSeenMessage => "guide-seen",
            GuideOfferMessage => "guide-offer",
            GuideResetMessage => "guide-reset",
            GuideEnabledMessage => "guide-enabled",
            VoiceButtonModeMessage => "voice-button-mode",
            ArtifactWindowReadyMessage => "artifact-window-ready",
            TasksOpenMessage => "tasks-open",
            TasksReadyMessage => "tasks-ready",
            TaskRunNowMessage => "task-run-now",
            TaskStopMessage => "task-stop",
            TaskSetActiveMessage => "task-set-active",
            TaskDeleteMessage => "task-delete",
            TaskSaveMessage => "task-save",
            TaskPreviewRequest => "task-preview",
            TaskAllowMessage => "task-allow",
            TaskReviewMessage => "task-review",
            TaskRuleCheckMessage => "task-rule-check",
            TaskSeenMessage => "task-seen",
            TaskDetailRequest => "task-detail",
            TaskContinueMessage => "task-continue",
            TaskOpenFolderMessage => "task-open-folder",
            BannerActionMessage => "banner-action",
            CentralReadyMessage => "central-ready",
            CentralSelectMessage => "central-select",
            CentralFrontMessage => "central-front",
            CentralResumeMessage => "central-resume",
            CentralNewMessage => "central-new",
            CentralContinueLastMessage => "central-continue-last",
            CentralAttachMessage => "central-attach",
            CentralOpenFolderMessage => "central-open-folder",
            CentralDropFolderMessage => "central-drop-folder",
            CentralHideMessage => "central-hide",
            CentralUnhideMessage => "central-unhide",
            CentralRevealMessage => "central-reveal",
            CentralCopyIdMessage => "central-copy-id",
            CentralMessagesRequest => "central-messages",
            CentralRefreshMessage => "central-refresh",
            CentralPrefsMessage => "central-prefs",
            CentralRecheckMessage => "central-recheck",
            CentralTaskContinueMessage => "central-task-continue",
            CentralOpenMessage => "central-open",   // Hauptseite
            CentralFrameBoundsMessage => "central-frame-bounds",   // Rahmen
            CentralSideToggleMessage => "central-side-toggle",
            CentralSideFrontMessage => "central-side-front",
            CentralSideWithMessage => "central-side-with",
            CentralSideEndMessage => "central-side-end",
            CentralReleaseMessage => "central-release",
            CentralReframeMessage => "central-reframe",
            CentralAreaMessage => "central-area",
            CentralStatsHintMessage => "central-stats-hint",
            FrameReleaseMessage => "frame-release",   // Hauptseite
            FrameRequestMessage => "frame-request",
            SessionSwitchReportMessage => "session-switch-report",
            SessionSwitchActionMessage => "session-switch-action",
            _ => message.GetType().Name,
        };
    }

    /// <summary>
    /// Nachricht eines Terminals: jede mit dem Feld <c>term</c>. Grund im Protokoll verworfener
    /// Nachrichten des Agentenfensters: diese „(kein Terminal)“, alle anderen „(nur im Hauptfenster)“.
    /// </summary>
    public static bool IsTerminalMessage(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message is ReadyMessage or InputMessage or BinaryMessage or ResizeMessage or TitleMessage or NotifyMessage
            or ProgressMessage or ProgramStatusMessage or ClipboardWriteMessage or PasteRequestMessage or BellMessage
            or DropFilesMessage;
    }

    /// <summary>
    /// Terminal-Kennung: fehlt, JSON-null oder leer → „main“; sonst nur Text nach
    /// <c>^[A-Za-z0-9_-]{1,40}$</c>. Alles andere (auch eine Zahl oder ein einsames Ersatzzeichen) → null, die
    /// Nachricht wird verworfen.
    /// </summary>
    private static string? ReadTerm(JsonElement m)
    {
        if (!m.TryGet("term", out var v) || v.ValueKind == JsonValueKind.Null) return MainTerm;
        if (!v.TryGetString(out var term)) return null;
        if (term.Length == 0) return MainTerm;
        return TermPattern().IsMatch(term) ? term : null;
    }

    /// <summary>Spalten/Zeilen: nur plausible Werte, sonst Ersatzwert.</summary>
    private static int Dim(JsonElement m, string name, int fallback)
    {
        var v = m.Long(name);
        return v is > 0 and < 10_000 ? (int)v : fallback;
    }

    /// <summary>
    /// Schlüssel eines Workflow-Laufs (runKey): Text aus 1–80 Zeichen <c>A–Z a–z 0–9 _ - :</c> (ohne Zeilenumbruch am
    /// Ende). Der Tracker bildet ihn aus <c>runId</c>, <c>taskId</c> bzw. <c>tool_use_id</c> nur, wenn diese Regel
    /// gilt, sonst <c>run-&lt;n&gt;</c>; der Parser verwirft <c>agent-window-open</c> mit anderem runKey.
    /// </summary>
    public static bool IsValidRunKey(string? value) => value is not null && RunKeyPattern().IsMatch(value);

    /// <summary>
    /// Kennung eines Agenten im Ziel von <c>agent-window-open</c>: Text aus 1–200 Zeichen ohne
    /// Steuerzeichen (<see cref="char.IsControl(char)"/>: C0, DEL, C1, auch Tab und Zeilenumbruch). Ob es den Agenten gibt,
    /// entscheidet erst die Seite.
    /// </summary>
    public static bool IsValidAgentId(string? value) =>
        value is { Length: > 0 and <= MaxAgentIdChars } && !value.Any(char.IsControl);

    /// <summary><c>agent-window-open</c>: <c>runKey</c> und <c>agentId</c> optional – fehlt oder JSON <c>null</c> = kein
    /// Ziel; jede andere Form, die kein gültiger Wert ist (Zahl, <c>""</c>, Steuerzeichen, einsames Ersatzzeichen, ungültiger
    /// Lauf), verwirft die ganze Nachricht (null).</summary>
    private static AgentWindowOpenMessage? ReadAgentWindowOpen(JsonElement m) =>
        TryReadOptional(m, "runKey", IsValidRunKey, out var runKey) && TryReadOptional(m, "agentId", IsValidAgentId, out var agentId)
        && TryReadOptional(m, "frame", static f => f == AgentWindowFrames.Background, out var frame)
            ? new AgentWindowOpenMessage(runKey, agentId, frame)
            : null;

    /// <summary>Optionales Textfeld streng: fehlt oder JSON <c>null</c> → true mit null; ein echter JSON-Text (kein einsames
    /// Ersatzzeichen), den <paramref name="isValid"/> annimmt → true mit dem Text; sonst false (Nachricht verwerfen).
    /// Er trennt „fehlt“ von „ungültig“.</summary>
    private static bool TryReadOptional(JsonElement m, string name, Func<string, bool> isValid, out string? value)
    {
        value = null;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var text) || !isValid(text)) return false;
        value = text;
        return true;
    }

    /// <summary><c>path</c> der Datei-Nachrichten streng: nur ein echter JSON-Text (keine Zahl, kein einsames
    /// Ersatzzeichen) mit 1–32 767 Zeichen ohne NUL; sonst null (die Nachricht wird verworfen). Gekürzt oder normalisiert
    /// wird nichts – die Pfadregel und Regel 13.6 prüft der Host danach selbst.</summary>
    private static string? ReadPath(JsonElement m) =>
        m.TryGet("path", out var v) && v.TryGetString(out var path)
            && path.Length is > 0 and <= MaxPathChars && !path.Contains('\0')
            ? path
            : null;

    /// <summary>Schlüssel eines Artefakts (<c>key</c> von <c>artifact-seen</c>): echter JSON-Text mit 1–2048 Zeichen ohne NUL
    /// (Kennung oder Link); sonst null (die Nachricht wird verworfen).</summary>
    private static string? ReadArtifactKey(JsonElement m) =>
        m.TryGet("key", out var v) && v.TryGetString(out var key) && key.Length is > 0 and <= MaxArtifactKeyChars && !key.Contains('\0')
            ? key
            : null;

    /// <summary>Schlüssel von <c>artifact-view-open</c>: echter JSON-Text mit 1–1024 Zeichen ohne
    /// Steuerzeichen (<see cref="char.IsControl(char)"/>); sonst null (die Nachricht wird verworfen). Die Schlüssel des
    /// Trackers sind <c>artifact_id</c>, UUID oder ein Artefakt-Link, die des Hosts für fremde Links <c>link:</c> und 16
    /// Hex-Zeichen (Grenze siehe <see cref="MaxArtifactViewKeyChars"/>).</summary>
    private static string? ReadArtifactViewKey(JsonElement m) =>
        m.TryGet("key", out var v) && v.TryGetString(out var key) && key.Length is > 0 and <= MaxArtifactViewKeyChars
            && !key.Any(char.IsControl)
            ? key
            : null;

    /// <summary><c>artifact-tab</c>: <c>action</c> Pflicht, genau eine der zehn Aktionen; <c>key</c>
    /// wie bei <c>artifact-view-open</c> (Pflicht außer bei <c>window</c>, <c>menu-open</c> und <c>menu-close</c>, dort ignoriert); sonst null (verworfen).</summary>
    private static ArtifactTabMessage? ReadArtifactTab(JsonElement m)
    {
        if (!m.TryGet("action", out var a) || !a.TryGetString(out var action) || !ArtifactTabActions.All.Contains(action)) return null;
        if (action is ArtifactTabActions.Window or ArtifactTabActions.MenuOpen or ArtifactTabActions.MenuClose) return new ArtifactTabMessage(action, null);
        return ReadArtifactViewKey(m) is { } key ? new ArtifactTabMessage(action, key) : null;
    }

    /// <summary><c>artifact-view-bounds</c>: <c>visible</c> Pflicht als JSON-Wahrheitswert. Bei
    /// <c>false</c> ist die Nachricht immer gültig und das Rechteck 0 (Ausblenden darf nie an einem kaputten Rechteck
    /// scheitern, sonst bliebe die Anzeige über einem Menü stehen); bei <c>true</c> müssen <c>x</c>, <c>y</c>,
    /// <c>width</c>, <c>height</c> endliche JSON-Zahlen von 0 bis 100 000 sein, sonst wird sie verworfen.</summary>
    private static ArtifactViewBoundsMessage? ReadArtifactViewBounds(JsonElement m)
    {
        if (!m.TryGet("visible", out var visible) || visible.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
        if (visible.ValueKind == JsonValueKind.False) return new ArtifactViewBoundsMessage(false, 0, 0, 0, 0);
        return ReadExtent(m, "x") is { } x && ReadExtent(m, "y") is { } y
            && ReadExtent(m, "width") is { } width && ReadExtent(m, "height") is { } height
            ? new ArtifactViewBoundsMessage(true, x, y, width, height)
            : null;
    }

    /// <summary>Wert des Rechtecks: endliche JSON-Zahl (kein Text) von 0 bis <see cref="MaxArtifactViewExtent"/>; sonst null.</summary>
    private static double? ReadExtent(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            && double.IsFinite(d) && d is >= 0 and <= MaxArtifactViewExtent
            ? d
            : null;

    /// <summary><c>artifacts-in-app</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static ArtifactsInAppMessage? ReadArtifactsInApp(JsonElement m) =>
        m.TryGet("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new ArtifactsInAppMessage(on.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>artifacts-project-visible</c>: <c>visible</c> Pflicht als JSON-Wahrheitswert;
    /// sonst null (verworfen).</summary>
    private static ArtifactsProjectVisibleMessage? ReadArtifactsProjectVisible(JsonElement m) =>
        m.TryGet("visible", out var visible) && visible.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new ArtifactsProjectVisibleMessage(visible.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>artifacts-project-prefs</c>: <c>sort</c> Pflicht, genau einer der
    /// <see cref="CockpitConfig.ArtifactsProjectSortValues"/> (ordinal), und <c>open</c> Pflicht als JSON-Wahrheitswert; sonst
    /// null (verworfen).</summary>
    private static ArtifactsProjectPrefsMessage? ReadArtifactsProjectPrefs(JsonElement m) =>
        m.TryGet("sort", out var sort) && sort.TryGetString(out var text)
        && CockpitConfig.ArtifactsProjectSortValues.Contains(text, StringComparer.Ordinal)
        && m.TryGet("open", out var open) && open.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new ArtifactsProjectPrefsMessage(text, open.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>voice-button-mode</c>: <c>mode</c> Pflicht, genau einer der <see cref="CockpitConfig.VoiceButtonModeValues"/>
    /// (ordinal, kein anderer Text); sonst null (verworfen).</summary>
    private static VoiceButtonModeMessage? ReadVoiceButtonMode(JsonElement m) =>
        m.TryGet("mode", out var mode) && mode.ValueKind == JsonValueKind.String
        && mode.GetString() is { } text && CockpitConfig.VoiceButtonModeValues.Contains(text, StringComparer.Ordinal)
            ? new VoiceButtonModeMessage(text)
            : null;

    /// <summary><c>tasks-mcp</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static TasksMcpMessage? ReadTasksMcp(JsonElement m) =>
        m.TryGet("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new TasksMcpMessage(on.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>stats-mcp</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static StatsMcpMessage? ReadStatsMcp(JsonElement m) =>
        m.TryGet("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new StatsMcpMessage(on.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>update-auto-check</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static UpdateAutoCheckMessage? ReadUpdateAutoCheck(JsonElement m) =>
        m.TryGet("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new UpdateAutoCheckMessage(on.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>update-dialog</c>: <c>open</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static UpdateDialogMessage? ReadUpdateDialog(JsonElement m) =>
        m.TryGet("open", out var open) && open.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new UpdateDialogMessage(open.ValueKind == JsonValueKind.True)
            : null;

    /// <summary><c>update-idle-facts</c>: <c>promptEmpty</c> Wahrheitswert oder null/fehlt, <c>lastInputAt</c> ganze Zahl ≥ 0 oder
    /// null/fehlt; jeder andere Typ oder Wert verwirft die Nachricht.</summary>
    private static UpdateIdleFactsMessage? ReadUpdateIdleFacts(JsonElement m)
    {
        bool? empty = null;
        if (m.TryGet("promptEmpty", out var e) && e.ValueKind != JsonValueKind.Null)
        {
            if (e.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            empty = e.ValueKind == JsonValueKind.True;
        }
        long? last = null;
        if (m.TryGet("lastInputAt", out var l) && l.ValueKind != JsonValueKind.Null)
        {
            if (l.ValueKind != JsonValueKind.Number || !l.TryGetInt64(out var n) || n < 0) return null;
            last = n;
        }
        return new UpdateIdleFactsMessage(empty, last);
    }

    /// <summary>Höchstzahl der Einträge einer Liste der Anleitung (<see cref="GuideRules.MaxEntries"/>).</summary>
    private const int MaxGuideList = GuideRules.MaxEntries;

    /// <summary>Genau die Fenster einer Folge: <c>central</c>, <c>cockpit</c>, <c>agents</c>.</summary>
    private static readonly string[] GuideSeries = ["central", "cockpit", "agents"];

    /// <summary>Liste <c>[{ id, v }]</c> mit höchstens <paramref name="max"/> Einträgen, mindestens <paramref name="min"/>; ein ungültiger
    /// Eintrag (Kennung nach <see cref="GuideRules.IsValidId"/>, <c>v</c> ganze JSON-Zahl nach <see cref="GuideRules.IsValidVersion"/>,
    /// fremde Form) macht das Ergebnis null (die ganze Nachricht fällt weg).</summary>
    private static List<GuideItem>? ReadGuideItems(JsonElement m, string name, int min)
    {
        if (!m.TryGet(name, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        var count = arr.GetArrayLength();
        if (count < min || count > MaxGuideList) return null;
        var items = new List<GuideItem>(count);
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object
                || !e.TryGet("id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { } idText || !GuideRules.IsValidId(idText)
                || !e.TryGet("v", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var version) || !GuideRules.IsValidVersion(version))
                return null;
            items.Add(new GuideItem(idText, version));
        }
        return items;
    }

    /// <summary>Optionales Feld mit Wahrheitswert: fehlt es, <c>false</c>; ist es da, aber kein Wahrheitswert (auch <c>null</c>), null
    /// (verworfen).</summary>
    private static bool? ReadOptionalBool(JsonElement m, string name) =>
        !m.TryGet(name, out var v) ? false : v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };

    /// <summary><c>guide-request</c>: <c>known</c> Pflicht (1–64 gültige Einträge), <c>series</c> optional (genau einer der drei Namen),
    /// <c>force</c> optional (Wahrheitswert); sonst null (verworfen).</summary>
    private static GuideRequestMessage? ReadGuideRequest(JsonElement m)
    {
        if (ReadGuideItems(m, "known", 1) is not { } known) return null;
        string? series = null;
        if (m.TryGet("series", out var s))
        {
            if (s.ValueKind != JsonValueKind.String || s.GetString() is not { } text || !GuideSeries.Contains(text, StringComparer.Ordinal)) return null;
            series = text;
        }
        return ReadOptionalBool(m, "force") is { } force ? new GuideRequestMessage(known, series, force) : null;
    }

    /// <summary><c>guide-seen</c>: <c>items</c> Pflicht (0–64 gültige Einträge), <c>release</c> optional (Wahrheitswert).</summary>
    private static GuideSeenMessage? ReadGuideSeen(JsonElement m) =>
        ReadGuideItems(m, "items", 0) is { } items && ReadOptionalBool(m, "release") is { } release
            ? new GuideSeenMessage(items, release)
            : null;

    /// <summary><c>guide-offer</c>: <c>action</c> genau <c>shown</c> oder <c>accepted</c>, <c>v</c> ganze JSON-Zahl 1–999 (beide Pflicht).</summary>
    private static GuideOfferMessage? ReadGuideOffer(JsonElement m) =>
        m.TryGet("action", out var action) && action.ValueKind == JsonValueKind.String
        && action.GetString() is { } text && text is "shown" or "accepted"
        && m.TryGet("v", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var version) && GuideRules.IsValidVersion(version)
            ? new GuideOfferMessage(text, version)
            : null;

    /// <summary><c>guide-reset</c>: <c>ids</c> Pflicht, 0–64 Kennungen nach <see cref="GuideRules.IsValidId"/> (leer = alle).</summary>
    private static GuideResetMessage? ReadGuideReset(JsonElement m)
    {
        if (!m.TryGet("ids", out var arr) || arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() > MaxGuideList) return null;
        var ids = new List<string>(arr.GetArrayLength());
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String || e.GetString() is not { } id || !GuideRules.IsValidId(id)) return null;
            ids.Add(id);
        }
        return new GuideResetMessage(ids);
    }

    /// <summary><c>guide-enabled</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static GuideEnabledMessage? ReadGuideEnabled(JsonElement m) =>
        m.TryGet("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? new GuideEnabledMessage(on.ValueKind == JsonValueKind.True)
            : null;
    /// <summary>Kennung eines Vorschau-Reiters (<c>tab</c>) bzw. eines Bildes (<c>id</c> von <c>preview-image</c>): Text
    /// wie <c>term</c> (<see cref="TermPattern"/>), aber Pflicht – fehlt, null oder "" verwirft die Nachricht (anders als
    /// bei <c>term</c> kein „main“).</summary>
    private static string? ReadKey(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.TryGetString(out var key) && TermPattern().IsMatch(key) ? key : null;

    /// <summary>Zeile bzw. Spalte: nur eine ganze JSON-Zahl (kein Text wie "7", kein 1.5) ab 1, Werte über 10 000 000
    /// werden darauf geklemmt; sonst null (<c>open-file</c> setzt dann 1, <c>show-in-main</c> behält null).</summary>
    private static int? ReadPosition(JsonElement m, string name)
    {
        if (!m.TryGet(name, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var n) || n < 1)
            return null;
        return (int)Math.Min(n, MaxPosition);
    }

    /// <summary><c>id</c> von <c>search</c> und <c>request</c> von <c>editor-chosen</c>: ganze JSON-Zahl von 1 bis
    /// <see cref="int.MaxValue"/>; sonst null (die Nachricht wird verworfen).</summary>
    private static int? ReadCount(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= 1 ? n : null;

    /// <summary><c>query</c> ist Freitext: ersetzend gelesen (U+FFFD), höchstens 200 Zeichen; kein Text oder länger →
    /// null (<c>search</c> wird verworfen, <c>show-in-main</c> ohne Suche).</summary>
    private static string? ReadQuery(JsonElement m) =>
        m.TryGet("query", out var v) && v.GetStringOrReplacement() is { Length: <= MaxQueryChars } query ? query : null;

    // ---- Felder der Vorschau-Nachrichten, alle mit Standardwert

    internal const int MaxStateLine = 10_000_000;
    internal const int MaxStateOffset = 100_000;
    internal const int MaxAnchorChars = 200;

    /// <summary>Text-Feld, das genau einem der <paramref name="allowed"/> Werte gleichen muss (ordinal, echter JSON-Text);
    /// fehlt es oder gleicht es keinem, null.</summary>
    private static string? ReadChoiceOf(JsonElement m, string name, params string[] allowed) =>
        m.TryGet(name, out var v) && v.TryGetString(out var text) && allowed.Contains(text, StringComparer.Ordinal) ? text : null;

    /// <summary><c>banner-action</c>: <c>id</c> genau eine Kennung aus <see cref="BannerActions"/>; <c>data</c> bei
    /// <c>keep-cron</c> eine Kennung des Hosts in der Form von <c>term</c>, bei <c>archive-folder</c> genau <c>default</c>;
    /// sonst null (verworfen).</summary>
    private static BannerActionMessage? ReadBannerAction(JsonElement m) =>
        ReadChoiceOf(m, "id", BannerActions.KeepCron, BannerActions.ArchiveFolder) switch
        {
            BannerActions.KeepCron when ReadKey(m, "data") is { } cron => new BannerActionMessage(BannerActions.KeepCron, cron),
            BannerActions.ArchiveFolder when ReadChoiceOf(m, "data", "default") is { } place => new BannerActionMessage(BannerActions.ArchiveFolder, place),
            _ => null,
        };

    /// <summary>Sprungmarke (<c>anchor</c>): echter JSON-Text aus 1–200 Zeichen ohne Steuerzeichen
    /// (<see cref="char.IsControl(char)"/>); sonst null.</summary>
    private static string? ReadAnchor(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.TryGetString(out var anchor)
            && anchor.Length is > 0 and <= MaxAnchorChars && !anchor.Any(char.IsControl)
            ? anchor
            : null;

    /// <summary>Ganze JSON-Zahl in <paramref name="min"/>–<paramref name="max"/> (kein Text, keine Bruchzahl, nicht
    /// geklemmt); sonst null.</summary>
    private static int? ReadBounded(JsonElement m, string name, int min, int max) =>
        m.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= min && n <= max
            ? (int)n
            : null;

    /// <summary>Ansicht aus <c>state</c>: fehlt es oder ist es kein Objekt, gilt
    /// <see cref="PreviewViewState.Default"/>; jedes fehlende oder ungültige Feld bekommt den Wert von Default. Wirft nie.</summary>
    private static PreviewViewState ReadViewState(JsonElement m)
    {
        var d = PreviewViewState.Default;
        if (!m.TryGet("state", out var s) || s.ValueKind != JsonValueKind.Object) return d;
        return new PreviewViewState(
            ReadChoiceOf(s, "view", "preview", "changes") ?? d.View,
            ReadChoiceOf(s, "diffSource", "session", "head") ?? d.DiffSource,
            ReadBounded(s, "line", 1, MaxStateLine),
            ReadBounded(s, "offset", 0, MaxStateOffset) ?? d.Offset,
            ReadBounded(s, "top", 0, MaxStateLine),
            ReadBounded(s, "left", 0, MaxStateLine) ?? d.Left,
            s.TryGet("end", out var end) && end.ValueKind == JsonValueKind.True,
            ReadAnchor(s, "anchor"),
            s.TryGet("query", out var q) && q.TryGetString(out var query) && query.Length is > 0 and <= MaxQueryChars ? query : null);
    }

    /// <summary><c>choice</c> von <c>editor-chosen</c> streng: "" oder bis 40 Zeichen <c>a–z 0–9 -</c>; sonst null.</summary>
    private static string? ReadChoice(JsonElement m) =>
        m.TryGet("choice", out var v) && v.TryGetString(out var choice) && ChoicePattern().IsMatch(choice) ? choice : null;

    /// <summary><c>choice</c> von <c>close-background-chosen</c> streng: nur ein echter JSON-Text, genau „keep“, „stop“ oder
    /// „cancel“ (ordinal: „Keep“ und "" nicht); sonst null (die Nachricht wird verworfen).</summary>
    private static string? ReadCloseChoice(JsonElement m) =>
        m.TryGet("choice", out var v) && v.TryGetString(out var choice)
            && choice is CloseBackgroundChoices.Keep or CloseBackgroundChoices.Stop or CloseBackgroundChoices.Cancel
            ? choice
            : null;

    /// <summary><c>theme</c> von <c>set-theme</c> streng: nur ein echter JSON-Text (keine Zahl, kein einsames
    /// Ersatzzeichen), genau einer der <see cref="CockpitConfig.ThemeValues"/> (ordinal: „Dark“ und „dark “ nicht); sonst null (die
    /// Nachricht wird verworfen).</summary>
    private static string? ReadTheme(JsonElement m) =>
        m.TryGet("theme", out var v) && v.TryGetString(out var theme) && CockpitConfig.ThemeValues.Contains(theme, StringComparer.Ordinal)
            ? theme
            : null;

    /// <summary><c>scheme</c> von <c>set-term-scheme</c> streng wie <see cref="ReadTheme"/>: nur ein echter JSON-Text, genau
    /// einer der <see cref="CockpitConfig.TerminalColorSchemeValues"/>; sonst null (die Nachricht wird verworfen).</summary>
    private static string? ReadTermScheme(JsonElement m) =>
        m.TryGet("scheme", out var v) && v.TryGetString(out var scheme)
        && CockpitConfig.TerminalColorSchemeValues.Contains(scheme, StringComparer.Ordinal)
            ? scheme
            : null;

    /// <summary><c>focus-view</c>: <c>on</c> Pflicht als JSON-Wahrheitswert; sonst null (verworfen).</summary>
    private static FocusViewMessage? ReadFocusView(JsonElement m) =>
        m.TryGet("on", out var on) && (on.ValueKind == JsonValueKind.True || on.ValueKind == JsonValueKind.False)
            ? new FocusViewMessage(on.ValueKind == JsonValueKind.True)
            : null;

    /// <summary>Höchstzahl der Einträge von <c>link-check</c>.</summary>
    public const int MaxLinkCheckItems = 20;
    /// <summary>Höchstlänge eines Eintrags von <c>link-check</c> und der Felder von <c>terminal-link-open</c>.</summary>
    public const int MaxLinkChars = 1024;
    /// <summary>Höchstlänge von <c>uri</c> bei <c>terminal-link-open</c>: URLs gehen wie bei <c>open-link</c> (dort
    /// ohne eigene Grenze) auch über 1024 Zeichen; nur Pfadtext und <c>link-check</c> bleiben bei 1024.</summary>
    public const int MaxUriChars = 32768;

    /// <summary><c>link-check</c>: <c>id</c> ≥ 1 und <c>items</c> als Liste von JSON-Texten (je 1 bis 1024 Zeichen, höchstens 20);
    /// jede Abweichung verwirft die ganze Nachricht.</summary>
    private static LinkCheckMessage? ReadLinkCheck(JsonElement m)
    {
        if (ReadCount(m, "id") is not { } id || !m.TryGet("items", out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var items = new List<string>();
        foreach (var e in v.EnumerateArray())
        {
            if (items.Count >= MaxLinkCheckItems || !e.TryGetString(out var text) || text.Length is 0 or > MaxLinkChars) return null;
            items.Add(text);
        }
        return new LinkCheckMessage(id, items);
    }

    /// <summary><c>terminal-link-open</c>: genau eines von <c>uri</c> (1 bis 32768 Zeichen) und <c>path</c> (1 bis 1024; JSON
    /// <c>null</c> gilt als fehlend); sonst verworfen.</summary>
    private static TerminalLinkOpenMessage? ReadTerminalLinkOpen(JsonElement m)
    {
        if (!TryReadLinkField(m, "uri", MaxUriChars, out var uri) || !TryReadLinkField(m, "path", MaxLinkChars, out var path)) return null;
        return (uri is null) == (path is null) ? null : new TerminalLinkOpenMessage(uri, path);
    }

    private static bool TryReadLinkField(JsonElement m, string name, int maxChars, out string? value)
    {
        value = null;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var text) || text.Length is 0 || text.Length > maxChars) return false;
        value = text;
        return true;
    }

    // ---- Seite der Zentrale: jedes fehlende oder ungültige Pflichtfeld
    //      verwirft die Nachricht; weitere Felder zählen nicht (auch kein hwnd und kein Pfad bei central-drop-folder).

    private static WebMessage? ParseCentral(string type, JsonElement m) => type switch
    {
        "central-ready" => new CentralReadyMessage(),
        "central-select" => ReadCentralSelect(m),
        "central-front" => ReadCentralFront(m),
        "central-resume" => ReadSessionId(m) is { } resumeId ? new CentralResumeMessage(resumeId) : null,
        "central-new" => ReadPathField(m, "cwd") is { } newCwd ? new CentralNewMessage(newCwd) : null,
        "central-continue-last" => ReadPathField(m, "cwd") is { } lastCwd ? new CentralContinueLastMessage(lastCwd) : null,
        "central-attach" => ReadBackgroundId(m) is { } backgroundId && ReadPathField(m, "cwd") is { } attachCwd
            ? new CentralAttachMessage(backgroundId, attachCwd)
            : null,
        "central-open-folder" => new CentralOpenFolderMessage(),
        "central-drop-folder" => new CentralDropFolderMessage(),
        "central-hide" => ReadPathField(m, "cwd") is { } hideCwd ? new CentralHideMessage(hideCwd) : null,
        "central-unhide" => ReadPathField(m, "cwd") is { } unhideCwd ? new CentralUnhideMessage(unhideCwd) : null,
        "central-reveal" => ReadPathField(m, "cwd") is { } revealCwd ? new CentralRevealMessage(revealCwd) : null,
        "central-copy-id" => ReadSessionId(m) is { } copyId ? new CentralCopyIdMessage(copyId) : null,
        "central-messages" => ReadSessionId(m) is { } messagesId ? new CentralMessagesRequest(messagesId) : null,
        "central-refresh" => new CentralRefreshMessage(),
        "central-prefs" => ReadCentralPrefs(m),
        "central-recheck" => new CentralRecheckMessage(),
        // Knopf „◈ Zentrale“ der Hauptseite, ohne Felder (die Zentrale verwirft ihn).
        "central-open" => new CentralOpenMessage(),
        // „Im Gespräch fortsetzen“ der Zentrale, Kennungen streng wie bei task-continue.
        "central-task-continue" => ReadTaskId(m) is { } ctId && ReadRunId(m) is { } ctRun ? new CentralTaskContinueMessage(ctId, ctRun) : null,
        // Rahmen und Bereiche der Zentrale.
        "central-frame-bounds" => ReadExtent(m, "x") is { } fx && ReadExtent(m, "y") is { } fy
                                  && ReadExtent(m, "width") is { } fw && ReadExtent(m, "height") is { } fh
            ? new CentralFrameBoundsMessage(fx, fy, fw, fh)
            : null,
        // die Zeile wie bei central-front, genau eins von sessionId und pid.
        "central-side-toggle" => TryReadRowTarget(m, allowNone: false, out var toggleId, out var togglePid)
                                 && ReadFlag(m, "raise") is { } raise
            ? new CentralSideToggleMessage(toggleId, togglePid, raise)
            : null,
        "central-side-front" => TryReadRowTarget(m, allowNone: true, out var frontId, out var frontPid)
            ? new CentralSideFrontMessage(frontId, frontPid)
            : null,
        "central-side-end" => new CentralSideEndMessage(),
        "central-release" => TryReadRowTarget(m, allowNone: false, out var releaseId, out var releasePid)
            ? new CentralReleaseMessage(releaseId, releasePid)
            : null,
        "central-reframe" => TryReadRowTarget(m, allowNone: false, out var reframeId, out var reframePid)
            ? new CentralReframeMessage(reframeId, reframePid)
            : null,
        "central-area" => ReadChoiceOf(m, "area", CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Artifacts, CentralAreas.Tasks, CentralAreas.Stats) is { } area
            ? new CentralAreaMessage(area)
            : null,
        "central-stats-hint" => ReadStatsHint(m),
        // diese Zeile und die gewählte je wie bei central-front, nie zweimal dieselbe.
        "central-side-with" => TryReadRowTarget(m, allowNone: false, out var withThisId, out var withThisPid)
                               && TryReadRowTarget(m, allowNone: false, out var withId, out var withPid, "withSessionId", "withPid")
                               && !SameRow(withThisId, withThisPid, withId, withPid)
            ? new CentralSideWithMessage(withThisId, withThisPid, withId, withPid)
            : null,
        _ => null,
    };

    private const int MaxStatsHintItems = 500;
    private const int MaxStatsHintKeyChars = 4096;

    /// <summary><c>central-stats-hint</c>: <c>n</c> ganze JSON-Zahl ≥ 1, <c>action</c> genau
    /// <see cref="CentralStatsHintActions"/>, 1–500 <c>items</c> mit <c>key</c> (1–4096 Zeichen) und <c>level</c>; ein falscher Eintrag
    /// verwirft die ganze Nachricht.</summary>
    private static CentralStatsHintMessage? ReadStatsHint(JsonElement m)
    {
        if (!m.TryGet("n", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var n) || n < 1) return null;
        if (ReadChoiceOf(m, "action", CentralStatsHintActions.Seen, CentralStatsHintActions.Restore) is not { } action) return null;
        if (!m.TryGet("items", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        if (list.GetArrayLength() is < 1 or > MaxStatsHintItems) return null;
        var items = new List<(string Key, string Level)>();
        foreach (var e in list.EnumerateArray())
        {
            if (!e.TryGet("key", out var k) || !k.TryGetString(out var key) || key.Length is < 1 or > MaxStatsHintKeyChars) return null;
            if (ReadChoiceOf(e, "level", "warn", "info") is not { } level) return null;
            items.Add((key, level));
        }
        return new CentralStatsHintMessage(n, action, items);
    }

    /// <summary>Zeile einer Nachricht des Rahmens wie bei <c>central-front</c>: genau eins von
    /// <c>sessionId</c> (GUID) und <c>pid</c> (ganze JSON-Zahl ≥ 1); fehlt oder null gilt als nicht da, ein vorhandenes
    /// ungültiges Feld oder beide verwerfen. <paramref name="allowNone"/> (nur <c>central-side-front</c>): keins ist erlaubt
    /// (keine Fokusspalte), und <c>sessionId</c> <c>""</c> gilt dort als fehlend. <paramref name="idField"/> und
    /// <paramref name="pidField"/>: Namen der beiden Felder.</summary>
    private static bool TryReadRowTarget(JsonElement m, bool allowNone, out string? sessionId, out int? pid,
                                         string idField = "sessionId", string pidField = "pid")
    {
        pid = null;
        sessionId = null;
        var emptyId = allowNone && m.TryGet(idField, out var v) && v.ValueKind == JsonValueKind.String
                      && v.TryGetString(out var text) && text.Length == 0;
        if (!emptyId && !TryReadOptional(m, idField, Launch.HandoffArguments.IsSessionId, out sessionId)) return false;
        if (!TryReadOptionalPid(m, pidField, out pid)) return false;
        if (sessionId is not null && pid is not null) return false;
        return allowNone || sessionId is not null || pid is not null;
    }

    /// <summary>Zwei Zeilen in derselben Form gleich (Kennung Groß/Klein egal, gleiche Nummer); <c>central-side-with</c> verwirft
    /// sie. Kennung und Nummer desselben Cockpits erkennt erst der Host an seinen Statusdateien.</summary>
    private static bool SameRow(string? id, int? pid, string? otherId, int? otherPid) =>
        (id is not null && string.Equals(id, otherId, StringComparison.OrdinalIgnoreCase)) || (pid is not null && pid == otherPid);

    /// <summary>Feld <paramref name="name"/> (<c>pid</c>, <c>withPid</c>) wahlweise: fehlt oder null → true mit null; ganze
    /// JSON-Zahl 1 bis <see cref="int.MaxValue"/> → true mit dem Wert; jede andere Form → false (verwerfen).</summary>
    private static bool TryReadOptionalPid(JsonElement m, string name, out int? pid)
    {
        pid = null;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        pid = ReadCount(m, name);
        return pid is not null;
    }

    /// <summary><c>sessionId</c> streng: echter JSON-Text in GUID-Form (<see cref="Launch.HandoffArguments.IsSessionId"/>,
    /// die Form, die <c>--resume</c> nimmt); sonst null.</summary>
    private static string? ReadSessionId(JsonElement m) =>
        m.TryGet("sessionId", out var v) && v.TryGetString(out var id) && Launch.HandoffArguments.IsSessionId(id) ? id : null;

    /// <summary><c>backgroundId</c> streng: Kurzkennung nach <see cref="Hooks.HookOrigin.IsValidJobId"/> (beginnt nie mit „-“,
    /// das Argument von <c>attach</c>); sonst null.</summary>
    private static string? ReadBackgroundId(JsonElement m) =>
        m.TryGet("backgroundId", out var v) && v.TryGetString(out var id) && Hooks.HookOrigin.IsValidJobId(id) ? id : null;

    /// <summary><c>central-select</c>: <c>scope</c> genau all, project, session oder side; <c>key</c> bei all und side
    /// fehlt oder null, bei
    /// project ein Pfad (<see cref="ReadPathField"/>), bei session eine Kennung in GUID-Form oder <c>pid:‹n›</c>
    /// (<see cref="IsPidKey"/>); sonst null.</summary>
    private static CentralSelectMessage? ReadCentralSelect(JsonElement m)
    {
        switch (ReadChoiceOf(m, "scope", CentralScopes.All, CentralScopes.Project, CentralScopes.Session, CentralScopes.Side))
        {
            case CentralScopes.All:
                return !m.TryGet("key", out var key) || key.ValueKind == JsonValueKind.Null ? new CentralSelectMessage(CentralScopes.All, null) : null;
            case CentralScopes.Side:
                return !m.TryGet("key", out var sideKey) || sideKey.ValueKind == JsonValueKind.Null ? new CentralSelectMessage(CentralScopes.Side, null) : null;
            case CentralScopes.Project:
                return ReadPathField(m, "key") is { } folder ? new CentralSelectMessage(CentralScopes.Project, folder) : null;
            case CentralScopes.Session:
                return m.TryGet("key", out var v) && v.TryGetString(out var id) && (Launch.HandoffArguments.IsSessionId(id) || IsPidKey(id))
                    ? new CentralSelectMessage(CentralScopes.Session, id)
                    : null;
            default:
                return null;
        }
    }

    /// <summary>Kennung der Zeile eines Cockpits ohne Sitzungskennung: <c>pid:</c> (<see cref="CentralSessions.PidKeyPrefix"/>)
    /// und eine Zahl 1–2 147 483 647 aus ASCII-Ziffern ohne führende Null.</summary>
    private static bool IsPidKey(string key)
    {
        if (!key.StartsWith(CentralSessions.PidKeyPrefix, StringComparison.Ordinal)) return false;
        var digits = key.AsSpan(CentralSessions.PidKeyPrefix.Length);
        if (digits.Length is 0 or > 10 || digits[0] == '0') return false;
        foreach (var c in digits)
        {
            if (c is < '0' or > '9') return false;
        }
        return long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) <= int.MaxValue;
    }

    /// <summary><c>central-front</c>: genau eins von <c>sessionId</c> (GUID) und <c>pid</c> (ganze JSON-Zahl ≥ 1); fehlt oder
    /// null gilt als nicht da, ein vorhandenes ungültiges Feld oder beide bzw. keins verwerfen die Nachricht.</summary>
    private static CentralFrontMessage? ReadCentralFront(JsonElement m) =>
        TryReadRowTarget(m, allowNone: false, out var sessionId, out var pid) ? new CentralFrontMessage(sessionId, pid) : null;

    private static CentralPrefsMessage? ReadCentralPrefs(JsonElement m) =>
        TryReadArtifactsSort(m, out var artifactsSort)
        && m.TryGet("listMode", out var mode) && mode.TryGetString(out var listMode)
        && CockpitConfig.CentralListModeValues.Contains(listMode, StringComparer.Ordinal)
        && m.TryGet("period", out var p) && p.TryGetString(out var period)
        && CockpitConfig.CentralPeriodValues.Contains(period, StringComparer.Ordinal)
        && ReadFlag(m, "onlyActive") is { } onlyActive
            ? new CentralPrefsMessage(listMode, period, onlyActive, artifactsSort)
            : null;

    private static bool TryReadArtifactsSort(JsonElement m, out string? sort)
    {
        sort = null;
        if (!m.TryGet("artifactsSort", out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var text) || !CockpitConfig.CentralArtifactsSortValues.Contains(text, StringComparer.Ordinal)) return false;
        sort = text;
        return true;
    }

    // ---- Fenster „Aufgaben“

    private static WebMessage? ParseTask(string type, JsonElement m) => type switch
    {
        "task-run-now" => ReadTaskId(m) is { } runNowId ? new TaskRunNowMessage(runNowId) : null,
        "task-stop" => ReadTaskId(m) is { } stopId && ReadRunId(m) is { } stopRun ? new TaskStopMessage(stopId, stopRun) : null,
        // changedAt wahlweise; vorhanden, aber kein Zeitpunkt → verworfen.
        "task-set-active" => ReadTaskId(m) is { } activeId && ReadFlag(m, "active") is { } active
                             && ReadOptionalTime(m, "changedAt", out var changedAt)
            ? new TaskSetActiveMessage(activeId, active, changedAt)
            : null,
        "task-delete" => ReadTaskId(m) is { } deleteId ? new TaskDeleteMessage(deleteId) : null,
        // Die Aufgabe in der Form von tasks.json; Formfehler je Feld bleiben in der Nachricht (der Host antwortet mit
        // task-save-errors), nur eine Aufgabe, die kein Objekt ist, oder eine fremde Kennung verwerfen sie.
        "task-save" => m.TryGet("task", out var task) && AutoTaskStore.TryReadDraft(task, out var saveId, out var draft, out var errors)
            ? new TaskSaveMessage(saveId, draft, errors)
            : null,
        // Ohne Takt als Objekt verworfen; eine falsche Form im Takt bekommt eine Antwort mit dem Grund.
        "task-preview" => m.TryGet("schedule", out var schedule) && schedule.ValueKind == JsonValueKind.Object
            ? new TaskPreviewRequest(AutoTaskStore.ReadDraftSchedule(schedule, out var scheduleError), scheduleError, ReadPreviewFolder(m))
            : null,
        // runId wahlweise (der Lauf, in dessen Detail der Knopf steht); ungültig → verworfen.
        // approval wahlweise, nur "auto"; mit "auto" darf rules leer sein.
        "task-allow" => ReadTaskId(m) is { } allowId && ReadOptionalRunId(m, out var allowRun) && ReadAllowApproval(m, out var allowApproval)
                        && ReadTaskRules(m, allowEmpty: allowApproval is not null) is { } rules
            ? new TaskAllowMessage(allowId, rules, allowRun, allowApproval)
            : null,
        // action genau activate/revert/dismiss, changedAt wie bei task-set-active.
        "task-review" => ReadTaskId(m) is { } reviewId && ReadReviewAction(m) is { } reviewAction && ReadOptionalTime(m, "changedAt", out var reviewChanged)
                         && ReadOptionalTaskRules(m, "tools", out var reviewTools)
            ? new TaskReviewMessage(reviewId, reviewAction, reviewChanged, reviewTools)
            : null,
        // 0–100 echte Regeln wie bei task-allow mit Modus; Leerraum verwirft die Nachricht.
        "task-rule-check" => ReadTaskRules(m, allowEmpty: true) is { } checkRules ? new TaskRuleCheckMessage(checkRules) : null,
        "task-seen" => ReadTaskId(m) is { } seenId && ReadRunId(m) is { } seenRun ? new TaskSeenMessage(seenId, seenRun) : null,
        "task-detail" => ReadTaskId(m) is { } detailId && ReadRunId(m) is { } detailRun ? new TaskDetailRequest(detailId, detailRun) : null,
        "task-continue" => ReadTaskId(m) is { } continueId && ReadRunId(m) is { } continueRun
            ? new TaskContinueMessage(continueId, continueRun)
            : null,
        // nur die Kennung; weitere Felder (etwa ein Pfad) zählen nicht.
        "task-open-folder" => ReadTaskId(m) is { } folderId ? new TaskOpenFolderMessage(folderId) : null,
        _ => null,
    };

    /// <summary><c>folder</c> von <c>task-preview</c>: echter JSON-Text, der die Pfadregel besteht (normalisiert);
    /// sonst null (ignoriert).</summary>
    private static string? ReadPreviewFolder(JsonElement m) =>
        m.TryGet("folder", out var v) && v.TryGetString(out var raw) ? UrlPolicy.CheckLocalPath(raw) : null;

    /// <summary><c>taskId</c> streng: echter JSON-Text mit genau 8 Hex-Zeichen klein (<see cref="AutoTask.IsValidId"/>; die
    /// Kennung ist der Name des Laufordners); sonst null (die Nachricht wird verworfen).</summary>
    private static string? ReadTaskId(JsonElement m) =>
        m.TryGet("taskId", out var v) && v.TryGetString(out var id) && AutoTask.IsValidId(id) ? id : null;

    /// <summary><c>runId</c> streng: Form eines Laufordners (<see cref="AutoTaskRunFolders.IsRunId"/>); sonst null.</summary>
    private static string? ReadRunId(JsonElement m) =>
        m.TryGet("runId", out var v) && v.TryGetString(out var id) && AutoTaskRunFolders.IsRunId(id) ? id : null;

    /// <summary>Pflicht-Schalter als JSON-Wahrheitswert; sonst null.</summary>
    private static bool? ReadFlag(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.ValueKind == JsonValueKind.True : null;

    /// <summary>Wahlweiser Zeitpunkt: fehlt oder null → true mit null; ein echter
    /// JSON-Text als ISO 8601 mit Offset oder „Z“ (<see cref="AutoTaskStore.TryParseTime"/>) → true mit dem Wert; jede andere
    /// Form → false (die Nachricht wird verworfen, nie still „ohne Wert“).</summary>
    private static bool ReadOptionalTime(JsonElement m, string name, out DateTimeOffset? value)
    {
        value = null;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var text) || !AutoTaskStore.TryParseTime(text, out var time)) return false;
        value = time;
        return true;
    }

    /// <summary>Wahlweise <c>runId</c>: fehlt oder null → true mit null; sonst nur in der
    /// Form eines Laufordners (<see cref="AutoTaskRunFolders.IsRunId"/>), jede andere Form → false (verworfen).</summary>
    private static bool ReadOptionalRunId(JsonElement m, out string? runId)
    {
        runId = null;
        if (!m.TryGet("runId", out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var id) || !AutoTaskRunFolders.IsRunId(id)) return false;
        runId = id;
        return true;
    }

    /// <summary>Wahlweise <c>approval</c> von <c>task-allow</c>: fehlt oder null → true mit null;
    /// genau der Text <c>"auto"</c> (ordinal) → true mit <see cref="ApprovalMode.Auto"/>; jede andere Form → false (verworfen;
    /// nie ein anderer Modus, nie still „ohne Modus“).</summary>
    private static bool ReadAllowApproval(JsonElement m, out ApprovalMode? approval)
    {
        approval = null;
        if (!m.TryGet("approval", out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (!v.TryGetString(out var text) || !string.Equals(text, "auto", StringComparison.Ordinal)) return false;
        approval = ApprovalMode.Auto;
        return true;
    }

    /// <summary><c>action</c> von <c>task-review</c>: echter JSON-Text, genau einer der Namen aus
    /// <see cref="AutoTaskReviewCodes.TryParseAction"/>; sonst null.</summary>
    private static AutoTaskReviewAction? ReadReviewAction(JsonElement m) =>
        m.TryGet("action", out var v) && v.TryGetString(out var name) && AutoTaskReviewCodes.TryParseAction(name, out var action) ? action : null;

    /// <summary><c>rules</c> von <c>task-allow</c> und <c>task-rule-check</c>: JSON-Array aus 1–100 (mit
    /// <c>allowEmpty</c>: 0–100) echten Texten mit je 1–500 Zeichen, nicht nur
    /// Leerraum, ohne Steuerzeichen (wie AutoTaskRequest es verlangt); sonst null. Ob eine Regel als Regel gilt, prüft
    /// AutoTask.Validate beim Ausführer.</summary>
    private static string[]? ReadTaskRules(JsonElement m, bool allowEmpty = false) => ReadTaskRules(m, "rules", allowEmpty);

    /// <summary>Optionaler Regelschlüssel: fehlt oder null →
    /// true mit null; sonst wie <see cref="ReadTaskRules(JsonElement, string, bool)"/> mit 0–100 Regeln, ungültig → false.</summary>
    private static bool ReadOptionalTaskRules(JsonElement m, string key, out IReadOnlyList<string>? rules)
    {
        rules = null;
        if (!m.TryGet(key, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        rules = ReadTaskRules(m, key, allowEmpty: true);
        return rules is not null;
    }

    private static string[]? ReadTaskRules(JsonElement m, string key, bool allowEmpty)
    {
        if (!m.TryGet(key, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var count = v.GetArrayLength();
        if (count > AutoTaskStore.DraftMaxRules || (count == 0 && !allowEmpty)) return null;
        var rules = new string[count];
        var i = 0;
        foreach (var e in v.EnumerateArray())
        {
            if (!e.TryGetString(out var rule) || string.IsNullOrWhiteSpace(rule) || AutoTaskStore.IsDraftRuleTooLong(rule)
                || rule.Any(char.IsControl))
                return null;
            rules[i++] = rule;
        }
        return rules;
    }

    // ---- Agenten-Archiv

    internal const int MaxArchiveKeys = 200;
    internal const int MaxArchiveCursorChars = 65_536;
    internal const int MaxArchiveProjectChars = 255;

    private static WebMessage? ParseArchive(string type, JsonElement m) => type switch
    {
        "archive-open" => new ArchiveOpenMessage(),
        "archive-ready" => new ArchiveReadyMessage(),
        "archive-search" => ReadArchiveQuery(m) is { } q && ReadArchiveFilter(m, out var f)
            && TryReadOptionalBool(m, "standard", out var standard)
            ? new ArchiveSearchRequest(q, f.Project, f.From, f.To, f.Cursor, standard)
            : null,
        "archive-sessions" => ReadArchiveFilter(m, out var g) ? new ArchiveSessionsRequest(g.Project, g.From, g.To, g.Cursor) : null,
        "archive-agent" => ReadArchiveKey(m, "key") is { } agentKey && TryReadOptionalQuery(m, out var agentQuery)
            ? new ArchiveAgentRequest(agentKey, agentQuery)
            : null,
        "archive-counts" => ReadArchiveKeys(m) is { } keys && ReadArchiveQuery(m) is { } countQuery
            ? new ArchiveCountsRequest(keys, countQuery)
            : null,
        "archive-raw" => ReadArchiveKey(m, "key") is { } rawKey && ReadIndex(m, "item") is { } item
            ? new ArchiveRawRequest(rawKey, item)
            : null,
        "archive-pack-preview" => ReadRequiredRange(m) is { } previewRange ? new ArchivePackPreviewRequest(previewRange.From, previewRange.To) : null,
        "archive-pack" => ReadRequiredRange(m) is { } packRange ? new ArchivePackRequest(packRange.From, packRange.To) : null,
        "archive-pack-cancel" => new ArchivePackCancelMessage(),
        "archive-packed-list" => new ArchivePackedListRequest(),
        "archive-open-packed" => TryReadOptionalPath(m, "path", out var packedPath) ? new ArchiveOpenPackedMessage(packedPath) : null,
        "archive-close-packed" => new ArchiveClosePackedMessage(),
        "archive-locations" => new ArchiveLocationsRequest(),
        "archive-choose-folder" => ReadChooseFolder(m),
        "archive-remove-project" => ReadPath(m) is { } removePath ? new ArchiveRemoveProjectMessage(removePath) : null,
        "archive-move" => ReadPathField(m, "from") is { } moveFrom && ReadPathField(m, "to") is { } moveTo
            ? new ArchiveMoveMessage(moveFrom, moveTo)
            : null,
        "archive-rebuild" => new ArchiveRebuildMessage(),
        "archive-folder-answer" => ReadCount(m, "id") is { } answerId
                                   && ReadChoiceOf(m, "choice", ArchiveFolderAnswerMessage.Move, ArchiveFolderAnswerMessage.Keep,
                                       ArchiveFolderAnswerMessage.Cancel) is { } answerChoice
            ? new ArchiveFolderAnswerMessage(answerId, answerChoice)
            : null,
        _ => null,
    };

    /// <summary>Schlüssel eines Agenten im Archiv: 1–200 Zeichen <c>A–Z a–z 0–9 _ . : # / -</c>
    /// (<c>‹sitzung›/‹agent›[#‹JJJJMMTT-hhmmss›]</c>); ob es ihn gibt, entscheidet der Host.</summary>
    public static bool IsValidArchiveKey(string? value) => value is { Length: > 0 and <= MaxAgentIdChars } && ArchiveKeyPattern().IsMatch(value);

    // Name von Claudes Projektordner; "." und ".." nie (keine Pfadsprünge).
    private static bool IsValidArchiveProject(string value) =>
        value.Length is > 0 and <= MaxArchiveProjectChars && value is not ("." or "..") && ArchiveProjectPattern().IsMatch(value);

    // Such- und Sitzungs-Cursor: nur sichtbares ASCII (U+0021 bis U+007E).
    private static bool IsValidArchiveCursor(string value)
    {
        if (value.Length is 0 or > MaxArchiveCursorChars) return false;
        foreach (var c in value)
        {
            if (c < '!' || c > '~') return false;
        }
        return true;
    }

    private static string? ReadArchiveKey(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.TryGetString(out var key) && IsValidArchiveKey(key) ? key : null;

    /// <summary><c>keys</c>: JSON-Array aus 1–200 gültigen Schlüsseln; sonst null.</summary>
    private static IReadOnlyList<string>? ReadArchiveKeys(JsonElement m)
    {
        if (!m.TryGet("keys", out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var keys = new List<string>();
        foreach (var e in v.EnumerateArray())
        {
            if (keys.Count >= MaxArchiveKeys || !e.TryGetString(out var key) || !IsValidArchiveKey(key)) return null;
            keys.Add(key);
        }
        return keys.Count > 0 ? keys : null;
    }

    /// <summary>Pflicht-<c>query</c> der Archiv-Nachrichten: 1–200 Zeichen (Länge 1–2 bleibt gültig, den Hinweis „mindestens
    /// 3 Zeichen“ gibt der Host).</summary>
    private static string? ReadArchiveQuery(JsonElement m) => ReadQuery(m) is { Length: > 0 } q ? q : null;

    /// <summary>Optionale <c>query</c>: fehlt oder <c>null</c> → true mit null; sonst muss sie 1–200 Zeichen haben.</summary>
    private static bool TryReadOptionalQuery(JsonElement m, out string? query)
    {
        query = null;
        if (!m.TryGet("query", out var v) || v.ValueKind == JsonValueKind.Null) return true;
        query = ReadArchiveQuery(m);
        return query is not null;
    }

    /// <summary>Nicht negative ganze JSON-Zahl (anders als <see cref="ReadCount"/> ab 0).</summary>
    private static int? ReadIndex(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= 0 ? n : null;

    /// <summary>Optionaler Tag <c>yyyy-MM-dd</c>: fehlt oder <c>null</c> → true mit null; sonst muss es ein echter Tag sein.</summary>
    private static bool TryReadOptionalDate(JsonElement m, string name, out DateOnly? value)
    {
        value = null;
        if (!TryReadOptional(m, name, static _ => true, out var text)) return false;
        if (text is null) return true;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d))
            return false;
        value = d;
        return true;
    }

    private static bool ReadArchiveFilter(JsonElement m, out (string? Project, DateOnly? From, DateOnly? To, string? Cursor) filter)
    {
        filter = default;
        if (!TryReadOptional(m, "project", IsValidArchiveProject, out var project)
            || !TryReadOptionalDate(m, "from", out var from) || !TryReadOptionalDate(m, "to", out var to)
            || !TryReadOptional(m, "cursor", IsValidArchiveCursor, out var cursor)
            || (from is { } f && to is { } t && f > t))
            return false;
        filter = (project, from, to, cursor);
        return true;
    }

    private static (DateOnly From, DateOnly To)? ReadRequiredRange(JsonElement m) =>
        TryReadOptionalDate(m, "from", out var from) && TryReadOptionalDate(m, "to", out var to)
            && from is { } f && to is { } t && f <= t
            ? (f, t)
            : null;

    /// <summary>Pfadfeld mit beliebigem Namen, Regel wie <see cref="ReadPath"/>.</summary>
    private static string? ReadPathField(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.TryGetString(out var path)
            && path.Length is > 0 and <= MaxPathChars && !path.Contains('\0')
            ? path
            : null;

    /// <summary>Optionaler Pfad: fehlt oder <c>null</c> → true mit null; sonst muss er der Pfadregel des Lesers genügen.</summary>
    private static bool TryReadOptionalPath(JsonElement m, string name, out string? value)
    {
        value = null;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        value = ReadPathField(m, name);
        return value is not null;
    }

    /// <summary>Optionaler Schalter: fehlt oder <c>null</c> → true mit false; <c>true</c>/<c>false</c> → true mit dem Wert; jede
    /// andere Form → false (Nachricht verwerfen).</summary>
    private static bool TryReadOptionalBool(JsonElement m, string name, out bool value)
    {
        value = false;
        if (!m.TryGet(name, out var v) || v.ValueKind == JsonValueKind.Null) return true;
        if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = v.ValueKind == JsonValueKind.True;
        return true;
    }

    /// <summary><c>archive-choose-folder</c>; ein Feld <c>move</c> wird in jeder Form überlesen.</summary>
    private static ArchiveChooseFolderMessage? ReadChooseFolder(JsonElement m)
    {
        if (!m.TryGet("target", out var v) || !v.TryGetString(out var target)) return null;
        if (target is not ("default" or "project-new" or "project")) return null;
        if (!TryReadOptionalPath(m, "project", out var project)) return null;
        return (target == "project") == (project is not null) ? new ArchiveChooseFolderMessage(target, project) : null;
    }

    [GeneratedRegex(@"^[0-9A-Za-z_.:#/-]{1,200}\z")]
    private static partial Regex ArchiveKeyPattern();

    [GeneratedRegex(@"^[0-9A-Za-z_.-]{1,255}\z")]
    private static partial Regex ArchiveProjectPattern();

    // \z statt $: $ ließe ein abschließendes „\n“ zu.
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,40}\z")]
    private static partial Regex TermPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_:-]{1,80}\z")]
    private static partial Regex RunKeyPattern();

    // Preset-Kennungen und „other“; "" = abgebrochen.
    [GeneratedRegex(@"^[a-z0-9-]{0,40}\z")]
    private static partial Regex ChoicePattern();
}

/// <summary>Ein Editor im Dialog „Öffnen mit …“: Kennung (Preset-Id) und
/// Anzeigename, nie ein Pfad. Keine <see cref="WebMessage"/>.</summary>
public sealed record EditorOption(string Id, string Name);

/// <summary>Aktionsknopf einer Hinweisleiste: <paramref name="Id"/> eine
/// Kennung aus <see cref="BannerActions"/>, <paramref name="Label"/> die Beschriftung, <paramref name="Data"/> eine Kennung
/// des Hosts in der Form, die <c>banner-action</c> annimmt (1–40 Zeichen <c>A–Z a–z 0–9 _ -</c>). Keine
/// <see cref="WebMessage"/>.</summary>
public sealed record BannerAction(string Id, string Label, string Data);

/// <summary>Nachrichten Host → JS.</summary>
public static partial class HostMessages
{
    public static string Output(string term, string data) => Serialize(new { type = "output", term, data });
    /// <summary>Ende von Claude. <paramref name="hint"/>: nur gesetzt, wenn die Regel „Kein Gespräch zum
    /// Fortsetzen“ greift (<c>no-conversation</c>, <see cref="ClaudeCockpit.Core.StartPage.ContinueHint"/>); sonst fehlt das Feld.</summary>
    public static string Exit(string term, int code, string? hint = null) => hint is null
        ? Serialize(new { type = "exit", term, code })
        : Serialize(new { type = "exit", term, code, hint });

    public static string Paste(string term, string? text, bool hasImage) => Serialize(new { type = "paste", term, text, hasImage });

    /// <summary>
    /// Strg-Tabelle des aktiven Tastaturlayouts: Schlüssel = Vk (dezimal), Wert = Uc.
    /// Gilt für das ganze Fenster, deshalb ohne <c>term</c>; Einträge mit Wert 0 entfallen.
    /// </summary>
    public static string Keymap(string layout, IReadOnlyDictionary<int, int> ctrl, IReadOnlyDictionary<int, int> ctrlShift) =>
        Serialize(new { type = "keymap", layout, ctrl = NonZero(ctrl), ctrlShift = NonZero(ctrlShift) });

    /// <summary><c>update</c>: Stand der Update-Funktion für die Seite, die 20 Felder von
    /// <see cref="UpdateView"/> in camelCase; nie eine Adresse oder ein Pfad.</summary>
    public static string Update(UpdateView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Serialize(new
        {
            type = "update",
            enabled = view.Enabled,
            disabled = view.Disabled,
            installed = view.Installed,
            phase = view.Phase,
            version = view.Version,
            excerpt = view.Excerpt,
            hasReleasePage = view.HasReleasePage,
            reason = view.Reason,
            lastCheckAt = view.LastCheckAt,
            lastCheckOutcome = view.LastCheckOutcome,
            lastCheckHttpStatus = view.LastCheckHttpStatus,
            checking = view.Checking,
            autoCheck = view.AutoCheck,
            canCheckNow = view.CanCheckNow,
            windows = view.Windows.Select(w => new { kind = w.Kind, name = w.Name, state = w.State, newSession = w.NewSession, noStartArgs = w.NoStartArgs, attached = w.Attached }),
            backgroundSessions = view.BackgroundSessions,
            taskRuns = view.TaskRuns,
            lastInstallReason = view.LastInstallReason,
            lastInstallVersion = view.LastInstallVersion,
            lastInstallDetail = view.LastInstallDetail,
        });
    }

    /// <summary><c>update-show-dialog</c>: die Hauptseite öffnet den Dialog der Update-Funktion (Klick auf den Toast).</summary>
    public static string UpdateShowDialog() => Serialize(new { type = "update-show-dialog" });

    public static string Agents(TrackerSnapshot snapshot) => Serialize(new { type = "agents", snapshot });
    public static string Detail(AgentDetail? detail, string id) => Serialize(new { type = "agent-detail", id, detail });
    public static string Session(object info) => Serialize(new { type = "session", info });
    public static string Config(CockpitConfig config) => Serialize(new
    {
        type = "config",
        terminal = config.ToTerminalView(),
        sidebar = config.ToSidebarView(),
        agents = config.ToAgentsView(),
        agentWindow = config.ToAgentWindowView(),
        voice = config.ToVoiceView(),
        central = config.ToCentralView(),
        guide = config.ToGuideView(),
    });
    /// <summary><c>scope</c> eines Hinweises, der zur laufenden Claude-Sitzung gehört: Die Seite entfernt ihn bei „Neu starten“.</summary>
    public const string SessionScope = "session";

    /// <summary><c>scope</c> der Leiste „Claude wartet auf ‹n› Agenten“:
    /// höchstens eine; der Host entfernt sie mit <see cref="BannerClear"/>, die Seite auch bei „Neu starten“.</summary>
    public const string AgentsWaitScope = "agents-wait";

    /// <summary><c>scope</c> der Leiste „Claude ist fertig“: Der Host entfernt sie mit <see cref="BannerClear"/>, sobald die Hauptsitzung wieder arbeitet
    /// oder die Leiste „wartet“ kommt; die Seite zählt ihn zu den Hinweisen der Sitzung.</summary>
    public const string DoneScope = "done";

    /// <summary><c>scope</c> eines Hinweises der Zentrale, der eine Handlung des Rahmens beantwortet: jeder Hinweis aus einem Ablauf des Rahmens (<c>central-front</c>, <c>central-side-toggle</c>,
    /// <c>central-side-front</c>, <c>central-side-end</c>, <c>central-side-with</c>, <c>central-release</c>,
    /// <c>central-reframe</c>, CentralFrameMe) und aus einem Start im Rahmen samt <c>CentralFrameStartOutside</c>. Die Seite
    /// beendet daran das Warten auf die Antwort ihrer Handlung (statt am Textanfang). Folgen und Abgleich ohne Handlung und alle
    /// übrigen Hinweise der Zentrale tragen keinen <c>scope</c>.</summary>
    public const string FrameScope = "frame";

    /// <summary><c>scope</c> des Hinweises <see cref="HostTexts.ArtifactCentralWait"/> der Hauptseite (Mehrfachklick, 2026-12-01):
    /// Ein Sprung in die Zentrale wartet auf das Loslassen von Strg; der Host entfernt ihn mit <see cref="BannerClear"/>, sobald
    /// der Sprung endet.</summary>
    public const string ArtifactCentralWaitScope = "artifact-central-wait";

    /// <summary><c>banner-clear { scope }</c>: Die Seite entfernt alle Hinweise mit diesem <c>scope</c>.</summary>
public static string BannerClear(string scope) => Serialize(new { type = "banner-clear", scope });

    /// <summary>Antwort auf <c>guide-request</c>: <c>error</c> (Datei nicht lesbar oder gesperrt), <c>install</c>
    /// (<c>new</c> oder <c>existing</c>, sonst null), <c>seen</c> (<c>{ kennung: { v, at } }</c>), <c>offer</c> (<c>starts</c>, <c>accepted</c>)
    /// und <c>granted</c> (die Seite darf ihre Folge zeigen). Ohne Zustand: <c>error</c> true, leeres <c>seen</c>, nie eine Freigabe.</summary>
    public static string GuideState(GuideState? state, bool granted)
    {
        if (state is null)
            return Serialize(new { type = "guide-state", error = true, install = (string?)null, seen = new Dictionary<string, object>(), offer = new { starts = 0, accepted = false }, granted = false });
        var seen = new Dictionary<string, object>(state.Seen.Count, StringComparer.Ordinal);
        foreach (var (id, entry) in state.Seen) seen[id] = new { v = entry.V, at = entry.At };
        return Serialize(new
        {
            type = "guide-state",
            error = false,
            install = state.Install == GuideInstall.Existing ? "existing" : "new",
            seen,
            offer = new { starts = state.OfferStarts, accepted = state.OfferAccepted },
            granted,
        });
    }
    public static string Banner(string level, string text, string? scope = null, string? showArtifact = null,
                                IReadOnlyList<BannerAction>? actions = null)
    {
        if (actions is { Count: > 0 })
        {
            var buttons = actions.Select(a => new { id = a.Id, label = a.Label, data = a.Data }).ToArray();
            return (scope, showArtifact) switch
            {
                (null, null) => Serialize(new { type = "banner", level, text, actions = buttons }),
                (_, null) => Serialize(new { type = "banner", level, text, scope, actions = buttons }),
                (null, _) => Serialize(new { type = "banner", level, text, showArtifact, actions = buttons }),
                _ => Serialize(new { type = "banner", level, text, scope, showArtifact, actions = buttons }),
            };
        }
        return (scope, showArtifact) switch
        {
            (null, null) => Serialize(new { type = "banner", level, text }),
            (_, null) => Serialize(new { type = "banner", level, text, scope }),
            (null, _) => Serialize(new { type = "banner", level, text, showArtifact }),
            _ => Serialize(new { type = "banner", level, text, scope, showArtifact }),
        };
    }

    /// <summary>Stand der Anzeige claude.ai an die Hauptseite und das Fenster der abgedockten Anzeige:
    /// <c>{ type: "artifact-view", phase, key, title, detached, reason }</c>, jedes Feld geschrieben (fehlend als null);
    /// <c>phase</c> klein (<c>closed</c>, <c>consent</c>, <c>loading</c>, <c>shown</c>, <c>failed</c>, <c>blocked</c>).
    /// Nie die Adresse der Anzeige als eigenes Feld (<see cref="ArtifactViewStatus"/> hat keins); <c>key</c> ist der
    /// Schlüssel des Trackers (kann Linkform haben) oder <c>link:‹Hex›</c>.</summary>
    public static string ArtifactView(ArtifactViewStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return Serialize(new
        {
            type = "artifact-view",
            phase = status.Phase switch
            {
                ArtifactViewPhase.Consent => "consent",
                ArtifactViewPhase.Loading => "loading",
                ArtifactViewPhase.Shown => "shown",
                ArtifactViewPhase.Failed => "failed",
                ArtifactViewPhase.Blocked => "blocked",
                _ => "closed",
            },
            key = status.Key,
            title = status.Title,
            detached = status.Detached,
            reason = status.Reason,
        });
    }

    /// <summary>Reiter der Anzeige in der Zentrale an die Kopfseite:
    /// <c>{ type: "artifact-tabs", front, tabs: [{ key, title, phase, reason }] }</c>; <c>phase</c> klein mit Bindestrich
    /// (<c>not-loaded</c>, <c>consent</c>, <c>loading</c>, <c>shown</c>, <c>failed</c>, <c>blocked</c>). Nie die Adresse eines
    /// Reiters, auch nicht als <c>null</c>.</summary>
    public static string ArtifactTabs(ArtifactTabsView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return Serialize(new
        {
            type = "artifact-tabs",
            front = view.Front,
            tabs = view.Tabs.Select(t => new
            {
                key = t.Key,
                title = t.Title,
                phase = t.Phase switch
                {
                    ArtifactTabPhase.Consent => "consent",
                    ArtifactTabPhase.Loading => "loading",
                    ArtifactTabPhase.Shown => "shown",
                    ArtifactTabPhase.Failed => "failed",
                    ArtifactTabPhase.Blocked => "blocked",
                    _ => "not-loaded",
                },
                reason = t.Reason,
            }).ToList(),
        });
    }

    /// <summary>Zahl der gemerkten Reiter an die Zentrale: <c>{ type: "central-artifact-tabs", count }</c>.</summary>
    public static string CentralArtifactTabs(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return Serialize(new { type = "central-artifact-tabs", count });
    }

    /// <summary>Liste der Aufgabenläufe an die Zentrale: <c>{ type: "central-task-runs", runs: [{ sessionId,
    /// taskId, runId, name, folder, started, ended, state, costUsd, seen }], error }</c>; Zeiten UTC mit „Z“, <c>state</c> wie in
    /// <c>run.json</c>, <c>error</c> null oder <c>"unreadable"</c> (die Liste war nicht lesbar, <c>runs</c> sind dann die zuletzt
    /// gelesenen).</summary>
    public static string CentralTaskRuns(IReadOnlyList<AutoTaskSessionEntry> runs, bool unreadable)
    {
        ArgumentNullException.ThrowIfNull(runs);
        static string Utc(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture);
        return Serialize(new
        {
            type = "central-task-runs",
            runs = runs.Select(r => new
            {
                sessionId = r.SessionId,
                taskId = r.TaskId,
                runId = r.RunId,
                name = r.Name,
                folder = r.Folder,
                started = Utc(r.Started),
                ended = r.Ended is { } e ? Utc(e) : null,
                state = AutoTaskRunRecord.StateName(r.State),
                costUsd = r.CostUsd,
                seen = r.Seen,
            }).ToList(),
            error = unreadable ? "unreadable" : null,
        });
    }

    /// <summary>Fokus in die Seite nach F6 bzw. Umschalt+F6 in der Anzeige: <c>{ type: "artifact-view-focus", target }</c>,
    /// <paramref name="target"/> genau <see cref="ArtifactViewFocusTargets.Head"/>, <see cref="ArtifactViewFocusTargets.Back"/> oder
    /// seit 2026-12-01 <see cref="ArtifactViewFocusTargets.Reveal"/> (ein Klick auf das schon offene Artefakt, ohne Fokuswechsel; nur
    /// an die Hauptseite); sonst <see cref="ArgumentOutOfRangeException"/>, ein Programmierfehler.</summary>
    public static string ArtifactViewFocus(string target) => target switch
    {
        ArtifactViewFocusTargets.Head or ArtifactViewFocusTargets.Back or ArtifactViewFocusTargets.Reveal =>
            Serialize(new { type = "artifact-view-focus", target }),
        _ => throw new ArgumentOutOfRangeException(nameof(target), "Erlaubt sind nur „head“, „back“ und „reveal“."),
    };
    public static string Focus() => Serialize(new { type = "focus" });

    /// <summary>Wartende Agenten und Hauptsitzung: <c>waiting</c>, <c>items</c> nach <c>since</c>.</summary>
    public static string Attention(AttentionSnapshot attention) =>
        Serialize(new { type = "attention", waiting = attention.Waiting, items = attention.Items });

    /// <summary>Statusleiste und Sperre des Schalters; Felder in Vertragsreihenfolge.</summary>
    public static string SessionState(SessionStateDto state) => Serialize(new
    {
        type = "session-state",
        model = state.Model,
        modelId = state.ModelId,
        effort = state.Effort,
        ultracode = state.Ultracode,   // null = unbekannt
        permissionMode = state.PermissionMode,
        ready = state.Ready,
        notReady = state.NotReady,
        hooks = state.Hooks,
        turns = state.Turns,
    });

    // ---- Felder in der Reihenfolge der Tabelle; jedes Feld wird
    //      geschrieben, ein fehlendes als null (anders als banner).

    /// <summary>Workfiles der Sitzung; gepusht wie <c>agents</c>.</summary>
    public static string Files(WorkFileSnapshot snapshot) => Serialize(new { type = "files", snapshot });

    /// <summary>Artefakte der Sitzung; gepusht wie <c>files</c> (Version, höchstens 4/s, Handschlag), nur an die Hauptseite.</summary>
    public static string Artifacts(ArtifactSnapshot snapshot) => Serialize(new { type = "artifacts", snapshot });


    /// <summary>Gruppe „Ganzes Projekt“: <c>{ type: "artifacts-project", entries,
    /// reading, progress }</c> – <c>entries</c> die Einträge des Verzeichnisses für dieses Projekt, <c>reading</c> = das Cockpit liest gerade Claudes Protokolle, <c>progress</c> der Anteil 0–100 nur beim
    /// Lesen (sonst null). Nur an die Hauptseite (ArtifactCatalogService der App; Reihenfolge: ArtifactsProjectFeed).</summary>
    public static string ArtifactsProject(IReadOnlyList<CatalogArtifact>? entries, bool reading, int? progress)
    {
        return Serialize(new
        {
            type = "artifacts-project",
            entries = entries?.Select(ForProjectPage),
            reading,
            progress = reading && progress is { } p ? Math.Clamp(p, 0, 100) : (int?)null,
        });
    }

    private static CatalogArtifact ForProjectPage(CatalogArtifact e) => e with
    {
        Title = ClipTitle(e.Title),
        TypeTitle = ClipTitle(e.TypeTitle),
        SessionTitle = ClipTitle(e.SessionTitle),
    };

    // Kürzere Titel bleiben wörtlich; längere geglättet und mit „…“ auf 200 Zeichen (TextUtil.Clip).
    private static string? ClipTitle(string? title) =>
        title is null || title.Length <= Central.CentralArtifacts.TitleChars ? title : TextUtil.Clip(title, Central.CentralArtifacts.TitleChars);

    /// <summary>Antwort auf <c>file-changes</c>: die Patches einer Datei, neueste zuerst. <c>path</c> ist immer der
    /// angefragte Pfad; ohne Änderungen (<paramref name="changes"/> null: unbekannt oder gesperrt) <c>changes</c> leer
    /// und <c>truncated</c> false.</summary>
    public static string FileChanges(string path, FileChanges? changes) => Serialize(new
    {
        type = "file-changes",
        path,
        changes = changes?.Changes ?? [],
        truncated = changes?.Truncated ?? false,
    });

    /// <summary>Git-Anzeige (4.6), bei Änderung und im Handschlag.</summary>
    public static string Git(GitSnapshot snapshot) => Serialize(new { type = "git", snapshot });

    /// <summary>Antwort auf <c>git-diff</c>: <c>lines</c> leer, wenn es keinen Diff gibt; <c>added</c>/<c>removed</c> zählen
    /// über den ganzen Diff, auch wenn <c>lines</c> gekürzt ist (0 ohne Diff und bei Fehler); <c>error</c> ein deutscher
    /// Satz oder null.</summary>
    public static string GitDiff(string path, GitDiffResult? diff, string? error) =>
        Serialize(new { type = "git-diff", path, lines = diff?.Lines ?? [], added = diff?.Added ?? 0, removed = diff?.Removed ?? 0, error });

    /// <summary>Inhalt eines Vorschau-Reiters, als Antwort und bei jeder Änderung der Datei. <c>state</c> „ok“,
    /// „missing“, „denied“ oder „error“; ohne <paramref name="content"/> <c>text</c> null, <c>binary</c> und
    /// <c>truncated</c> false, <c>totalBytes</c> 0, <c>firstLine</c> 1, <c>encoding</c> null.</summary>
    public static string Preview(string tab, string path, string? relPath, string state, PreviewText? content, string? reason) =>
        Serialize(new
        {
            type = "preview",
            tab,
            path,
            relPath,
            state,
            text = content?.Text,
            binary = content?.Binary ?? false,
            truncated = content?.Truncated ?? false,
            totalBytes = content?.TotalBytes ?? 0L,
            firstLine = content?.FirstLine ?? 1,
            encoding = content?.Encoding,
            reason,
        });

    /// <summary>Teilergebnis der Ordnersuche, flach aus <see cref="SearchBatch"/>.</summary>
    public static string SearchResults(SearchBatch batch) => Serialize(new
    {
        type = "search-results",
        id = batch.Id,
        names = batch.Names,
        content = batch.Content,
        done = batch.Done,
        truncated = batch.Truncated,
        scanned = batch.Scanned,
        error = batch.Error,
    });

    /// <summary>Nur die Zentrale: Die Suche <paramref name="id"/> ruht (<paramref name="paused"/>
    /// true: die Zentrale ist nicht aktiv, Bereich nicht gezeigt oder minimiert) bzw. läuft wieder (false: gleich danach kommen
    /// die Teilergebnisse derselben Anfrage neu). Form eines leeren Batches (die Seite führt ihn ohne Änderung zusammen), dazu
    /// <c>paused</c>; die Batches der Suche selbst tragen das Feld nicht.</summary>
    public static string SearchPaused(int id, bool paused) => Serialize(new
    {
        type = "search-results",
        id,
        names = Array.Empty<SearchFileHit>(),
        content = Array.Empty<SearchFileHit>(),
        done = false,
        truncated = false,
        scanned = 0,
        error = (string?)null,
        paused,
    });

    /// <summary>Nur die Zentrale: Stand der Dienste des Bereichs „Dateien“ –
    /// <see cref="CentralFilesStates.Ready"/> nach jedem gelungenen Anlegen, <see cref="CentralFilesStates.Lost"/> nach dem
    /// Vergessen von Suche bzw. Vorschau, weil der Ordner der Auswahl unbekannt wurde.</summary>
    public static string CentralFiles(string state) => Serialize(new { type = "central-files", state });

    /// <summary>Dialog „Öffnen mit …“ in der Seite: nur Kennung und Name je Editor, nie Pfade; die Wahl kommt als
    /// <c>editor-chosen</c> mit derselben <c>request</c> zurück.</summary>
    public static string EditorChoice(int request, IReadOnlyList<EditorOption> editors) =>
        Serialize(new { type = "editor-choice", request, editors });

    /// <summary>Antwort auf <c>link-check</c>: je Eintrag der angefragte Text unverändert und
    /// die Art (<c>markdown</c>, <c>file</c>, <c>folder</c>) oder null (nicht vorhanden, nicht zulässig oder nicht geprüft).</summary>
    public static string LinkCheckResult(int id, IReadOnlyList<LinkCheckItem> items) =>
        Serialize(new { type = "link-check-result", id, items = items.Select(i => new { text = i.Text, kind = i.Kind }).ToArray() });

    /// <summary>Datei in der Vorschau des Hauptfensters zeigen.</summary>
    public static string PreviewShow(string path, int? line, string? query, string? anchor = null) =>
        Serialize(new { type = "preview-show", path, line, query, anchor });

    // ---- Vorschau-Reiter abdocken; jedes Feld wird geschrieben, ein fehlendes als null

    /// <summary>An die Hauptseite: die abgedockten Reiter in der Reihenfolge des Abdockens (Handschlag und nach jeder
    /// Änderung); nur Kennung und Pfad.</summary>
    public static string PreviewWindows(IReadOnlyList<PreviewWindowEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Serialize(new { type = "preview-windows", tabs = entries.Select(e => new { tab = e.Tab, path = e.Path }).ToList() });
    }

    /// <summary>An die Vorschauseite (Handschlag): Reiter, Datei, Art und Ansicht vom Abdocken.</summary>
    public static string PreviewInit(PreviewWindowEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Serialize(new { type = "preview-init", tab = entry.Tab, path = entry.Path, kind = entry.Kind, state = entry.State });
    }

    /// <summary>An die Hauptseite: der Reiter ist wieder angedockt (Kennung, Datei, Art, Ansicht).</summary>
    public static string PreviewDocked(PreviewWindowEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Serialize(new { type = "preview-docked", tab = entry.Tab, path = entry.Path, kind = entry.Kind, state = entry.State });
    }

    /// <summary>An die Vorschauseite: Ansicht, Zeile, Suche, Sprungmarke oder Quelle zeigen (Weg über
    /// <c>preview-reveal</c> der Hauptseite).</summary>
    public static string PreviewReveal(PreviewRevealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Serialize(new
        {
            type = "preview-reveal",
            tab = request.Tab,
            view = request.View,
            line = request.Line,
            query = request.Query,
            anchor = request.Anchor,
            diffSource = request.DiffSource,
        });
    }

    /// <summary>Bild einer Markdown-Vorschau: <c>state</c> „ok“, „denied“, „missing“, „unsupported“ oder
    /// „too-large“; <c>data</c> Base64 nur bei „ok“, daraus macht die Seite eine Blob-URL.</summary>
    public static string PreviewImage(string tab, string id, string state, string? mime, string? data) =>
        Serialize(new { type = "preview-image", tab, id, state, mime, data });

    // ---- flach, nicht unter `snapshot` wie agents und files; die Typen der Felder stehen in Messages/MessageSnapshots.cs und
    //      Teams/TeamSnapshots.cs.

    public static string Messages(MessageTimelineDto timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        return Serialize(new { type = "messages", items = timeline.Items, dropped = timeline.Dropped, version = timeline.Version });
    }

    public static string Team(TeamSnapshotDto snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Serialize(new { type = "team", teams = snapshot.Teams, sessionTasks = snapshot.SessionTasks, version = snapshot.Version });
    }

    // ---- Agentenfenster

    /// <summary>An die Hauptseite: Ist das Agentenfenster offen? „offen“ erst nach dessen <c>agents-ready</c>, „zu“
    /// beim Schließen (auch nach einem Fehler); die Hauptseite schaltet damit Seitenleiste und Statusleiste um.</summary>
    public static string AgentWindowState(bool open) => Serialize(new { type = "agent-window", open });

    // ---- Agenten-Archiv

    public static string ArchiveWindowState(bool open) => Serialize(new { type = "archive-window", open });

    /// <summary>An die Archivseite: Stand des Archivdienstes (<see cref="Archive.ArchiveStatus"/>) für
    /// Fußzeile, Fortschritt und Hinweise; <c>space</c> als <c>ok|low|paused</c>, fehlende Werte als null. Seit Archiv-Standardort
    /// ohne <c>needsFolder</c>, dafür <c>room</c> = <c>{ drive, freeBytes, neededBytes }</c> oder null; <see cref="Archive.ArchiveStatus.SetUpFolder"/> geht nie an die Seite.</summary>
    public static string ArchiveState(Archive.ArchiveStatus s) => Serialize(new
    {
        type = "archive-state",
        phase = s.Phase,
        done = s.Done,
        total = s.Total,
        completeness = s.Completeness,
        lastSync = s.LastSync,
        sessions = s.Sessions,
        bytes = s.Bytes,
        packedCount = s.PackedCount,
        packedBytes = s.PackedBytes,
        space = s.Space switch
        {
            Archive.ArchiveSpaceState.Low => "low",
            Archive.ArchiveSpaceState.Paused => "paused",
            _ => "ok",
        },
        freeBytes = s.FreeBytes,
        drive = s.Drive,
        room = s.Room is { } r ? new { drive = r.Drive, freeBytes = r.FreeBytes, neededBytes = r.NeededBytes } : null,
        unreachable = s.Unreachable,
        skippedFiles = s.SkippedFiles,
        invalidSource = s.InvalidSource,
        leftovers = s.Leftovers,
        busy = s.Busy,
    });

    /// <summary>An die Agentenseite: Ziel des Öffnens (<c>agent-window-open</c>) – Lauf und/oder Agent; beide null = kein
    /// Ziel. Jedes Feld wird geschrieben, ein fehlendes als null. <paramref name="focus"/> immer, am Ende: false = Ziel der Automatik bei offenem Fenster – die Seite rollt nur zum Rahmen und lässt
    /// Auswahl, Ansicht und Fokus stehen; true = wie bisher (Knopf, Toast-Klick, neues Fenster). <paramref name="frame"/>: null oder
    /// <c>"background"</c> (Rahmen „Hintergrund“), immer geschrieben, am Ende.</summary>
    public static string AgentWindowTarget(string? runKey, string? agentId, bool focus = true, string? frame = null) =>
        Serialize(new { type = "agent-window-target", runKey, agentId, focus, frame });


    /// <summary>An die Hauptseite: Dialog beim Schließen mit Hintergrund-Sitzungen. <paramref name="sessions"/> je
    /// <c>jobId</c> (Kurzkennung oder null) und <c>state</c> (aus <c>claude agents --json</c> bzw. der eigene); die Antwort
    /// kommt als <c>close-background-chosen</c> mit derselben <c>request</c>. <paramref name="canStop"/> false (Rückfall
    /// über cmd.exe oder keine Kennung): ohne Knopf „Stoppen“.</summary>
    public static string CloseBackground(int request, IReadOnlyList<CloseItem> sessions, bool canStop)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return Serialize(new { type = "close-background", request, sessions, canStop });
    }

    // ---- Verlauf der Sitzung, flach wie messages

    /// <summary>Verlauf der Sitzung: Antwort auf
    /// <c>history-request</c>, danach geschoben bei neuer Version (höchstens 4/s); nur Agentenfenster. <c>items</c>
    /// älteste zuerst, Felder je Eintrag wie <see cref="HistoryItemDto"/>.</summary>
    public static string History(HistoryDto history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return Serialize(new { type = "history", items = history.Items, dropped = history.Dropped, version = history.Version });
    }

    // ---- Balken „Woche“ und „Kontext“

    /// <summary>Werte der Balken (<see cref="UsageState.Snapshot"/>): <c>{ type: "usage", bars }</c> mit den Feldern von
    /// <see cref="UsageBarsDto"/> in camelCase; Zeiten als Text (ISO 8601 wie <c>attention</c>), Fehlendes als null.
    /// Gesendet vom Publisher des Hauptfensters im Handschlag, bei neuer <see cref="UsageState.Version"/> (höchstens 4/s)
    /// und einmal, wenn ein Ratenfenster abläuft.</summary>
    public static string Usage(UsageBarsDto bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        return Serialize(new { type = "usage", bars });
    }

    /// <summary>Bericht des Reiters „Nutzung“: <c>{ type: "usage-report", report,
    /// backfilling }</c>. <c>report</c> hat die Felder von <see cref="ClaudeCockpit.Core.Usage.UsageReport"/> in camelCase; nur <c>kind</c> der Agentenzeilen steht als Text (<c>main</c>, <c>subagent</c>,
    /// <c>teammate</c>, <c>workflow-agent</c>, wie <c>AgentSummary.Kind</c>), nicht als Zahl des enum.
    /// <paramref name="backfilling"/>: Die Sitzung wird noch nachgelesen (die Seite zeigt „wird nachgelesen …“). Gesendet
    /// vom UsageReportService höchstens 1/s und nur bei neuem Stand, solange der Reiter offen ist.</summary>
    public static string UsageReport(UsageReport report, bool backfilling)
    {
        ArgumentNullException.ThrowIfNull(report);
        return Serialize(new
        {
            type = "usage-report",
            report = new
            {
                report.Top,
                agents = report.Agents.Select(a => new { a.Group, kind = ActorKindName(a.Kind), a.Runs, a.Models, a.New, a.Cached, a.Share }),
                instructions = report.Instructions.Select(FileRowView),
                reads = report.Reads.Select(FileRowView),
                report.Context,
                report.CharsPerToken,
                report.Calibrated,
                report.HookFallback,
            },
            backfilling,
        });
    }

    // ---- Reiter „Nutzung“ abdocken und andocken

    /// <summary>An die Hauptseite: Der Reiter „Nutzung“ ist jetzt im Nutzungsfenster. Die Hauptseite schließt ihren Reiter ohne <c>usage-close</c> und gilt als „abgedockt“.
    /// <c>{ type: "usage-docked-out" }</c>.</summary>
    public static string UsageDockedOut() => Serialize(new { type = "usage-docked-out" });

    /// <summary>An die Hauptseite: Das Nutzungsfenster ist ohne Andocken zu (✕, <c>command close</c>, ein
    /// Fehler nach seinem ersten Handschlag); der Reiter ist zu, die Seite setzt ihren Zustand „abgedockt“ zurück. Beim
    /// Beenden des Cockpits nicht gesendet. <c>{ type: "usage-window-closed" }</c>.</summary>
    public static string UsageWindowClosed() => Serialize(new { type = "usage-window-closed" });

    /// <summary>An die Hauptseite: Der Reiter ist wieder angedockt (nach <c>usage-dock</c> oder nach einem Fehler des
    /// Fensters vor seinem ersten Handschlag); die Hauptseite öffnet ihn beim Abschnitt <c>section</c>.
    /// <c>{ type: "usage-docked-in", section }</c>, <c>section</c> genau „top“ oder „context“ (sonst „top“).</summary>
    public static string UsageDockedIn(string? section) => Serialize(new { type = "usage-docked-in", section = UsageSection(section) });

    /// <summary>An die Seite des Nutzungsfensters im Handschlag (Antwort auf <c>usage-ready</c>, nach <c>config</c>):
    /// Abschnitt vom Abdocken. <c>{ type: "usage-init", section }</c>, <c>section</c> wie bei <see cref="UsageDockedIn"/>.</summary>
    public static string UsageInit(string? section) => Serialize(new { type = "usage-init", section = UsageSection(section) });

    // ---- Fenster „Aufgaben“

    /// <summary>An die Hauptseite: Ist das Fenster „Aufgaben“ offen? Muster von <see cref="ArchiveWindowState"/>.</summary>
    public static string TasksWindowState(bool open) => Serialize(new { type = "tasks-window", open });

    /// <summary>An die Hauptseite: Punkt am Knopf „⏱ Aufgaben“ – <paramref name="count"/> = ungesehene Läufe
    /// (AutoTaskNotices.UnseenCount), <paramref name="review"/> = Aufgaben mit „bitte prüfen“; die Seite zeigt den Punkt bei count + review &gt; 0. Negativ je Feld wie 0.</summary>
    public static string TasksDot(int count, int review) =>
        Serialize(new { type = "tasks-dot", count = Math.Max(0, count), review = Math.Max(0, review) });

    /// <summary>Zustand des Fensters (AutoTaskView.State): nie Ergebnistext oder Sitzungskennung.</summary>
    public static string TasksState(AutoTaskStateView state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Serialize(new
        {
            type = "tasks-state",
            runner = state.Runner,
            nextRun = state.NextRun,
            tasks = state.Tasks,
            warnings = state.Warnings,
            cockpitFolder = state.CockpitFolder ?? "",
            suggestions = state.Suggestions ?? AutoTaskSuggestions.Empty,
        });
    }

    /// <summary>Antwort auf <c>task-detail</c> (AutoTaskView.Detail) mit dem ganzen Ergebnis.</summary>
    public static string TaskRunDetail(AutoTaskRunDetailView d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Serialize(new
        {
            type = "task-run-detail",
            taskId = d.TaskId,
            runId = d.RunId,
            state = d.State,
            scheduled = d.Scheduled,
            started = d.Started,
            ended = d.Ended,
            catchUp = d.CatchUp,
            manual = d.Manual,
            summary = d.Summary,
            costUsd = d.CostUsd,
            durationMs = d.DurationMs,
            lastTool = d.LastTool,
            detail = d.Detail,
            resultText = d.ResultText,
            errorText = d.ErrorText,
            denials = d.Denials,
            mcpServers = d.McpServers,
            model = d.Model,
            permissionMode = d.PermissionMode,
            canContinue = d.CanContinue,
            sessionId = d.SessionId,
            claudeError = d.ClaudeError,
            folderHint = d.FolderHint,
            notStarted = d.NotStarted,
        });
    }

    /// <summary>Antwort auf <c>task-review</c>: <c>result</c> ist ein Code aus
    /// <see cref="AutoTaskReviewCodes"/>, <c>action</c> der Name aus <see cref="AutoTaskReviewCodes.ActionName"/> (nie die
    /// Zahl des Enums), <c>fields</c> immer eine Liste (nur bei <c>beforeInvalid</c> nicht leer). Nie Name, Auftrag oder Regeln.</summary>
    public static string TaskReviewResult(string taskId, AutoTaskReviewAction action, string result, IReadOnlyList<string>? fields = null)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(result);
        return Serialize(new { type = "task-review-result", taskId, action = AutoTaskReviewCodes.ActionName(action), result, fields = fields ?? [] });
    }

    /// <summary>Antwort auf <c>task-rule-check</c>: je Regel der Anfrage <c>rule</c>, <c>codes</c>
    /// (<see cref="AutoTaskRuleHints"/>) und <c>broad</c>, in der Reihenfolge der Anfrage; nie ein Satz.</summary>
    public static string TaskRuleHints(IReadOnlyList<AutoTaskRuleHint> hints)
    {
        ArgumentNullException.ThrowIfNull(hints);
        return Serialize(new
        {
            type = "task-rule-hints",
            hints = hints.Select(h => new { rule = h.Rule, codes = h.Codes, broad = h.Broad }).ToList(),
        });
    }

    /// <summary>Gespeichert: die Kennung der (neuen) Aufgabe.</summary>
    public static string TaskSaved(string taskId) => Serialize(new { type = "task-saved", taskId });

    /// <summary>Nicht gespeichert: Fehler je Feld (Schlüssel wie AutoTask.Validate, „_“ = ohne Feld), ordinal geordnet.</summary>
    public static string TaskSaveErrors(IReadOnlyDictionary<string, string> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return Serialize(new { type = "task-save-errors", errors = new SortedDictionary<string, string>(errors.ToDictionary(), StringComparer.Ordinal) });
    }

    /// <summary>Antwort auf <c>task-preview</c> (AutoTaskView.Preview).</summary>
    public static string TaskPreviewResult(AutoTaskPreviewView preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return Serialize(new
        {
            type = "task-preview-result",
            next = preview.Next,
            describe = preview.Describe,
            error = preview.Error,
            inheritedMode = preview.InheritedMode,
        });
    }

    /// <summary>Toast-Klick auf einen Lauf: Die Seite des Fensters wählt den Lauf ‹aufgabe›/‹lauf›; der Host
    /// schickt sie nach dem Handschlag bzw. sofort, wenn das Fenster bereit ist. Nur geprüfte Kennungen
    /// (<see cref="AutoTask.IsValidId"/>, <see cref="AutoTaskRunFolders.IsRunId"/>), sonst <see cref="ArgumentException"/>.</summary>
    public static string TaskSelect(string taskId, string runId)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(runId);
        if (!AutoTask.IsValidId(taskId) || !AutoTaskRunFolders.IsRunId(runId))
            throw new ArgumentException("Kennung von Aufgabe oder Lauf ungültig.");
        return Serialize(new { type = "task-select", taskId, runId });
    }

    /// <summary>Formular vorbefüllt öffnen: immer eine neue
    /// Aufgabe (<c>id</c> null), Felder wie in <c>tasks-state</c>. <paramref name="note"/>: Hinweis, den das
    /// Formular unter seinem festen Satz zeigt (AutoTaskDrafts.TooFrequent); null oder leer = Feld fehlt.</summary>
    public static string TaskPrefill(AutoTask draft, string? note = null) => string.IsNullOrEmpty(note)
        ? Serialize(new { type = "task-prefill", task = AutoTaskView.Definition(draft, withId: false) })
        : Serialize(new { type = "task-prefill", task = AutoTaskView.Definition(draft, withId: false), note });

    // ---- Zentrale. Jedes Feld wird geschrieben, ein fehlendes
    //      als null; Zeiten als Text in UTC (IsoTime); Quelle und „offen“ als Text in camelCase.

    /// <summary>Höchstzahl der Einträge in <c>central-messages</c>.</summary>
    internal const int MaxCentralMessageItems = 12;

    /// <summary>Höchstlänge des Textes eines Eintrags in <c>central-messages</c> samt „…“ (Zeilenumbrüche bleiben).</summary>
    internal const int MaxCentralMessageChars = 20_000;

    public static string CentralState(CentralStateView state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(state.Sessions);
        ArgumentNullException.ThrowIfNull(state.Folders);
        ArgumentNullException.ThrowIfNull(state.Prerequisites);
        if (!CentralAgentsStates.IsKnown(state.Agents))
            throw new ArgumentException("Unbekannter Stand von claude agents.", nameof(state));
        var frame = CentralFrame(state.Frame);
        return Serialize(new
        {
            type = "central-state",
            version = state.Version,
            sessions = state.Sessions.Select(CentralRow).ToList(),
            folders = state.Folders.Select(f => new { path = f.Path, name = f.Name, branch = f.Branch, lastUsed = IsoTime.Format(f.LastUsed), exists = f.Exists }),
            prerequisites = state.Prerequisites.Select(p => new { id = p.Id, state = p.State, detail = p.Detail, hint = p.Hint, link = p.Link }),
            canStart = state.CanStart,
            quota = state.Quota is { } q
                ? new
                {
                    windows = q.Quota.Windows.Select(w => new { name = w.Name, percent = w.Percent, resetsAt = IsoOrNull(w.ResetsAt) }),
                    at = IsoTime.Format(q.Quota.At),
                    live = q.Live,
                }
                : null,
            reading = ReadingView(state.Reading),
            agents = state.Agents,
            selected = state.Selected is { } s ? new { scope = s.Scope, key = s.Key, branch = s.Branch } : null,
            frame,   // { maxColumns, columns } oder null
            hidden = (state.Hidden ?? []).Select(p => new { path = p.Path, hiddenAt = IsoTime.Format(p.HiddenAt) }),
        });
    }

    /// <summary><c>central-state.frame</c>: null ohne Rahmen. Höchstzahl 1 bis <see cref="FrameLayout.MaxColumns"/>,
    /// höchstens <see cref="FrameLayout.MaxColumns"/> Kennungen (bewusst nicht an <c>maxColumns</c> gebunden, das sich mit der
    /// Breite des Rahmens ändert), keine leere – sonst ein Fehler des Hosts (Ausnahme).</summary>
    private static object? CentralFrame(CentralFrameView? frame)
    {
        if (frame is null) return null;
        ArgumentNullException.ThrowIfNull(frame.Columns);
        ArgumentOutOfRangeException.ThrowIfLessThan(frame.MaxColumns, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frame.MaxColumns, FrameLayout.MaxColumns);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frame.Columns.Count, FrameLayout.MaxColumns);
        foreach (var id in frame.Columns)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Leere Kennung im Nebeneinander.", nameof(frame));
        }
        return new { maxColumns = frame.MaxColumns, columns = frame.Columns.ToList() };
    }

    /// <summary>An die Hauptseite: Lage des Cockpits im Rahmen (<paramref name="frame"/> genau einer der
    /// <see cref="CockpitFrameStates"/>) und ob eine Zentrale läuft (<paramref name="central"/>; die Seite zeigt danach
    /// „Lösen“ bzw. „In den Rahmen“). Ein anderer Wert ist ein Fehler des Hosts.</summary>
    public static string FrameState(string frame, bool central)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!CockpitFrameStates.IsKnown(frame))
            throw new ArgumentException("Unbekannte Lage im Rahmen.", nameof(frame));
        return Serialize(new { type = "frame-state", frame, central });
    }

    /// <summary>Lesestand allein: dieselbe Form wie
    /// <c>central-state.reading</c>, als eigene kleine Nachricht, damit ein neuer Anteil nicht alle Zeilen schickt;
    /// <paramref name="reading"/> null = liest nicht nach.</summary>
    public static string CentralReadingUpdate(CentralReading? reading) =>
        Serialize(new { type = "central-reading", reading = ReadingView(reading) });

    private static object? ReadingView(CentralReading? reading) => reading is { } r
        ? new
        {
            done = Math.Clamp(r.Done, 0, Math.Max(0, r.Total)),
            total = Math.Max(0, r.Total),
            percent = r.Percent is { } part ? Math.Clamp(part, 0, 100) : (int?)null,
            paused = r.Paused,
        }
        : null;

    /// <summary>Übersicht des Bereichs „Artefakte“ der Zentrale: <c>{ type:
    /// "central-artifacts", entries, sessions, failed, truncated }</c> – <c>entries</c> je <c>key</c>, <c>url</c>, <c>title</c>,
    /// <c>kind</c> (klein), <c>typeTitle</c>, <c>version</c>, <c>deleted</c>, <c>first</c>, <c>last</c> (ISO), <c>refCount</c>
    /// (Zahl aller Bezüge), <c>aliases</c> und <c>refs</c> (<c>at</c>, <c>change</c> klein, <c>cwd</c>, <c>session</c>, <c>agent</c>
    /// als Wahrheitswert, <c>version</c>); Titel und Typname auf <see cref="Central.CentralArtifacts.TitleChars"/> Zeichen gekürzt.
    /// <c>sessions</c> ist ein Feld mit Einträgen <c>{ id, title, cwd }</c>, nie ein Objekt mit den Kennungen aus Claudes Daten
    /// als Schlüssel (ein Wert wie „constructor“ träfe in der Seite ein geerbtes Mitglied). <paramref name="overview"/> null mit
    /// <paramref name="failed"/> = Lesen gescheitert (leere Listen); die Seite behält dann ihre letzte Liste und zeigt „Erneut
    /// versuchen“. Nur an die Zentrale; Serialisieren und Vergleichen auf dem Verbraucher des Relays.</summary>
    public static string CentralArtifacts(CatalogOverview? overview, bool failed) => Serialize(new
    {
        type = "central-artifacts",
        entries = (overview?.Entries ?? []).Select(e => new
        {
            key = e.Key,
            url = e.Url,
            title = ClipTitle(e.Title),
            kind = e.Kind?.ToString().ToLowerInvariant(),
            typeTitle = ClipTitle(e.TypeTitle),
            version = e.Version,
            deleted = e.Deleted,
            first = e.FirstAt,
            last = e.LastAt,
            refCount = e.RefCount,
            aliases = e.Aliases,
            refs = e.Refs.Select(r => new
            {
                at = r.At,
                change = r.Change.ToString().ToLowerInvariant(),
                cwd = r.Cwd,
                session = r.SessionId,
                agent = r.ByAgent,
                version = r.Version,
            }),
        }),
        sessions = (overview?.Sessions ?? []).Select(s => new { id = s.Id, title = ClipTitle(s.Title), cwd = s.Cwd }),
        failed,
        truncated = overview?.Truncated ?? false,
    });

    /// <summary>Übersicht des Bereichs „Statistik“ der Zentrale: <c>{ type:
    /// "central-stats", failed, rebuilt, firstPass, archive, recentFrom, weights: { date, models }, catalog, sessions, usage,
    /// context, tools, runs }</c>. <c>sessions</c> trägt <c>id</c>, <c>cwd</c>, <c>baseline</c>, <c>baselineDay</c> und <c>last</c>
    /// (UTC, ISO); <c>usage</c>, <c>context</c>, <c>tools</c> und <c>runs</c> sind Felder von Zeilen in der Folge des Vertrags, die
    /// Stelle <c>s</c> verweist auf <c>sessions</c>, <c>day</c> ist <c>JJJJ-MM-TT</c> oder null (vor <c>recentFrom</c>),
    /// <c>agent</c> und <c>byUser</c> sind 0 oder 1. <c>weights.models</c> trägt nur Kennungen, die in <c>usage</c> vorkommen und die
    /// <see cref="ModelWeights.Find"/> kennt (Sätze je Mio. Token; <c>long</c> null ohne eigene Sätze). <paramref name="overview"/>
    /// null mit <see cref="StatsView.Failed"/> = Lesen gescheitert (leere Listen). Nur an die Zentrale; Serialisieren und
    /// Vergleichen auf dem Verbraucher des Relays.</summary>
    public static string CentralStats(StatsOverview? overview, StatsView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var usage = overview?.Usage ?? [];
        var models = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var row in usage)
        {
            if (models.ContainsKey(row.Model) || ModelWeights.Find(row.Model) is not { } w) continue;
            models[row.Model] = new
            {
                name = w.Name,
                @in = w.Rates.In, w5 = w.Rates.W5, w1h = w.Rates.W1h, read = w.Rates.Read, @out = w.Rates.Out,
                @long = w.Long is { } l ? (object)new { @in = l.In, l.W5, w1h = l.W1h, l.Read, @out = l.Out } : null,
            };
        }
        return Serialize(new
        {
            type = "central-stats",
            failed = view.Failed,
            rebuilt = view.Rebuilt,
            firstPass = view.FirstPass,
            archive = view.Archive,
            recentFrom = StatsDay(view.RecentFrom),
            weights = new { date = ModelWeights.Date, models },
            catalog = view.Catalog.Select(m => new { id = m.Id, name = m.Name, window = m.Window, efforts = m.Efforts }),
            sessions = (overview?.Sessions ?? []).Select(s => new
            {
                id = s.Id,
                cwd = s.Cwd,
                baseline = s.Baseline,
                baselineDay = StatsDay(s.BaselineDay),
                last = s.Last?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
            }),
            usage = usage.Select(u => new object?[] { u.S, StatsDay(u.Day), u.Kind, u.Key, u.Model, u.Tier, u.Answers, u.Input, u.W5, u.W1h, u.Read, u.Out }),
            context = (overview?.Context ?? []).Select(c => new object?[] { c.S, StatsDay(c.Day), c.Requests, c.Sum, c.Max }),
            tools = (overview?.Tools ?? []).Select(t => new object?[] { t.S, StatsDay(t.Day), t.Kind, t.Key, t.Agent ? 1 : 0, t.Calls, t.Est, t.Images, t.ByUser ? 1 : 0 }),
            runs = (overview?.Runs ?? []).Select(r => new object?[] { r.S, StatsDay(r.Day), r.AgentType, r.Runs }),
        });
    }

    /// <summary>Stand des Zählens der Statistik: <c>{ type: "central-stats-reading", reading, firstPass }</c> –
    /// <c>reading</c> wie bei <c>central-reading</c> (null = zählt nicht), <paramref name="firstPass"/> = der erste Durchgang ist
    /// noch nicht fertig. Eine eigene kleine Nachricht, damit ein neuer Anteil nicht die Übersicht neu schickt.</summary>
    public static string CentralStatsReading(CentralReading? reading, bool firstPass) =>
        Serialize(new { type = "central-stats-reading", reading = ReadingView(reading), firstPass });

    /// <summary>Hinweise des Bereichs „Statistik“: <c>{ type: "central-stats-hints", checkedAt, failed, list,
    /// ack, recentFrom, rules, models, projects, items, seen, firstPass }</c>. <c>checkedAt</c> = ms seit 1970 oder null (wird geprüft:
    /// <c>projects</c> und <c>items</c> leer, <c>seen</c> bleibt), <c>list</c> ok | newer | unreadable | saveFailed; <c>rules</c> und
    /// <c>models</c> (Modelle mit eigenem Satz für lange Prompts) aus den Tabellen des Kerns, nie fest in der Seite; <c>p</c> = Stelle in
    /// <c>projects</c>, −1 = „Alle Projekte“ (bei <c>seen</c> auch für ein unbekanntes Projekt, siehe <c>dir</c> und <c>gone</c>);
    /// <c>days</c> = [[Tag oder null, Anzahl], …] oder null (kein Zeitraum), <c>names</c> nie null, <c>also</c> { rule, n, disk } oder
    /// null. Nur an die Zentrale; eine eigene kleine Nachricht neben <c>central-stats</c>.</summary>
    public static string CentralStatsHints(HintsOut state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < state.Projects.Count; i++) places.TryAdd(state.Projects[i].Dir, i);
        return Serialize(new
        {
            type = "central-stats-hints",
            checkedAt = state.CheckedAt?.ToUnixTimeMilliseconds(),
            failed = state.Failed,
            list = state.List,
            ack = state.Ack,
            recentFrom = StatsDay(state.RecentFrom),
            rules = StatsHintRules.All.Select(r => new
            {
                id = r.Id,
                level = r.Level,
                scope = r.Scope,
                source = r.Source,
                checkedOn = r.CheckedOn,
                checkedVersion = r.CheckedVersion,
                limits = r.Limits,
            }),
            models = ModelWeights.All.Where(w => w.Long is not null).Select(w => new { name = w.Name, limit = ModelWeights.LongPromptTokens }),
            projects = state.Projects.Select(p => new { dir = p.Dir, cwd = p.Cwd }),
            items = state.Items.Select(i => new
            {
                key = i.Key,
                p = places.GetValueOrDefault(i.Dir, -1),
                rule = i.Rule,
                level = i.Level,
                subject = i.Subject,
                name = i.Name,
                folder = i.Folder,
                at = StatsDay(i.At),
                days = i.Days?.Select(d => new object?[] { StatsDay(d.Day), d.Count }),
                n = i.N,
                m = i.M,
                g = i.G,
                unit = i.Unit,
                window = i.Window,
                model = i.Model,
                disk = i.Disk,
                names = i.Names ?? [],
                more = i.More,
                also = i.Also is { } a ? (object)new { rule = a.Rule, n = a.N, disk = a.Disk } : null,
            }),
            seen = state.Seen.Select(s => new
            {
                key = s.Entry.Key,
                p = s.P,
                dir = s.Entry.Dir,
                cwd = s.Entry.Cwd,
                rule = s.Entry.Rule,
                level = s.Entry.Level,
                subject = s.Entry.Subject,
                name = s.Entry.Name,
                at = StatsDay(s.Entry.At),
                gone = s.Gone,
            }),
            firstPass = state.FirstPass,
        });
    }

    private static string? StatsDay(DateOnly? day) =>
        day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static string CentralArchive(bool enabled, int readable, int places, StatusArchiveRoom? room = null) => Serialize(new
    {
        type = "central-archive",
        enabled,
        readable = Math.Max(0, readable),
        places = Math.Max(0, places),
        room = room is null ? null : new
        {
            drive = string.IsNullOrWhiteSpace(room.Drive) ? null : room.Drive,
            freeBytes = Math.Max(0, room.FreeBytes),
            neededBytes = Math.Max(0, room.NeededBytes),
        },
    });

    /// <summary>Antwort der Suche in Gesprächen: <c>{ type: "central-talks", query, from, to, cursor, total,
    /// next, error, partial, hits: [{ sessionId, title, cwd, newest, events, agentEvents, agentNames, agentCount, spots: [{ main, name, at, text, key }] }] }</c>.
    /// <c>query</c>, <c>from</c>, <c>to</c> (<c>yyyy-MM-dd</c> oder null) und <c>cursor</c> sind das Echo der Anfrage (die Seite
    /// verwirft Antworten, die nicht mehr zu ihrer Suche passen); <c>total</c> = Zahl der Sitzungen mit Treffern, <c>next</c> =
    /// Offset der nächsten Seite oder null (auch nach <see cref="CentralTalks.MaxPages"/> Seiten), <c>error</c> = <c>tooShort</c>,
    /// <c>failed</c>, <c>busy</c> oder null, <c>partial</c> = mindestens ein Ort scheiterte und wurde übersprungen;
    /// Zeiten ISO 8601. Nur an die Zentrale.</summary>
    public static string CentralTalks(ArchiveSearchRequest echo, TalkPage page)
    {
        ArgumentNullException.ThrowIfNull(echo);
        ArgumentNullException.ThrowIfNull(page);
        return Serialize(new
        {
            type = "central-talks",
            query = echo.Query,
            from = echo.From?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            to = echo.To?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            cursor = echo.Cursor,
            total = page.Total,
            next = page.Next,
            error = page.Error,
            partial = page.Partial,
            hits = page.Hits.Select(h => new
            {
                sessionId = h.SessionId,
                title = ClipTitle(h.Title),
                cwd = h.Cwd,
                newest = h.Newest,
                events = h.Events,
                agentEvents = h.AgentEvents,
                agentNames = h.AgentNames.Select(n => ClipTitle(n)),
                agentCount = h.AgentCount,
                spots = h.Spots.Select(s => new { main = s.Main, name = ClipTitle(s.Name), at = s.At, text = s.Text, key = s.AgentKey }),
            }),
        });
    }

    /// <summary>Host→Seite, nur Archivfenster der Zentrale: <c>{ type: "archive-goto", key, query }</c> – die
    /// Seite öffnet den Agenten <c>key</c> (wie <c>archive-agent</c>) mit dem Suchtext <c>query</c> (null = ohne).</summary>
    public static string ArchiveGoto(string key, string? query)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Serialize(new { type = "archive-goto", key, query });
    }

    private static object CentralRow(CentralRowView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var r = view.Row;
        if (view.Column is { } column)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(column, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(column, FrameLayout.MaxColumns);
        }
        return new
        {
            sessionId = r.SessionId,
            source = CentralSourceName(r.Source),
            open = OpenKindName(view.Open),
            cwd = r.Cwd,
            title = ClipTitle(r.Title),
            state = r.State,
            waitingFor = r.WaitingFor,
            lastActivity = IsoOrNull(r.LastActivity),
            pid = r.Pid,
            context = r.Context is { } c ? new { used = c.Used, size = c.Size } : null,
            model = r.Model,
            effort = r.Effort,
            ultracode = r.Ultracode,   // nur beim lebenden Cockpit true
            backgroundId = r.BackgroundId,
            endHint = r.EndHint,
            attached = r.Attached,   // Marke „Angehängt“ der Seite
            endedCockpit = r.EndedCockpit,   // beendetes Cockpit statt „früher“
            frame = r.Frame ?? CockpitFrameStates.None,   // Lage im Rahmen (Statusdatei), ohne Wert none
            front = view.Front,
            column = view.Column,
        };
    }

    /// <summary>Antwort auf <c>central-messages</c>: <c>{ type, sessionId, items, error }</c>; <c>items</c> älteste
    /// zuerst, höchstens die letzten 12, je <c>role</c> (<see cref="CentralMessageRoles"/>), <c>at</c>, <c>text</c> (Markdown,
    /// höchstens 20 000 Zeichen samt „…“, Zeilenumbrüche bleiben); <c>error</c> null oder einer der
    /// <see cref="CentralMessagesErrors"/>. Nur eine Kennung in GUID-Form, bekannte Rollen und Fehler, sonst
    /// <see cref="ArgumentException"/> (ein Fehler des Hosts).</summary>
    public static string CentralMessages(string sessionId, IReadOnlyList<CentralMessageItem>? items, string? error)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (!Launch.HandoffArguments.IsSessionId(sessionId))
            throw new ArgumentException("Keine Sitzungskennung.", nameof(sessionId));
        if (error is not (null or CentralMessagesErrors.NotFound or CentralMessagesErrors.Failed))
            throw new ArgumentException("Unbekannter Fehler von central-messages.", nameof(error));
        var list = items ?? [];
        foreach (var item in list)
        {
            if (item is null || item.Role is not (CentralMessageRoles.User or CentralMessageRoles.Assistant))
                throw new ArgumentException("Eintrag ohne bekannte Rolle.", nameof(items));
        }
        return Serialize(new
        {
            type = "central-messages",
            sessionId,
            items = list.Skip(Math.Max(0, list.Count - MaxCentralMessageItems))
                .Select(i => new { role = i.Role, at = IsoOrNull(i.At), text = TextUtil.TruncateWithin(i.Text, MaxCentralMessageChars, "…") })
                .ToList(),
            error,
        });
    }

    private static string CentralSourceName(CentralSource source) => source switch
    {
        CentralSource.Cockpit => "cockpit",
        CentralSource.Terminal => "terminal",
        CentralSource.Background => "background",
        CentralSource.Past => "past",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unbekannte Quelle einer Zeile der Zentrale."),
    };

    private static string OpenKindName(OpenKind kind) => kind switch
    {
        OpenKind.NotOpen => "notOpen",
        OpenKind.InCockpit => "inCockpit",
        OpenKind.Elsewhere => "elsewhere",
        OpenKind.BackgroundRunning => "backgroundRunning",
        OpenKind.Gone => "gone",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unbekannter Wert von OpenKind."),
    };

    private static string? IsoOrNull(DateTimeOffset? time) => time is { } t ? IsoTime.Format(t) : null;

    /// <summary>Abschnitt des Reiters an die Seite: genau „context“ bleibt, alles andere wird „top“.</summary>
    private static string UsageSection(string? section) =>
        string.Equals(section, "context", StringComparison.Ordinal) ? "context" : "top";

    /// <summary>Dateizeile für die Seite: Felder wie <see cref="FileRow"/> in dieser Reihenfolge, die Art der Gruppen und Agent-Gründe als Text.</summary>
    private static object FileRowView(FileRow f) => new
    {
        f.Path, f.Count,
        by = f.By.Select(b => new { b.Group, b.Count, kind = ActorKindName(b.Kind) }),
        f.Reasons, f.TokensPerLoad, f.Approx, f.Big, f.Kinds, f.Triggers,
        reasonItems = (f.ReasonItems ?? []).Select(i => i.Agent is null ? (i.Code is null ? (object)new { text = i.Text } : new { text = i.Text, code = i.Code }) : new { agent = i.Agent, kind = ActorKindName(i.AgentKind) }),
    };

    private static string ActorKindName(ActorKind kind) => kind switch
    {
        ActorKind.Main => "main",
        ActorKind.Teammate => "teammate",
        ActorKind.WorkflowAgent => "workflow-agent",
        _ => "subagent",
    };

    private static Dictionary<int, int> NonZero(IReadOnlyDictionary<int, int> table) =>
        table.Where(e => e.Value != 0).ToDictionary(e => e.Key, e => e.Value);

    private static string Serialize(object o) => JsonSerializer.Serialize(o, Json.Web);
}
