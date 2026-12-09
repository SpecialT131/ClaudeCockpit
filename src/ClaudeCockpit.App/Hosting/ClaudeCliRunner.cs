// ClaudeCliRunner.cs – startet das Claude-CLI für die festen Aufrufe beim Schließen (claude agents --json, claude stop)
// Stand: 2026-12-06
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Ausgang eines Laufs: beendet (Exit-Code gilt), Zeitlimit, Ausgabe zu groß, nicht gestartet, nicht verfügbar
/// (Rückfall über cmd.exe oder kein Claude).</summary>
internal enum ClaudeCliOutcome { Exited, TimedOut, TooLarge, StartFailed, Unavailable }

/// <summary>Ergebnis eines Laufs; <c>StdOut</c> nur bei <see cref="ClaudeCliOutcome.Exited"/>, sonst "" und
/// <c>ExitCode</c> −1.</summary>
internal sealed record ClaudeCliRun(ClaudeCliOutcome Outcome, int ExitCode, string StdOut)
{
    public bool Ok => Outcome == ClaudeCliOutcome.Exited && ExitCode == 0;
}

internal sealed class ClaudeCliRunner(ClaudeLaunch? claude, string workingDirectory, FileLog log)
{
    private const int ReadBlockBytes = 16384;   // Blockgröße beim Lesen von stdout (ToolProcessRunner, LimitedOutput)
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Claude ist bekannt und startet ohne cmd.exe (Kopf).</summary>
    public bool Available { get; } = claude is { ViaCmd: false };

    /// <summary>Prüf-Option --cockpit-agents-probe ist gesetzt (Kopf, „Zentrale“).</summary>
    public bool UsesProbe { get; private init; }

    /// <summary>Läufer der Zentrale (Kopf, „Zentrale“): mit <paramref name="agentsProbe"/> das Prüfprogramm statt
    /// <paramref name="claude"/>.</summary>
    public static ClaudeCliRunner ForCentral(ClaudeLaunch? claude, string? agentsProbe, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var launch = agentsProbe is null ? claude : new ClaudeLaunch(agentsProbe, null, "--cockpit-agents-probe");
        var folder = launch is null ? "" : System.IO.Path.GetDirectoryName(launch.Executable) ?? "";
        return new ClaudeCliRunner(launch, folder, log) { UsesProbe = agentsProbe is not null };
    }

    /// <summary>
    /// Ein Lauf nach dem Kopf mit <paramref name="args"/> (eine der festen Listen aus <see cref="ClaudeCliArgs"/>) und dem
    /// Zeitlimit <paramref name="timeout"/>. Nicht verfügbar → <see cref="ClaudeCliOutcome.Unavailable"/> ohne Start. Wirft
    /// <see cref="OperationCanceledException"/>, wenn <paramref name="ct"/> abbricht; sonst nie.
    /// </summary>
    public async Task<ClaudeCliRun> RunAsync(IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ct.ThrowIfCancellationRequested();
        if (!Available || claude is null || args.Count == 0)
            return new ClaudeCliRun(ClaudeCliOutcome.Unavailable, -1, "");
        var name = $"claude {args[0]}";   // „claude agents“ bzw. „claude stop“: fürs Protokoll
        if (ClaudeProgramFile.Inspect(claude.Executable) == ClaudeProgramState.NotAProgram)
        {
            log.Warn($"{name}: nicht gestartet ({ClaudeProgramFile.LogText}).");   // kein 16-Bit-Dialog (Kopf)
            return new ClaudeCliRun(ClaudeCliOutcome.StartFailed, -1, "");
        }

        var psi = new ProcessStartInfo(claude.Executable)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = workingDirectory,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        ToolProcess.Prepare(psi, ToolKind.ClaudeCli);   // ohne Shell, Umgebung nur aus ChildEnvironment.ForTool (Kopf)

        var run = await ToolProcessRunner.RunAsync(psi, timeout, ClaudeCliArgs.MaxOutputBytes, ReadBlockBytes, name, log.Warn, ct)
            .ConfigureAwait(false);
        switch (run.Outcome)
        {
            case ToolRunOutcome.Exited:
                return new ClaudeCliRun(ClaudeCliOutcome.Exited, run.ExitCode, run.StdOut);
            case ToolRunOutcome.TimedOut:
                return new ClaudeCliRun(ClaudeCliOutcome.TimedOut, -1, "");
            case ToolRunOutcome.TooLarge:
                return new ClaudeCliRun(ClaudeCliOutcome.TooLarge, -1, "");
            case ToolRunOutcome.StartFailed:
                log.Warn($"{name}: nicht gestartet ({ToolProcess.DescribeStartError(run.Error!.SourceException)}).");
                return new ClaudeCliRun(ClaudeCliOutcome.StartFailed, -1, "");
            default:   // ReadFailed: der Baum ist beendet (Läufer); anders als bei git kein Weiterwerfen (Kopf)
                log.Warn($"{name}: Ausgabe nicht gelesen ({run.Error?.SourceException.GetType().Name}).");
                return new ClaudeCliRun(ClaudeCliOutcome.StartFailed, -1, "");
        }
    }

    /// <summary>Ausgang fürs Protokoll (nie Ausgaben): „beendet, Exit n“, „Zeitlimit n s, …“, „Ausgabe über 1 MiB, …“,
    /// „nicht gestartet“, „nicht verfügbar“.</summary>
    public static string Describe(ClaudeCliRun run, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.Outcome switch
        {
            ClaudeCliOutcome.Exited => $"beendet, Exit {run.ExitCode}",
            ClaudeCliOutcome.TimedOut => $"Zeitlimit {timeout.TotalSeconds:0} s, Prozessbaum beendet",
            ClaudeCliOutcome.TooLarge => $"Ausgabe über {ClaudeCliArgs.MaxOutputBytes / (1024 * 1024)} MiB, Prozessbaum beendet",   // de: Protokoll
            ClaudeCliOutcome.StartFailed => "nicht gestartet",   // de: Protokoll
            _ => "nicht verfügbar",   // de: Protokoll
        };
    }
}
