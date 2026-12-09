// LaunchPlanner.cs – was das Cockpit für ein Terminal startet: Programm, Befehlszeile, Arbeitsordner, Umgebung
// Stand: 2026-12-03
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Session;

/// <summary>Startplan für Claude in einem Terminal.</summary>
/// <param name="Executable">Programm (für Meldungen und die Prüfung der Programmdatei vor dem Start).</param>
/// <param name="CommandLine">Befehlszeile für <c>CreateProcessW</c> (Programm und alle Argumente).</param>
/// <param name="WorkingDirectory">Arbeitsordner (nicht geprüft; ein fehlender scheitert beim Start mit 267).</param>
/// <param name="Environment">vollständige Umgebung für den Prozess.</param>
public sealed record LaunchPlan(
    string Executable,
    string CommandLine,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment);

public static class LaunchPlanner
{
    public static LaunchPlan Create(
        LaunchOptions options,
        IReadOnlyList<string> claudeArgs,
        ClaudeLaunch claude,
        CockpitConfig config,
        IReadOnlyDictionary<string, string?> parentEnvironment,
        Func<Guid> newGuid)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(claudeArgs);
        ArgumentNullException.ThrowIfNull(claude);
        ArgumentNullException.ThrowIfNull(config);

        var commandLine = claude.CmdScript is { } script
            ? WindowsCommandLine.BuildViaCmd(claude.Executable, script, claudeArgs)
            : WindowsCommandLine.Build(claude.Executable, claudeArgs);
        var environment = ChildEnvironment.Build(parentEnvironment, config.EmulateWindowsTerminal, newGuid);
        return new LaunchPlan(claude.Executable, commandLine, options.WorkingDirectory, environment);
    }
}
