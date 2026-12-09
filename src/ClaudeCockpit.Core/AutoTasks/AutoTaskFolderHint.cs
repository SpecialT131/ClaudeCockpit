// AutoTaskFolderHint.cs – Hinweistext für die Hauptsitzung, wenn Claude Code in einem Lauf Ordnerwechsel abgelehnt hat
// Stand: 2026-12-02
using System.Globalization;
using System.Text;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.AutoTasks;

public static class AutoTaskFolderHint
{
    /// <summary>Befehle im Hinweis (weitere als „… und n weitere“).</summary>
    public const int MaxCommands = 5;

    /// <summary>Längster Befehl im Hinweis und in der Ansicht (Zeichen samt „…“).</summary>
    public const int CommandMax = 300;

    private const int MaxTargets = 5;
    private const int NameChars = 300;

    private const string Why =
        "Warum keine Regel hilft: Läufe automatischer Aufgaben haben niemanden, der eine Rückfrage beantwortet. Einen Befehl, der den Ordner wechselt und danach schreibt oder git aufruft, lässt Claude Code dort ohne Rückfrage nicht zu, und keine Regel unter „Erlaubte Werkzeuge“ ändert das – auch nicht Bash(cd *).";

    private const string PleaseChange =
        "Bitte passe den Auftrag der Aufgabe an (Server cockpit-aufgaben, Werkzeug update_task, Feld prompt; ohne den Server ändert der Nutzer den Auftrag im Cockpit mit „Bearbeiten“ – dann gib ihm den neuen Auftrag als Text) und nimm diese Anweisung auf:\n"
        + "„Benutze in Bash- und PowerShell-Befehlen nie cd, pushd oder Set-Location, auch nicht mit && oder in Klammern. Gib Pfade vollständig oder relativ zum Arbeitsordner an, z. B. mkdir \"sub/neu\", git -C \"sub\" status, npm --prefix \"sub\" test, Get-ChildItem -LiteralPath \"sub\". Dateien in anderen Ordnern liest du mit dem Werkzeug Read und vollem Pfad.“";

    private const string AllowedByUser =
        "- Erlaubte Werkzeuge, Freigabemodus und Ordner der Aufgabe ändert nur der Nutzer im Cockpit. Nenne ihm die Regeln, die die neuen Befehle brauchen – einzeln und eng, z. B. Bash(mkdir *). git -C braucht Bash(git *); Bash(git status *) passt nicht auf git -C \"sub\" status. Keine Regel Bash(cd *): Sie ist nie nötig und hilft nicht.";

    private const string RightsLine =
        "- Die Aufgabe hat erlaubte Werkzeuge oder einen eigenen Freigabemodus: Nach deiner Änderung pausiert das Cockpit sie, bis der Nutzer sie im Cockpit prüft und aktiviert. Sag ihm das.";

    /// <summary>Hinweis für die Hauptsitzung; null ohne Ordnerwechsel in <paramref name="denials"/>.
    /// <paramref name="task"/> null = Aufgabe nicht mehr lesbar.</summary>
    public static string? Build(string taskId, AutoTask? task, DateTimeOffset? started, TimeZoneInfo zone, IReadOnlyList<AutoTaskDenial> denials)
    {
        ArgumentNullException.ThrowIfNull(taskId);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(denials);
        var changes = new List<(AutoTaskDenial Denial, AutoTaskRuleAdvice Advice)>();
        foreach (var denial in denials)
        {
            if (denial is null) continue;
            var advice = AutoTaskRules.For(denial);
            if (advice.FolderChange) changes.Add((denial, advice));
        }
        if (changes.Count == 0) return null;

        var when = started is { } s
            ? "Lauf vom " + TimeZoneInfo.ConvertTime(s, zone).ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture)
            : "Lauf ohne Startzeit";
        var id = TextUtil.CleanLine(taskId, NameChars);
        var folder = task is null ? null : TextUtil.CleanLine(task.Folder, NameChars);
        var text = new StringBuilder();
        text.Append(task is null
                ? $"Hinweis aus dem Claude Cockpit zu einer automatischen Aufgabe (Kennung {id}), {when}."
                : $"Hinweis aus dem Claude Cockpit zur automatischen Aufgabe „{TextUtil.CleanLine(task.Name, NameChars)}“ (Kennung {id}, Ordner {folder}), {when}.")
            .Append("\n\n")
            .Append("Claude Code hat in diesem Lauf diese Befehle abgelehnt. Sie wechseln mit cd, pushd oder Set-Location den Ordner:");
        foreach (var (denial, _) in changes.Take(MaxCommands))
            text.Append("\n- ").Append(TextUtil.CleanLine(denial.Tool, NameChars)).Append(": ")
                .Append(CleanCommand(denial.Command ?? denial.Detail ?? "", CommandMax, " ↵ ", trim: true));
        if (changes.Count > MaxCommands) text.Append("\n- … und ").Append(changes.Count - MaxCommands).Append(" weitere");
        text.Append("\n\n").Append(Why).Append("\n\n").Append(PleaseChange).Append("\n\n").Append("Dazu:\n").Append(AllowedByUser);
        text.Append("\n- Liegt die Arbeit in einem anderen Ordner als ").Append(task is null ? "dem Ordner der Aufgabe" : folder)
            .Append(", ist es besser, den Ordner der Aufgabe dorthin zu setzen: Schreiben außerhalb des Ordners der Aufgabe lässt keine Regel zu. Lesen dort geht mit dem Werkzeug Read und einer Regel wie Read(//c/Pfad/**).");

        if (task is not null)
        {
            var outside = new List<string>();
            foreach (var (target, shell) in changes.SelectMany(c => c.Advice.FolderTargets.Select(t => (Target: t, Shell: ShellOf(c.Denial)))).Distinct())
            {
                if (outside.Count >= MaxTargets) break;
                if (PlaceOf(task.Folder, target, shell) != Place.Outside) continue;
                var shown = TextUtil.CleanLine(target, NameChars);
                outside.Add(ReadRule(target, shell) is { } rule ? $"{shown} (zum Lesen: {rule})" : shown);
            }
            if (outside.Count > 0)
                text.Append("\n- Diese Befehle wechseln in Ordner außerhalb von ").Append(folder).Append(": ").Append(string.Join("; ", outside));
            if (task.HasRights) text.Append('\n').Append(RightsLine);
        }
        return text.ToString();
    }

    /// <summary>Befehl für die Anzeige: CRLF und CR → LF, jedes Zeilenende als <paramref name="newline"/>, andere Steuerzeichen
    /// (auch Tab) als Leerzeichen, höchstens <paramref name="max"/> Zeichen samt „…“ (kein Ersatzpaar zerschnitten).</summary>
    internal static string CleanCommand(string command, int max, string newline, bool trim = false)
    {
        var sb = new StringBuilder(Math.Min(command.Length, max * 2));
        for (var i = 0; i < command.Length && sb.Length <= max * 2; i++)
        {
            var c = command[i];
            if (c == '\r')
            {
                if (i + 1 < command.Length && command[i + 1] == '\n') i++;
                sb.Append(newline);
            }
            else if (c == '\n') sb.Append(newline);
            else if (char.IsControl(c) || c is '\u2028' or '\u2029') sb.Append(' ');
            else sb.Append(c);
        }
        var text = trim ? sb.ToString().Trim() : sb.ToString();
        if (text.Length <= max) return text;
        var cut = max - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut] + "…";
    }

    private static AutoTaskShell ShellOf(AutoTaskDenial d) => d.Tool == "PowerShell" ? AutoTaskShell.PowerShell : AutoTaskShell.Bash;

    internal enum Place { Inside, Outside, Unknown }

    /// <summary>Liegt das Ziel eines Ordnerwechsels im Ordner der Aufgabe? Rein textlich (Regeln im Kopf der Datei).</summary>
    internal static Place PlaceOf(string? taskFolder, string target, AutoTaskShell shell = AutoTaskShell.Bash)
    {
        if (taskFolder is null || string.IsNullOrWhiteSpace(target)) return Place.Unknown;
        var t = target.Trim();
        if (t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal) || t[0] is '~' or '$' or '%')
            return Place.Unknown;
        var abs = Absolute(t, shell);
        if (abs is null)
        {
            if (t[0] is '/' or '\\') return Place.Unknown;
            if (t.Length >= 2 && char.IsAsciiLetter(t[0]) && t[1] == ':') return Place.Unknown;   // Laufwerk ohne Pfad
            return t.Split('/', '\\').Contains("..") ? Place.Unknown : Place.Inside;
        }
        if (Absolute(taskFolder.Trim(), AutoTaskShell.PowerShell) is not { } folderAbs) return Place.Unknown;
        string folder, full;
        try
        {
            folder = Path.GetFullPath(folderAbs).TrimEnd('\\');
            full = Path.GetFullPath(abs).TrimEnd('\\');
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return Place.Unknown;
        }
        if (full.Equals(folder, StringComparison.OrdinalIgnoreCase) || full.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
            return Place.Inside;
        return Place.Outside;
    }

    /// <summary>„Read(//c/pfad/**)“ für ein absolutes Ziel, sonst null (auch bei Komma, Klammern, Platzhaltern, Steuerzeichen).</summary>
    internal static string? ReadRule(string target, AutoTaskShell shell = AutoTaskShell.Bash)
    {
        if (target is null || target.Any(char.IsControl) || target.IndexOfAny([',', '(', ')', '*', '?', '[', ']', '{', '}']) >= 0) return null;
        if (Absolute(target.Trim(), shell) is not { } abs) return null;
        string full;
        try
        {
            full = Path.GetFullPath(abs);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }
        // Laufwerkswurzel: die Regel gäbe das ganze Laufwerk frei.
        if (Path.GetPathRoot(full) is { } root && root.Length == full.Length) return null;
        var path = full.Replace('\\', '/').TrimEnd('/');
        return path.Length >= 2 && path[1] == ':' ? $"Read(//{char.ToLowerInvariant(path[0])}{path[2..]}/**)" : null;
    }

    /// <summary>Windows-Pfad aus „X:\…“, „X:/…“ oder „/x/…“; sonst null (relativ, UNC und andere Formen).</summary>
    private static string? Absolute(string t, AutoTaskShell shell)
    {
        if (shell != AutoTaskShell.PowerShell && t.Length >= 2 && t[0] == '/' && char.IsAsciiLetter(t[1]) && (t.Length == 2 || t[2] == '/'))
            return char.ToUpperInvariant(t[1]) + ":" + (t.Length == 2 ? "\\" : t[2..].Replace('/', '\\'));
        if (t.Length >= 3 && char.IsAsciiLetter(t[0]) && t[1] == ':' && (t[2] is '\\' or '/'))
            return t.Replace('/', '\\');
        return null;
    }
}
