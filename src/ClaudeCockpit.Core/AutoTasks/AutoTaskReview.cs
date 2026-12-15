// AutoTaskReview.cs – Aktionen und Ergebnis-Codes des Dialogs „Auftrag prüfen“ (Prüf-Aktionen bei „von Claude“)
// Stand: 2026-12-12
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Aktion im Dialog „Auftrag prüfen“.</summary>
public enum AutoTaskReviewAction
{
    /// <summary>„Geprüft, aktivieren“: Claudes Stand aktivieren, Vermerke und Vorstand weg.</summary>
    Activate,

    /// <summary>„Zurücknehmen“: den Stand vor Claude (Vorstand) samt aktiv/pausiert herstellen, Vermerke und Vorstand weg.</summary>
    Revert,

    /// <summary>„Prüfung verwerfen“: Claudes Stand pausiert lassen, Vermerke und Vorstand weg.</summary>
    Dismiss,
}

public enum AutoTaskReviewResult
{
    /// <summary>Ausgeführt (neue Liste).</summary>
    Done,

    /// <summary>Die Aufgabe gibt es nicht (mehr).</summary>
    NotFound,

    /// <summary>Der gezeigte Stand fehlt oder ist ein anderer als der von Claude.</summary>
    Stale,

    /// <summary>Zurücknehmen ohne Vorstand (Vermerk von 1.4.0, übergangener Vorstand).</summary>
    NoBefore,

    /// <summary>Zurücknehmen ergäbe eine ungültige Aufgabe oder einen vergebenen Namen (Feldnamen in <c>invalidFields</c>).</summary>
    BeforeInvalid,
}

/// <summary>Codes und Aktionsnamen der Prüf-Aktionen (Regeln im Kopf).</summary>
public static class AutoTaskReviewCodes
{
    /// <summary>Ausgeführt.</summary>
    public const string Done = "done";

    /// <summary>Die Aufgabe gibt es nicht mehr (<see cref="AutoTaskReviewResult.NotFound"/>).</summary>
    public const string Gone = "gone";

    /// <summary>Claude hat die Aufgabe inzwischen erneut geändert (oder der gezeigte Stand fehlt).</summary>
    public const string Stale = "stale";

    /// <summary>Kein Stand vor Claude gespeichert.</summary>
    public const string NoBefore = "noBefore";

    /// <summary>Der Stand vor Claude ist heute ungültig (Felder dazu in <c>fields</c>).</summary>
    public const string BeforeInvalid = "beforeInvalid";

    /// <summary>Nur der Host: die Aufgaben-Datei ist belegt.</summary>
    public const string Busy = "busy";

    /// <summary>Nur der Host: Fehler beim Lesen oder Schreiben, oder kein Dienst für die Aufgaben.</summary>
    public const string Failed = "failed";

    private const string ActivateName = "activate";
    private const string RevertName = "revert";
    private const string DismissName = "dismiss";

    /// <summary>Code für die Seite; <see cref="AutoTaskReviewResult.NotFound"/> → <see cref="Gone"/>.</summary>
    public static string Of(AutoTaskReviewResult result) => result switch
    {
        AutoTaskReviewResult.Done => Done,
        AutoTaskReviewResult.NotFound => Gone,
        AutoTaskReviewResult.Stale => Stale,
        AutoTaskReviewResult.NoBefore => NoBefore,
        AutoTaskReviewResult.BeforeInvalid => BeforeInvalid,
        _ => throw new ArgumentOutOfRangeException(nameof(result)),
    };

    /// <summary>Name der Aktion in der Bridge: „activate“, „revert“ oder „dismiss“.</summary>
    public static string ActionName(AutoTaskReviewAction action) => action switch
    {
        AutoTaskReviewAction.Activate => ActivateName,
        AutoTaskReviewAction.Revert => RevertName,
        AutoTaskReviewAction.Dismiss => DismissName,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    /// <summary>Genau einer der drei Namen aus <see cref="ActionName"/> (ordinal); sonst false.</summary>
    public static bool TryParseAction(string? name, out AutoTaskReviewAction action)
    {
        switch (name)
        {
            case ActivateName:
                action = AutoTaskReviewAction.Activate;
                return true;
            case RevertName:
                action = AutoTaskReviewAction.Revert;
                return true;
            case DismissName:
                action = AutoTaskReviewAction.Dismiss;
                return true;
            default:
                action = default;
                return false;
        }
    }
}
