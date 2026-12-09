// ToolFormat.cs – Kurzzeile und aufklappbare Details eines Tool-Aufrufs
// Zweck: Portiert Get-ToolSummary/Get-ToolDetail aus der PowerShell-Version
//        (legacy/agent-panes/viewer/agent-viewer.ps1): Bash zeigt den Befehl, Write den
//        Inhalt, Edit alt/neu, sonst die Parameter.
// Stand: 2026-12-06
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Agents;

public enum DetailStyle { None, Command, Content }

public static class ToolFormat
{
    public const int MaxDetailChars = 6000;

    private static readonly string[] SummaryKeys =
        ["description", "command", "file_path", "path", "pattern", "url", "query", "prompt", "to"];

    public static string Summary(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return string.Empty;
        foreach (var key in SummaryKeys)
        {
            var v = input.Str(key);
            if (!string.IsNullOrWhiteSpace(v)) return TextUtil.Flatten(v);
        }
        return string.Empty;
    }

    public static (string Text, DetailStyle Style) Detail(string toolName, JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return (string.Empty, DetailStyle.None);

        var command = input.Str("command");
        if (command is not null) return (command, DetailStyle.Command);

        if (toolName == "Write" && input.Str("content") is { } content) return (Cap(content), DetailStyle.Content);

        if (input.Str("old_string") is { } oldS && input.Str("new_string") is { } newS)
            return (Cap($"{FileTexts.Current.EditOld}\n{oldS}\n{FileTexts.Current.EditNew}\n{newS}"), DetailStyle.Content);

        if (input.TryGet("edits", out var edits) && edits.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var e in edits.EnumerateArray())
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(FileTexts.Current.EditOld).Append('\n').Append(e.Str("old_string")).Append('\n').Append(FileTexts.Current.EditNew).Append('\n').Append(e.Str("new_string"));
            }
            return (Cap(sb.ToString()), DetailStyle.Content);
        }

        // Namen ersetzend: JsonProperty.Name wirft bei einem einsamen Ersatzzeichen.
        var props = input.EnumerateObject().Select(p => (Name: p.NameOrReplacement(), p.Value))
            .Where(p => p.Name != "description").ToList();
        if (props.Count <= 1) return (string.Empty, DetailStyle.None);
        var text = string.Join("\n", props.Select(p => $"{p.Name}: {Json.Compact(p.Value)}"));
        return (Cap(text, " …"), DetailStyle.Content);
    }

    /// <summary>Werkzeuge, die Arbeit delegieren oder Nachrichten senden (eigene Farbe in der UI).</summary>
    public static bool IsDelegation(string toolName) =>
        toolName is "Agent" or "Task" or "SendMessage" or "Workflow";

    private static string Cap(string s, string? marker = null) =>
        TextUtil.Truncate(s, MaxDetailChars, marker);
}
