// AutoTaskRules.cs – Vorschlag von Regeln für --allowedTools aus einer Ablehnung („Werkzeug abgelehnt“)
// Stand: 2026-12-13
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Regeln zu einer Ablehnung: <c>Rules</c> (auch leer), ob der Befehl irgendwo den Ordner wechselt und die Ziele
/// dieser Wechsel (soweit erkennbar).</summary>
public sealed record AutoTaskRuleAdvice(IReadOnlyList<string> Rules, bool FolderChange, IReadOnlyList<string> FolderTargets)
{
    public IReadOnlyList<string> Broad { get; init; } = [];
}

public static class AutoTaskRules
{
    /// <summary>Höchstens so viele Regeln je Ablehnung; das Formular nimmt höchstens <see cref="AutoTask.MaxRules"/>.</summary>
    public const int MaxRulesPerDenial = 20;

    /// <summary>Regeln, die die Ablehnung <paramref name="denial"/> künftig erlauben (Regeln im Kopf der Datei).</summary>
    public static AutoTaskRuleAdvice For(AutoTaskDenial denial)
    {
        var advice = Narrow(denial);
        var broad = BroadFor(denial);
        return broad is null || advice.Rules.Contains(broad) ? advice : advice with { Broad = [broad] };
    }

    private static string? BroadFor(AutoTaskDenial denial)
    {
        var tool = denial.Tool;
        if (tool is "Bash" or "PowerShell") return tool;
        if (tool == "WebFetch") return AutoTaskOutputReader.FirstWord(denial.Detail) is null ? null : "WebFetch";
        if (!tool.StartsWith("mcp__", StringComparison.Ordinal)) return null;
        var last = tool.LastIndexOf("__", StringComparison.Ordinal);
        return last > 5 ? tool[..last] + "__*" : null;
    }

    private static AutoTaskRuleAdvice Narrow(AutoTaskDenial denial)
    {
        ArgumentNullException.ThrowIfNull(denial);
        AutoTaskShell? shell = denial.Tool switch
        {
            "Bash" => AutoTaskShell.Bash,
            "PowerShell" => AutoTaskShell.PowerShell,
            _ => null,
        };
        if (shell is { } s && !string.IsNullOrWhiteSpace(denial.Command))
        {
            var analysis = AutoTaskCommandParser.Analyze(s, denial.Command, denial.CommandTruncated);
            // mehr als MaxRulesPerDenial Regeln gelten als „keine sichere Regel“ (lieber kein Vorschlag als ein falscher).
            if (analysis.Rules.Count > MaxRulesPerDenial) return new AutoTaskRuleAdvice([], analysis.FolderChange, analysis.FolderTargets);
            return new AutoTaskRuleAdvice(analysis.Rules, analysis.FolderChange, analysis.FolderTargets);
        }
        var word = AutoTaskOutputReader.FirstWord(denial.Detail);
        if (shell is { } sh && word is not null)
        {
            return AutoTaskCommandParser.IsFolderChange(sh, word)
                ? new AutoTaskRuleAdvice([], true, [])
                : new AutoTaskRuleAdvice([$"{denial.Tool}({word} *)"], false, []);
        }
        var rule = denial.Tool == "WebFetch" && word is not null ? $"WebFetch(domain:{word})" : denial.Tool;
        return new AutoTaskRuleAdvice([rule], false, []);
    }
}
