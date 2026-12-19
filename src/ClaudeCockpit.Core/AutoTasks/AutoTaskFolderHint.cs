// AutoTaskFolderHint.cs – Hinweistext für die Hauptsitzung, wenn Claude Code in einem Lauf Ordnerwechsel abgelehnt hat
// Stand: 2026-12-18
using System.Text;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

public static class AutoTaskFolderHint
{
    /// <summary>Befehle im Hinweis (weitere als „… und n weitere“).</summary>
    public const int MaxCommands = 5;

    /// <summary>Längster Befehl im Hinweis und in der Ansicht (Zeichen samt „…“).</summary>
    public const int CommandMax = 300;

    private const int MaxTargets = 5;
    private const int NameChars = 300;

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

        var t = TaskTexts.Current;
        var when = started is { } s ? t.HintRunAt(TimeZoneInfo.ConvertTime(s, zone).DateTime) : t.HintNoStart;
        var id = TextUtil.CleanLine(taskId, NameChars);
        var folder = task is null ? null : TextUtil.CleanLine(task.Folder, NameChars);
        var text = new StringBuilder();
        text.Append(task is null
                ? t.HintHeadNoTask(id, when)
                : t.HintHead(TextUtil.CleanLine(task.Name, NameChars), id, folder!, when))
            .Append("\n\n")
            .Append(t.HintIntro);
        foreach (var (denial, _) in changes.Take(MaxCommands))
            text.Append("\n- ").Append(TextUtil.CleanLine(denial.Tool, NameChars)).Append(": ")
                .Append(CleanCommand(denial.Command ?? denial.Detail ?? "", CommandMax, " ↵ ", trim: true));
        if (changes.Count > MaxCommands) text.Append("\n- ").Append(t.HintMore(changes.Count - MaxCommands));
        text.Append("\n\n").Append(t.HintWhy).Append("\n\n").Append(t.HintPleaseChange).Append("\n\n").Append(t.HintAlso).Append('\n').Append(t.HintAllowedByUser);
        text.Append('\n').Append(t.HintOtherFolder(task is null ? t.HintTaskFolder : folder!));

        if (task is not null)
        {
            var outside = new List<string>();
            foreach (var (target, shell) in changes.SelectMany(c => c.Advice.FolderTargets.Select(t => (Target: t, Shell: ShellOf(c.Denial)))).Distinct())
            {
                if (outside.Count >= MaxTargets) break;
                if (PlaceOf(task.Folder, target, shell) != Place.Outside) continue;
                var shown = TextUtil.CleanLine(target, NameChars);
                outside.Add(ReadRule(target, shell) is { } rule ? t.HintReadRule(shown, rule) : shown);
            }
            if (outside.Count > 0)
                text.Append('\n').Append(t.HintOutside(folder!, string.Join("; ", outside)));
            if (task.HasRights) text.Append('\n').Append(t.HintRights);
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
