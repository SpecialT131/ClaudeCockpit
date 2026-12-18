// UpdateReopen.cs – reine Regeln zum Planen und Wiederöffnen der Fenster nach einem Update
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Update;

public static class UpdateReopen
{
    /// <summary><c>‹pid›-‹startedMs›</c>, der Name der Statusdatei ohne <c>.json</c>.</summary>
    public static string KeyOf(int pid, long startedMs)
        => CockpitStatusPaths.FileName(pid, startedMs)[..^".json".Length];

    /// <summary>Ein Eintrag je lebender Statusdatei (Kopf); Lage, Prüf-Optionen und <c>Completed</c> setzt später das Fenster.</summary>
    public static UpdateRestoreFile Plan(IReadOnlyList<CockpitStatus> living, IReadOnlyList<string> triggerTestArgs)
    {
        ArgumentNullException.ThrowIfNull(living);
        ArgumentNullException.ThrowIfNull(triggerTestArgs);
        var entries = new List<UpdateRestoreEntry>(living.Count);
        foreach (var s in living)
        {
            var ended = string.Equals(s.State, CockpitStates.Ended, StringComparison.Ordinal);
            var claudeArgs = s.ClaudeArgs == true;
            var key = KeyOf(s.Pid, s.Started);
            if (string.Equals(s.Kind, CockpitStatusKinds.Central, StringComparison.Ordinal))
                entries.Add(new UpdateRestoreEntry(key, UpdateRestoreKind.Central, s.Cwd, Ended: ended, ClaudeArgs: claudeArgs));
            else if (s.AttachedTo is { Length: > 0 } job)
                entries.Add(new UpdateRestoreEntry(key, UpdateRestoreKind.Attach, s.Cwd, AttachJob: job, Ended: ended, ClaudeArgs: claudeArgs));
            else
                entries.Add(new UpdateRestoreEntry(key, UpdateRestoreKind.Session, s.Cwd,
                    HandoffArguments.IsSessionId(s.SessionId) ? s.SessionId : null, Ended: ended, ClaudeArgs: claudeArgs));
        }
        return new UpdateRestoreFile(entries.AsReadOnly(), triggerTestArgs);
    }

    /// <summary>Der Eintrag mit der Lage und den Prüf-Optionen des schließenden Fensters, <c>Completed</c> = true.</summary>
    public static UpdateRestoreEntry Complete(UpdateRestoreEntry entry, WindowPlacement? placement, PixelRect? frame,
        IReadOnlyList<string> testArgs)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(testArgs);
        return entry with { Placement = placement, Frame = frame, TestArgs = testArgs, Completed = true };
    }

    /// <summary>Die Liste nach dem Schließen des eigenen Fensters: der Eintrag mit <see cref="KeyOf"/> von <paramref name="own"/> wird ergänzt (<see cref="Complete"/>);
    /// fehlt er, hängt der Eintrag aus <see cref="Plan"/> an. Nie ein zweiter Eintrag mit demselben Schlüssel; <paramref name="current"/>
    /// = null (keine Datei): eine neue Liste ohne Prüf-Optionen des Auslösers.</summary>
    public static UpdateRestoreFile CompleteOwn(UpdateRestoreFile? current, CockpitStatus own, WindowPlacement? placement, PixelRect? frame,
        IReadOnlyList<string> testArgs)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(testArgs);
        var key = KeyOf(own.Pid, own.Started);
        var trigger = current?.TriggerTestArgs ?? [];
        var entries = new List<UpdateRestoreEntry>(current?.Entries ?? []);
        var found = false;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!string.Equals(entries[i].Key, key, StringComparison.Ordinal)) continue;
            entries[i] = Complete(entries[i], placement, frame, testArgs);
            found = true;
        }
        if (!found)
            entries.Add(Complete(Plan([own], trigger).Entries[0], placement, frame, testArgs));
        return new UpdateRestoreFile(entries.AsReadOnly(), trigger);
    }

    /// <summary>Ob <paramref name="args"/> nur Prüf-Optionen sind (Kopf): <see cref="LaunchOptions.Parse"/> ohne Fehler, keine
    /// Claude-Argumente, keine Option ohne Prüf-Bedeutung (Ordner, Rahmen, Lage, Zentrale, Merker) außer
    /// <see cref="LaunchOptions.LanguageOption"/>, jedes Element eine Option oder der Wert der Option davor.</summary>
    public static bool AreTestArgsSafe(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        LaunchOptions parsed;
        try
        {
            parsed = LaunchOptions.Parse(args, Path.GetTempPath());
        }
        catch (LaunchOptionsException)
        {
            return false;
        }
        if (parsed.ClaudeArgs.Count > 0) return false;
        if (parsed.Central || parsed.PickFolder || parsed.CwdGiven || parsed.FromStart || parsed.UnregisterNotifications
            || parsed.Frame is not null || parsed.Window is not null) return false;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i].StartsWith("--cockpit-", StringComparison.Ordinal)) continue;
            if (i == 0 || !args[i - 1].StartsWith("--cockpit-", StringComparison.Ordinal) || args[i - 1].Contains('=')) return false;
        }
        return true;
    }

    /// <summary>Argumente des neuen Prozesses oder null, wenn das Fenster nicht wieder geöffnet wird (Kopf).</summary>
    public static IReadOnlyList<string>? Arguments(UpdateRestoreEntry entry, IReadOnlyList<string> triggerTestArgs)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(triggerTestArgs);
        if (entry.Ended) return null;
        if (entry.Kind == UpdateRestoreKind.Start) return entry.StartArgs;
        if (entry.Kind != UpdateRestoreKind.Central && (string.IsNullOrEmpty(entry.Cwd) || !Path.IsPathFullyQualified(entry.Cwd)))
            return null;

        var testArgs = entry.Completed && entry.TestArgs is { } own ? own : triggerTestArgs;
        if (!AreTestArgsSafe(testArgs)) return null;
        LaunchOptions current;
        try
        {
            current = LaunchOptions.Parse(testArgs, entry.Cwd is { Length: > 0 } cwd && Path.IsPathFullyQualified(cwd) ? cwd : Path.GetTempPath());
        }
        catch (LaunchOptionsException)
        {
            return null;
        }

        try
        {
            var window = entry.Frame is null ? entry.Placement : null;
            return entry.Kind switch
            {
                UpdateRestoreKind.Session => HandoffArguments.Build(entry.Cwd!, false, current,
                    HandoffArguments.IsSessionId(entry.SessionId) ? entry.SessionId : null, entry.Frame, window),
                UpdateRestoreKind.Attach when entry.AttachJob is not null
                    => HandoffArguments.BuildAttach(current, entry.Cwd!, entry.AttachJob, entry.Frame, window),
                UpdateRestoreKind.Central => HandoffArguments.BuildCentral(current, pickFolder: false),
                _ => null,
            };
        }
        catch (ArgumentException)
        {
            return null;   // ungültige Kennung oder Lage in einer beschädigten Datei
        }
    }

    /// <summary>Arbeitsverzeichnis des neuen Prozesses: bei <see cref="UpdateRestoreKind.Start"/> der Ordner des Eintrags (ist er
    /// kein vorhandener Ordner, <paramref name="programDirectory"/>), sonst <see cref="HandoffArguments.ProcessDirectory"/>.</summary>
    public static string WorkingDirectory(UpdateRestoreEntry entry, IReadOnlyList<string> args, string programDirectory)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(args);
        if (entry.Kind == UpdateRestoreKind.Start)
            return !string.IsNullOrEmpty(entry.Cwd) && Path.IsPathFullyQualified(entry.Cwd) && Directory.Exists(entry.Cwd)
                ? entry.Cwd
                : programDirectory;
        return HandoffArguments.ProcessDirectory(args, programDirectory);
    }

    /// <summary>Alle Nicht-Zentralen in Reihenfolge der Datei, danach höchstens eine Zentrale (die erste).</summary>
    public static IReadOnlyList<UpdateRestoreEntry> Order(IReadOnlyList<UpdateRestoreEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var ordered = entries.Where(e => e.Kind != UpdateRestoreKind.Central).ToList();
        if (entries.FirstOrDefault(e => e.Kind == UpdateRestoreKind.Central) is { } central) ordered.Add(central);
        return ordered.AsReadOnly();
    }
}
