// ContinueHint.cs – Regel für den Hinweis „Kein Gespräch zum Fortsetzen“
// Stand: 2026-11-09
namespace ClaudeCockpit.Core.StartPage;

public static class ContinueHint
{
    /// <summary>Wert von <c>hint</c> an <c>exit</c>.</summary>
    public const string NoConversation = "no-conversation";

    /// <summary>Claude endet so schnell nur, wenn es nichts zum Fortsetzen fand; ab dieser Laufzeit gilt der Hinweis nie.</summary>
    public static readonly TimeSpan MaxRuntime = TimeSpan.FromSeconds(5);

    public static bool IsNoConversation(bool fromStartPage, IReadOnlyList<string> claudeArgs, TimeSpan runtime, int exitCode)
    {
        ArgumentNullException.ThrowIfNull(claudeArgs);
        return fromStartPage
            && claudeArgs is [var only] && only == "--continue"
            && runtime < MaxRuntime
            && exitCode != 0;
    }
}
