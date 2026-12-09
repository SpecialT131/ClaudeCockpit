// StartModeRules.cs – Regel „Zentrale oder Sitzung“ beim Start des Cockpits
// Stand: 2026-11-20
namespace ClaudeCockpit.Core.Launch;

public enum StartMode
{
    /// <summary>Ein Sitzungs-Cockpit mit Claude im Terminal.</summary>
    Session,

    /// <summary>Die Zentrale: eigenes Fenster ohne Sitzung (CentralWindow).</summary>
    Central,
}

public static class StartModeRules
{
    public static StartMode Decide(LaunchOptions options, string programDirectory, string systemDirectory)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Central) return StartMode.Central;
        if (options.CwdGiven || options.ClaudeArgs.Count > 0) return StartMode.Session;

        var cwd = Normalize(options.WorkingDirectory);
        return cwd.Equals(Normalize(systemDirectory), StringComparison.OrdinalIgnoreCase)
               || cwd.Equals(Normalize(programDirectory), StringComparison.OrdinalIgnoreCase)
               || cwd.Equals(Normalize(Path.Combine(programDirectory, "bin")), StringComparison.OrdinalIgnoreCase)   // Starter cockpit.exe
            ? StartMode.Central
            : StartMode.Session;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
