// AutoTaskLaunch.cs – Befehlszeile, Arbeitsordner und Umgebung eines Laufs einer automatischen Aufgabe (claude -p ohne Terminal)
// Stand: 2026-11-17
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Startplan eines Laufs.</summary>
/// <param name="Executable">gestartetes Programm (claude.exe oder der Prüf-Ersatz).</param>
/// <param name="Arguments">die Argumente aus <see cref="AutoTaskLaunch.Arguments"/>.</param>
/// <param name="CommandLine">Befehlszeile für <c>CreateProcessW</c> (Programm und Argumente, <see cref="WindowsCommandLine.Build"/>).</param>
/// <param name="WorkingDirectory">Ordner der Aufgabe, normalisiert nach <see cref="UrlPolicy.CheckLocalPath"/>.</param>
/// <param name="Environment">vollständige Umgebung für den Prozess.</param>
public sealed record AutoTaskLaunchPlan(
    string Executable,
    IReadOnlyList<string> Arguments,
    string CommandLine,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment);

public static class AutoTaskLaunch
{
    /// <summary>Längste Befehlszeile.</summary>
    public const int MaxCommandLine = 32000;

    /// <summary>Schaltet in einem Lauf Claudes Planungen ab.</summary>
    public const string DisableCronVariable = "CLAUDE_CODE_DISABLE_CRON";

    /// <summary>Reihenfolge der Felder für die Fehlermeldung von <see cref="Create"/> (die Reihenfolge von
    /// <see cref="AutoTask.Validate"/>); unbekannte Felder danach, ordinal sortiert.</summary>
    private static readonly string[] FieldOrder =
        ["name", "prompt", "folder", "schedule", "allowedTools", "model", "effort", "maxBudgetUsd", "maxMinutes"];

    /// <summary>Die Argumente eines Laufs nach dem Regelwortlaut (Kopf der Datei), ohne Prüfung der Aufgabe.</summary>
    public static IReadOnlyList<string> Arguments(AutoTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        List<string> args = ["-p", task.Prompt, "--output-format", "stream-json", "--verbose", "--permission-prompts", "none"];
        if (task.Model is { } model) args.AddRange(["--model", model]);
        if (task.Effort is { } effort) args.AddRange(["--effort", effort]);
        if (PermissionMode(task.Approval) is { } mode) args.AddRange(["--permission-mode", mode]);
        if (task.AllowedTools.Count > 0) args.AddRange(["--allowedTools", string.Join(',', task.AllowedTools)]);
        if (task.MaxBudgetUsd is { } budget) args.AddRange(["--max-budget-usd", budget.ToString(CultureInfo.InvariantCulture)]);
        return args.AsReadOnly();
    }

    /// <summary>Startplan eines Laufs oder <c>null</c> mit <paramref name="error"/> (Regeln und Texte im Kopf der Datei).
    /// <paramref name="directoryExists"/> bekommt den normalisierten Ordner; <paramref name="newGuid"/> wird ohne
    /// WT_SESSION nicht gebraucht und nur an <see cref="ChildEnvironment.Build"/> weitergegeben.</summary>
    public static AutoTaskLaunchPlan? Create(
        AutoTask task,
        ClaudeLaunch? claude,
        string? testClaude,
        IReadOnlyDictionary<string, string?> parentEnv,
        Func<Guid> newGuid,
        Func<string, bool> directoryExists,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(parentEnv);
        ArgumentNullException.ThrowIfNull(newGuid);
        ArgumentNullException.ThrowIfNull(directoryExists);

        var invalid = task.Validate();
        if (invalid.Count > 0)
        {
            var field = FieldOrder.FirstOrDefault(invalid.ContainsKey)
                ?? invalid.Keys.Order(StringComparer.Ordinal).First();
            error = $"Aufgabe ungültig: {field}: {invalid[field]}";
            return null;
        }

        var arguments = Arguments(task);
        if (arguments.Where((_, index) => index != 1).Any(a => AutoTask.ForbiddenWordIn(a) is not null))
        {
            error = "Aufgabe ungültig: verbotener Wert in der Befehlszeile";
            return null;
        }

        string executable;
        if (testClaude is not null)
        {
            if (string.IsNullOrWhiteSpace(testClaude)) { error = "claude.exe nicht gefunden"; return null; }
            if (!IsExe(testClaude)) { error = "Prüf-Programm muss eine .exe sein"; return null; }
            executable = testClaude;
        }
        else if (claude is null)
        {
            error = "claude.exe nicht gefunden";
            return null;
        }
        else if (claude.ViaCmd)
        {
            error = "claude.exe ist nur über cmd.exe erreichbar – automatische Aufgaben brauchen claude.exe";
            return null;
        }
        else
        {
            if (!IsExe(claude.Executable)) { error = "claude.exe nicht gefunden"; return null; }
            executable = claude.Executable;
        }

        if (UrlPolicy.CheckLocalPath(task.Folder) is not { } folder)
        {
            // Sicherung: Nach Validate nicht erreichbar, Validate lehnt denselben Fall als „folder“ ab.
            error = $"Ordner nicht erlaubt: {task.Folder}";
            return null;
        }
        if (!directoryExists(folder))
        {
            error = $"Ordner fehlt: {task.Folder}";
            return null;
        }

        var environment = new Dictionary<string, string>(
            ChildEnvironment.Build(parentEnv, emulateWindowsTerminal: false, newGuid), StringComparer.OrdinalIgnoreCase);
        environment.Remove(DisableCronVariable);   // auch eine geerbte andere Schreibweise
        environment[DisableCronVariable] = "1";

        var commandLine = WindowsCommandLine.Build(executable, arguments);
        if (commandLine.Length > MaxCommandLine)
        {
            error = $"Befehlszeile zu lang ({commandLine.Length} Zeichen, höchstens 32 000)";
            return null;
        }

        error = null;
        return new AutoTaskLaunchPlan(executable, arguments, commandLine, folder, environment.AsReadOnly());
    }

    /// <summary>nur ein Programm mit der Endung .exe (CreateProcessW startet .cmd und .bat über cmd.exe).</summary>
    private static bool IsExe(string path) => string.Equals(Path.GetExtension(path.Trim()), ".exe", StringComparison.OrdinalIgnoreCase);

    private static string? PermissionMode(ApprovalMode approval) => approval switch
    {
        ApprovalMode.Inherit => null,
        ApprovalMode.Default => "default",
        ApprovalMode.AcceptEdits => "acceptEdits",
        ApprovalMode.Auto => "auto",
        _ => throw new ArgumentOutOfRangeException(nameof(approval), approval, "Unbekannter Freigabemodus."),
    };
}
