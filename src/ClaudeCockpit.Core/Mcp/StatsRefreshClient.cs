// StatsRefreshClient.cs – Der Statistik-Server wartet auf frische Zahlen der Zentrale
// Zweck: Vor jedem Werkzeug mit Zahlen sichert EnsureAsync den Stand: Ist stats-stand.json jünger als 60 s (finishedAt),
//        gilt er als frisch. Sonst bittet der Server die Zentrale um einen Durchgang (StatsRefreshRequest), liest alle 250 ms den
//        Stand und wartet bis ein Durchgang fertig ist, dessen erster Lauf nach der Bitte begann (StatsRefreshRule.Served).
// Stand: 2026-12-02
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Mcp;

public static class StatsRefreshClient
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    /// <summary>Gründe hinter „Alter Stand, nicht neu gezählt: …“.</summary>
    public const string CentralNotRunning = "Zentrale läuft nicht";
    public const string Preliminary = "vorläufig";
    public const string NotInTime = "Zentrale hat nicht rechtzeitig nachgezählt";
    public const string RequestFailed = "Bitte an die Zentrale konnte nicht geschrieben werden";
    public const string StandMissing = "Stand fehlt oder ist unlesbar";
    public const string OtherVersion = "Stand einer anderen Fassung";

    /// <summary>Sichert den Stand; wirft nie außer bei Abbruch über <paramref name="ct"/>.</summary>
    public static async Task<StatsFreshness> EnsureAsync(string standPath, string requestsFolder, Func<bool> centralRunning,
        TimeProvider clock, Func<TimeSpan, CancellationToken, Task> delay, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var stand = StatsStandFile.Read(standPath);
        var at = clock.GetUtcNow();
        // Frisch nur ein erlaubter Stand, fertig vor weniger als 60 s.
        if (StatsRefreshRule.Allowed(stand) && stand!.FinishedAt is { } finished && at - finished < FreshFor && at - finished > -FreshFor)
            return new StatsFreshness(stand, true, null);
        if (!SafeRunning(centralRunning)) return new StatsFreshness(stand, false, CentralNotRunning);
        if (!StatsRefreshRule.Allowed(stand))
            return new StatsFreshness(stand, false,
                stand is null ? StandMissing : stand.Schema != StatsStore.SchemaVersion ? OtherVersion : Preliminary);

        string path;
        try
        {
            path = StatsRefreshRequest.Write(requestsFolder, at);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new StatsFreshness(stand, false, RequestFailed);
        }

        try
        {
            // Die 10 s zählen über die Abfragen (40 × 250 ms), nicht über die Uhr: ein Uhrsprung verlängert nichts.
            var polls = (int)Math.Ceiling(MaxWait / Poll);
            var latest = stand;
            for (var i = 0; i < polls; i++)
            {
                await delay(Poll, ct).ConfigureAwait(false);
                var now = StatsStandFile.Read(standPath);
                if (StatsRefreshRule.Served(at, now))
                {
                    StatsRefreshRequest.Withdraw(path);   // die Zentrale hat sie schon geholt; sonst ein Rest
                    return new StatsFreshness(now, true, null);
                }
                latest = now ?? latest;
            }
            StatsRefreshRequest.Withdraw(path);
            return new StatsFreshness(latest, false, NotInTime);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            StatsRefreshRequest.Withdraw(path);
            throw;
        }
        catch (Exception)
        {
            StatsRefreshRequest.Withdraw(path);
            return new StatsFreshness(stand, false, NotInTime);
        }
    }

    private static bool SafeRunning(Func<bool> centralRunning)
    {
        try
        {
            return centralRunning();
        }
        catch (Exception)
        {
            return false;
        }
    }
}
