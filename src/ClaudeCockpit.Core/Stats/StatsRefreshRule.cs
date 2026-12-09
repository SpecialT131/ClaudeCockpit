// StatsRefreshRule.cs – Regeln für die Bitte um Nachzählen
// Zweck: Rein, ohne Dateizugriff. Allowed: der Stand ist lesbar, vollständig und hat das Schema des Speichers. Due: Wartezeit bis
//        30 s nach dem Start des letzten Bitte-Durchgangs (Zero = sofort). Served: ein fertiger Durchgang, der nach der Bitte begann.
//        Refusal: der feste Grund aus StatsLog, wenn Allowed nicht gilt.
// Stand: 2026-12-02
namespace ClaudeCockpit.Core.Stats;

public static class StatsRefreshRule
{
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);

    /// <summary>Nur auf einen vollständigen Stand mit dem Schema des Speichers wird nachgezählt (sonst wäre es ein erster Aufbau).</summary>
    public static bool Allowed(StatsStand? stand) =>
        stand is { Complete: true } && stand.Schema == StatsStore.SchemaVersion;

    /// <summary>Warum eine Bitte ohne Wirkung bleibt; null genau dann, wenn
    /// <see cref="Allowed"/> gilt. Erst die Fassung, dann „vollständig“.</summary>
    public static string? Refusal(StatsStand? stand) =>
        stand is null ? StatsLog.RefreshUnreadable
        : stand.Schema != StatsStore.SchemaVersion ? StatsLog.RefreshOtherSchema
        : !stand.Complete ? StatsLog.RefreshNotComplete
        : null;

    /// <summary>Wartezeit bis zum nächsten erlaubten Bitte-Durchgang; <see cref="TimeSpan.Zero"/> = sofort.</summary>
    public static TimeSpan Due(DateTimeOffset? lastRefreshStart, DateTimeOffset now)
    {
        if (lastRefreshStart is not { } last) return TimeSpan.Zero;
        var wait = last + MinGap - now;
        return wait > MinGap ? MinGap : wait > TimeSpan.Zero ? wait : TimeSpan.Zero;   // eine zurückspringende Uhr wartet nie länger als MinGap
    }

    /// <summary>Die gemerkte Bitte ist erledigt: ein Durchgang, der nach ihr begann, ist fertig.</summary>
    public static bool Served(DateTimeOffset pendingSince, StatsStand? stand) =>
        stand is { StartedAt: { } started, FinishedAt: not null } && started >= pendingSince;
}
