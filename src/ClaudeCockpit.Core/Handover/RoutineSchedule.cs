// RoutineSchedule.cs – Taktregel für routine.json im Host
// Zweck: Der Host-Takt (UI-Thread, alle paar hundert ms) baut den Auftrag; diese reine Regel entscheidet, ob er an den Worker
//        geht: der erste Auftrag sofort; ein geänderter Auftrag
//        frühestens 2 s nach dem letzten Senden, Ausschalten (Routine true → false) sofort; ein gleicher Auftrag alle
//        60 s erneut, damit RoutineFileWriter eine gelöschte Datei von selbst wieder schreibt. „Gleich“ ist
//        die Record-Gleichheit von RoutineRequest (Stufen elementweise). Gemerkt wird beim Senden, nicht nach dem Schreiben:
//        ein Fehlschlag kommt nach 2 s bzw. 60 s wieder. Eine zurückgestellte Uhr (now vor dem letzten Senden) gilt als
//        fällig, sonst stünde die Datei bis zum alten Zeitpunkt still. ContextOf bildet den Kontext aus Sitzung und Prozent.
//        Keine Uhr, keine Datei, nicht thread-sicher (nur der UI-Thread ruft).
// Stand: 2026-12-21
namespace ClaudeCockpit.Core.Handover;

public sealed class RoutineSchedule
{
    /// <summary>Mindestabstand für einen geänderten Auftrag (außer beim Ausschalten).</summary>
    public static readonly TimeSpan ChangeInterval = TimeSpan.FromSeconds(2);

    /// <summary>Abstand, in dem ein gleicher Auftrag erneut geht (Selbstheilung).</summary>
    public static readonly TimeSpan RepeatInterval = TimeSpan.FromSeconds(60);

    private RoutineRequest? _sent;
    private DateTimeOffset _sentAt;

    /// <summary>true = jetzt an den Worker geben; dann gilt <paramref name="request"/> als gesendet.</summary>
    public bool ShouldSend(RoutineRequest request, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Due(request, now)) return false;
        _sent = request;
        _sentAt = now;
        return true;
    }

    private bool Due(RoutineRequest request, DateTimeOffset now)
    {
        if (_sent is not { } sent) return true;
        var elapsed = now - _sentAt;
        if (elapsed < TimeSpan.Zero) return true;   // Uhr zurückgestellt
        if (request.Equals(sent)) return elapsed >= RepeatInterval;
        if (sent.Routine && !request.Routine) return true;   // Ausschalten wirkt sofort
        return elapsed >= ChangeInterval;
    }

    /// <summary>Kontext für <c>routine.json</c>: Sitzung und Prozent abgerundet, auf 0–100 begrenzt; null ohne Sitzung
    /// oder ohne Prozent.</summary>
    public static RoutineContext? ContextOf(string? sessionId, double? usedPercent)
    {
        if (string.IsNullOrEmpty(sessionId) || usedPercent is not { } percent || !double.IsFinite(percent)) return null;
        return new RoutineContext(sessionId, (int)Math.Clamp(Math.Floor(percent), 0, 100));
    }
}
