// TasksWindowMessages.cs – die feste Liste der Nachrichten, die das Fenster „Aufgaben“ (tasks.html) vom Host annimmt
// Zweck: Nichts aus dem Fenster „Aufgaben“
//        erreicht Claude. Der Router des Fensters (TasksWindow, Teil B) fragt Accepts vor seinem switch; alles andere wird
//        verworfen (je Typ einmal ins Protokoll, mit dem Grund). Angenommen: tasks-ready (Handschlag), task-run-now,
//        task-stop, task-set-active, task-delete, task-save, task-preview, task-allow, task-seen, task-detail,
//        task-continue, task-review, task-rule-check, clipboard-write (seit Aufgaben cd-Hinweis, „Hinweis kopieren“, nur schreiben), open-link (Links im Ergebnis, nur über LinkOpener/UrlPolicy), log und command nur mit dem Namen
//        close (Tasten des Fensters wie in den übrigen Nebenfenstern). Nicht angenommen: tasks-open (gehört der
//        Hauptseite), Datei-Nachrichten (open-file, reveal-file …). Grund der übrigen: „kein Terminal“
//        (Nachricht mit term, WebMessageParser.IsTerminalMessage), sonst „nur im Hauptfenster“. Rein, ohne Fenster;
//        BridgeTests und TasksWindowMessagesTests ordnen jeden Typ bewusst ein. Die übrigen Fenster nehmen keine
//        Nachricht der Aufgaben an (ihre Listen bleiben unverändert: „nur im Hauptfenster“).
//        Teil B: dazu task-open-folder (Knopf „Ordner“; nur die Kennung, den Ordner liest der Host).
//        AllowsLink – open-link geht nur mit http oder https an LinkOpener;
//        Datei-Links (und mailto) öffnet das Fenster nie, auch wenn die Seite sie schickte.
// Stand: 2026-12-18
namespace ClaudeCockpit.Core.Bridge;

public static class TasksWindowMessages
{
    /// <summary>Ob das Fenster „Aufgaben“ die Nachricht annimmt; sonst der Grund fürs Protokoll (angenommen: leer).</summary>
    public static bool Accepts(WebMessage message, out string reason)
    {
        ArgumentNullException.ThrowIfNull(message);
        reason = "";
        switch (message)
        {
            case TasksReadyMessage:
            case TaskRunNowMessage:
            case TaskStopMessage:
            case TaskSetActiveMessage:
            case TaskDeleteMessage:
            case TaskSaveMessage:
            case TaskPreviewRequest:
            case TaskAllowMessage:
            case TaskSeenMessage:
            case TaskDetailRequest:
            case TaskContinueMessage:
            case TaskOpenFolderMessage:
            case TaskReviewMessage:   // Prüf-Aktionen des Dialogs „Auftrag prüfen“
            case TaskRuleCheckMessage:   // Regelhinweise im Formular und im Detail
            case ClipboardWriteMessage:   // „Hinweis kopieren“: nur schreiben
            case OpenLinkMessage:
            case LogMessage:
            case CommandMessage { Name: "close" }:
                return true;
            default:
                reason = WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster";   // de: Protokoll
                return false;
        }
    }

    /// <summary>Öffnet das Fenster „Aufgaben“ diesen Link aus <c>open-link</c>? Nur
    /// Browser-Links nach UrlPolicy mit http oder https – nie eine Datei (das Ergebnis kommt aus einem unbeaufsichtigten
    /// Lauf), kein mailto.</summary>
    public static bool AllowsLink(string? uri) =>
        UrlPolicy.Classify(uri) is { Kind: LinkKind.Browser, Target: { } target }
        && Uri.TryCreate(target, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
}
