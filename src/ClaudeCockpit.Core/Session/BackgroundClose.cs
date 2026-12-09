// BackgroundClose.cs – Regeln für den Dialog beim Schließen mit Hintergrund-Sitzungen
// Stand: 2026-11-07
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Session;

/// <summary>Lage beim Schließen: Zahl der gesehenen Hintergrund-Sitzungen und die Bedingungen für den Dialog.</summary>
public sealed record BackgroundCloseContext(int Candidates, bool WindowVisible, bool SessionEnding, bool AppShuttingDown, bool PageLoaded);

/// <summary>Eine Zeile des Dialogs: Kurzkennung (null = ohne) und Zustand (aus <c>claude agents --json</c> bzw. der eigene
/// aus den Hooks; die Seite übersetzt ihn).</summary>
public sealed record CloseItem(string? JobId, string State);

/// <summary>Regeln für den Dialog beim Schließen (Kopf).</summary>
public static class BackgroundClose
{
    /// <summary>Wert von <c>kind</c> einer Hintergrund-Sitzung in <c>claude agents --json</c>.</summary>
    public const string BackgroundKind = "background";

    /// <summary>Ob das Hauptfenster vor dem Schließen fragt (Kopf).</summary>
    public static bool ShouldAsk(BackgroundCloseContext c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return c.Candidates > 0 && c.WindowVisible && !c.SessionEnding && !c.AppShuttingDown && c.PageLoaded;
    }

    /// <summary>Die gesehenen Sitzungen, die laut <paramref name="listed"/> noch laufen (Kopf); Reihenfolge von
    /// <paramref name="seen"/>.</summary>
    public static IReadOnlyList<CloseItem> Filter(IReadOnlyList<BackgroundCandidate> seen, IReadOnlyList<ClaudeAgentEntry>? listed)
    {
        ArgumentNullException.ThrowIfNull(seen);
        if (listed is null)
            return seen.Select(s => new CloseItem(ValidJobId(s.JobId), s.State)).ToList().AsReadOnly();

        var free = listed.Where(e => string.Equals(e.Kind, BackgroundKind, StringComparison.Ordinal) && !EndedWithoutProcess(e)).ToList();
        var result = new List<CloseItem>();
        foreach (var candidate in seen)
        {
            var match = Take(free, e => SameText(e.Id, candidate.JobId))
                ?? Take(free, e => SameText(e.SessionId, candidate.SessionId))
                ?? Take(free, e => e.Pid is { } pid && candidate.ProcessId == pid);
            if (match is null) continue;
            result.Add(new CloseItem(ValidJobId(match.Id) ?? ValidJobId(candidate.JobId), match.State ?? candidate.State));
        }
        return result.AsReadOnly();
    }

    /// <summary>So lange nach dem Senden der Frage tut ein weiteres Schließen nichts;
    /// danach gilt es als „Weiterlaufen lassen“ (Kopf, <see cref="RepeatedCloseKeeps"/>).</summary>
    public static readonly TimeSpan RepeatCloseKeepsAfter = TimeSpan.FromSeconds(5);

    /// <summary>Ein weiteres Schließen (×, Alt+F4, Taskleiste), während die Frage offen ist: true, wenn sie seit
    /// mindestens <see cref="RepeatCloseKeepsAfter"/> an der Seite ist (<paramref name="shownFor"/>; null = noch nicht
    /// gesendet, etwa während claude agents --json läuft). Dann schließt das Cockpit mit dem Standard „Weiterlaufen lassen“
    /// – eine Antwort, die nie kommt (Seite ohne Dialog, Fehler in der Seite), hält das Schließen so nie fest.</summary>
    public static bool RepeatedCloseKeeps(TimeSpan? shownFor) => shownFor is { } t && t >= RepeatCloseKeepsAfter;

    /// <summary>Ob im Dialog „Stoppen“ möglich ist, soweit es an den Zeilen liegt: mindestens eine Kennung.</summary>
    public static bool HasStoppable(IReadOnlyList<CloseItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Any(i => HookOrigin.IsValidJobId(i.JobId));
    }

    /// <summary>Die Kennungen für <c>claude stop</c>: jede gültige einmal (ohne Groß-/Kleinschreibung), Reihenfolge der
    /// Zeilen.</summary>
    public static IReadOnlyList<string> StopIds(IReadOnlyList<CloseItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Select(i => i.JobId).OfType<string>().Where(HookOrigin.IsValidJobId)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList().AsReadOnly();
    }

    /// <summary>Werte von <c>state</c>, mit denen ein Eintrag ohne <c>pid</c> nicht weiterläuft.</summary>
    private static readonly string[] EndedStates = ["failed", "stopped"];

    /// <summary>Eintrag mit <c>state</c> failed oder stopped (ordinal) und ohne <c>pid</c>: läuft nicht weiter (Kopf).</summary>
    private static bool EndedWithoutProcess(ClaudeAgentEntry e) =>
        e.Pid is null && e.State is { } state && EndedStates.Contains(state, StringComparer.Ordinal);

    /// <summary>Ersten passenden Eintrag aus <paramref name="free"/> nehmen (er passt danach zu keiner anderen Sitzung).</summary>
    private static ClaudeAgentEntry? Take(List<ClaudeAgentEntry> free, Func<ClaudeAgentEntry, bool> matches)
    {
        var index = free.FindIndex(e => matches(e));
        if (index < 0) return null;
        var entry = free[index];
        free.RemoveAt(index);
        return entry;
    }

    /// <summary>Beide gesetzt und gleich ohne Groß-/Kleinschreibung (null passt nie).</summary>
    private static bool SameText(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string? ValidJobId(string? id) => HookOrigin.IsValidJobId(id) ? id : null;
}
