// StatsRefreshPending.cs – gemerkte Bitte um Nachzählen im Dienst „Statistik“ der Zentrale
// Zweck: Die Entscheidungen zur gemerkten Bitte rein, ohne Datei, Uhr und Thread, damit Tests sie festhalten. Der Dienst (StatsService.Refresh.cs, App) holt die Bitten aus dem Ordner, liest Stand
//        und Datei nur über die Rückrufe von Next und lässt den Bitte-Durchgang laufen; was wann geschieht, steht hier:
//   - Take(Zeitpunkte): die geholten Bitten merken; es gilt die älteste (Since).
//   - Next(Stufe, jetzt, Sperre, Stand, zählt erst) – die Folge in Step, je Schritt einmal:
//       keine Bitte, oder Stufe Live (dort zählt der reguläre Durchgang im 60-s-Takt und erledigt sie) → nichts, ohne Stand und Datei;
//       älter als 2 min → verfällt ohne Zeile (der Server wartet höchstens 10 s);
//       Sperre nach Fehlern → warten, die Bitte bleibt;
//       Stand nicht erlaubt (StatsRefreshRule.Refusal: fehlt oder unlesbar, andere Fassung, nicht vollständig) → ohne Wirkung mit
//       Grund, Merker weg;
//       dieser Prozess zählt erst → ohne Wirkung „noch nicht vollständig gezählt“, Merker weg
//       (nie das erste Zählen, nie stats.db anlegen);
//       weniger als 30 s seit dem Beginn des letzten Bitte-Durchgangs (StatsRefreshRule.Due) → warten, die Bitte bleibt;
//       sonst ein Bitte-Durchgang mit Beginn jetzt. Der Abstand von 30 s gilt ab hier, auch wenn der Durchgang scheitert, abbricht
//       oder eine eben neu angelegte Datei findet (strenger als „ab dem Start des Durchgangs“, nie lockerer).
//   - PassFinished(Beginn, auf Bitte): ein Durchgang ist fertig. Die gemerkte Bitte ist erledigt, wenn er nicht vor ihr begann; bei
//     einem fortgesetzten Durchgang zählt der Beginn seines ersten Laufs – so steht im Stand nie ein
//     „gezählt bis“, das jünger ist als das Gezählte. Ein Bitte-Durchgang erledigt sie immer: er begann nach dem Holen jeder
//     gemerkten Bitte, und so läuft auch bei einer zurückgesprungenen Uhr
//     minimiert nicht alle 30 s ein neuer.
//   - Drop: ohne Wirkung (der Bitte-Durchgang fand nach dem Öffnen eine eben neu angelegte Datei).
// Stand: 2026-12-02
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Was der Schritt mit der gemerkten Bitte tut (<see cref="StatsRefreshPending.Next"/>); höchstens eines ist gesetzt:
/// <paramref name="Wait"/> (Sperre oder Abstand, die Bitte bleibt), <paramref name="Skipped"/> (ohne Wirkung, fester Grund für
/// StatsLog.RefreshSkipped) oder <paramref name="Run"/> (ein Bitte-Durchgang mit diesem Beginn, UTC). Alle null: nichts.</summary>
public readonly record struct StatsRefreshDecision(TimeSpan? Wait, string? Skipped, DateTimeOffset? Run);

/// <summary>Die gemerkte Bitte und der Abstand der Bitte-Durchgänge (Kopf).</summary>
public sealed class StatsRefreshPending
{
    /// <summary>Ältester Zeitpunkt der gemerkten Bitten (UTC); null = keine.</summary>
    public DateTimeOffset? Since { get; private set; }

    /// <summary>Beginn des letzten Bitte-Durchgangs (UTC; Abstand 30 s); null = noch keiner.</summary>
    public DateTimeOffset? LastStart { get; private set; }

    /// <summary>Die geholten Bitten merken (Kopf, „Take“): es gilt die älteste.</summary>
    public void Take(IReadOnlyList<DateTimeOffset> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        foreach (var at in taken)
            if (Since is not { } since || at < since) Since = at;
    }

    /// <summary>Was der Schritt in <paramref name="stage"/> zur Zeit <paramref name="now"/> mit der gemerkten Bitte tut (Kopf,
    /// „Next“). <paramref name="storeWait"/> = Rest der Sperre nach Fehlern; <paramref name="readStand"/> liest den Stand,
    /// <paramref name="countingFirst"/> sagt, ob dieser Prozess gerade erst zählt – beide nur, wenn es darauf ankommt.</summary>
    public StatsRefreshDecision Next(ArtifactsStage stage, DateTimeOffset now, TimeSpan? storeWait, Func<StatsStand?> readStand,
                                     Func<bool> countingFirst)
    {
        ArgumentNullException.ThrowIfNull(readStand);
        ArgumentNullException.ThrowIfNull(countingFirst);
        if (stage is not (ArtifactsStage.Off or ArtifactsStage.Watch) || Since is not { } since) return default;
        if (now - since > StatsRefreshRequest.MaxAge)
        {
            Since = null;
            return default;
        }
        if (storeWait is { } blocked) return new(blocked, null, null);
        var reason = StatsRefreshRule.Refusal(readStand()) ?? (countingFirst() ? StatsLog.RefreshNotComplete : null);
        if (reason is not null)
        {
            Since = null;
            return new(null, reason, null);
        }
        var due = StatsRefreshRule.Due(LastStart, now);
        if (due > TimeSpan.Zero) return new(due, null, null);
        LastStart = now;
        return new(null, null, now);
    }

    /// <summary>Ein Durchgang ist fertig (Kopf, „PassFinished“): <paramref name="startedAt"/> = sein Beginn (bei einem fortgesetzten
    /// der Beginn seines ersten Laufs), <paramref name="onRequest"/> = ein Bitte-Durchgang.</summary>
    public void PassFinished(DateTimeOffset startedAt, bool onRequest)
    {
        if (Since is { } since && (onRequest || startedAt >= since)) Since = null;
    }

    /// <summary>Die gemerkte Bitte bleibt ohne Wirkung (Kopf, „Drop“); der Abstand bleibt.</summary>
    public void Drop() => Since = null;
}
