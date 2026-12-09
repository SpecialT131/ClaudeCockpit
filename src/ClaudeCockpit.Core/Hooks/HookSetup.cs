// HookSetup.cs – entscheidet beim Start, mit welchen Argumenten Claude startet und ob die Cockpit-Hooks aktiv sind
// Stand: 2026-11-18
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Hooks;

public sealed record HookSetupResult(IReadOnlyList<string> ClaudeArgs, bool HooksActive, IReadOnlyList<string> Warnings,
                                     bool McpAttached = false);

public static class HookSetup
{
    /// <param name="userArgs">Argumente des Nutzers für Claude (ohne Cockpit-Optionen).</param>
    /// <param name="serverStarted">HookServer läuft.</param>
    /// <param name="plan">Plan der Sitzungsdatei (<see cref="SettingsMerge.Plan"/>); null, wenn nicht geplant wurde.</param>
    /// <param name="writtenSettingsPath">Pfad der geschriebenen Sitzungsdatei; null, wenn das Schreiben scheiterte.</param>
    /// <param name="writtenMcpConfigPath">Pfad der geschriebenen <c>mcp.json</c> (voll qualifiziert); null oder leer, wenn
    /// der Server nicht angehängt werden soll oder das Schreiben scheiterte.</param>
    public static HookSetupResult Decide(IReadOnlyList<string> userArgs, bool serverStarted, SettingsPlan? plan, string? writtenSettingsPath,
                                         string? writtenMcpConfigPath = null)
    {
        ArgumentNullException.ThrowIfNull(userArgs);
        IReadOnlyList<string> unchanged = [.. userArgs];
        if (!serverStarted || plan is null)
            return new HookSetupResult(unchanged, false, [HostTexts.HookServerFailed]);

        IReadOnlyList<string> planWarnings = plan.Warning is { } w ? [w] : [];
        if (plan.SettingsJson is null)
            return new HookSetupResult(unchanged, false, planWarnings);
        if (string.IsNullOrEmpty(writtenSettingsPath))
            return new HookSetupResult(unchanged, false, [.. planWarnings, HostTexts.SessionFileFailed]);

        var mcp = string.IsNullOrEmpty(writtenMcpConfigPath) ? null : writtenMcpConfigPath;
        return new HookSetupResult(plan.ArgsWith(writtenSettingsPath, mcp), plan.HooksActive, planWarnings, mcp is not null);
    }
}
