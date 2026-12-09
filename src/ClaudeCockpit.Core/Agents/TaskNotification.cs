// TaskNotification.cs – eine Meldung <task-notification> aus dem Prompt eines UserPromptSubmit
// Zweck: Claude meldet das Ende einer Runde eines Hintergrund-Agenten oder eines Workflows als Text im Prompt. Form aus echten Protokollen: ein Block
//        <task-notification> … </task-notification>, darin je Zeile ein Tag (task-id, tool-use-id, output-file,
//        status, summary, note, result, usage; selten nur task-type und summary), davor manchmal ein Vorspann
//        „[SYSTEM NOTIFICATION - NOT USER INPUT]“ mit drei Zeilen Erklärtext und einer Leerzeile. Claude maskiert &, <, >
//        in den Texten; entmaskiert werden &amp; &lt; &gt; &quot; &apos;. Undokumentiert, deshalb tolerant: unbekannte
//        Tags überlesen, fehlende vertragen, ein Block ohne schließendes Tag ist keine Meldung.
// Stand: 2026-10-24
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Agents;

/// <param name="TaskId">Kennung der Aufgabe; bei Agenten die <c>agentId</c>, bei Workflows die <c>taskId</c>.</param>
/// <param name="ToolUseId">Kennung des Aufrufs, der die Runde begann.</param>
/// <param name="Status">Gemessen: <c>completed</c>, <c>failed</c>, <c>stopped</c>, <c>killed</c>.</param>
public sealed partial record TaskNotification(string? TaskId, string? ToolUseId, string? Status, string? Summary, string? Result, string? TaskType)
{
    private const string OpenTag = "<task-notification>";
    /// <summary>Erste Zeile des Vorspanns, den Claude manchen Meldungen voranstellt (Kopf).</summary>
    private const string Preface = "[SYSTEM NOTIFICATION - NOT USER INPUT]";

    public bool IsCompleted => Status == "completed";

    /// <summary>Die vollständigen Blöcke einer Meldung von Claude in ihrer Reihenfolge: der erste am Anfang des Prompts
    /// (bzw. nach dem Vorspann), dazu die direkt folgenden (Kopf, „Nur echte Meldungen“). Jeder Block ergibt eine Meldung,
    /// auch einer ohne bekannte Tags (dann alle Felder <c>null</c>). Werte getrimmt und entmaskiert; leer →
    /// <c>null</c>. Wirft nie.</summary>
    public static IReadOnlyList<TaskNotification> ParseAll(string? prompt)
    {
        if (string.IsNullOrEmpty(prompt) || !prompt.Contains(OpenTag, StringComparison.Ordinal)) return [];
        var position = FirstBlockStart(prompt);
        if (position < 0) return [];
        var result = new List<TaskNotification>();
        var pattern = BlockPattern();
        while (position < prompt.Length && pattern.Match(prompt, position) is { Success: true } block)
        {
            var body = block.Groups[1].Value;
            result.Add(new TaskNotification(
                TaskId: Field(body, "task-id"),
                ToolUseId: Field(body, "tool-use-id"),
                Status: Field(body, "status"),
                Summary: Field(body, "summary"),
                Result: Field(body, "result"),
                TaskType: Field(body, "task-type")));
            position = SkipWhiteSpace(prompt, block.Index + block.Length);
        }
        return result;
    }

    /// <summary>Stelle des ersten Blocks einer Meldung von Claude; −1, wenn der Prompt keine ist: nach führendem Leerraum
    /// der Block selbst oder der Vorspann, nach dessen Erklärtext der Block am Anfang einer Zeile steht (davor höchstens
    /// Leerzeichen und Tabulatoren).</summary>
    private static int FirstBlockStart(string prompt)
    {
        var start = SkipWhiteSpace(prompt, 0);
        if (string.CompareOrdinal(prompt, start, OpenTag, 0, OpenTag.Length) == 0) return start;
        if (string.CompareOrdinal(prompt, start, Preface, 0, Preface.Length) != 0) return -1;
        var block = prompt.IndexOf(OpenTag, start + Preface.Length, StringComparison.Ordinal);
        if (block < 0) return -1;
        var lineStart = block;
        while (lineStart > 0 && prompt[lineStart - 1] is ' ' or '\t') lineStart--;
        return lineStart > start + Preface.Length && prompt[lineStart - 1] is '\n' or '\r' ? block : -1;
    }

    private static int SkipWhiteSpace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        return index;
    }

    private static string? Field(string body, string tag)
    {
        var start = body.IndexOf($"<{tag}>", StringComparison.Ordinal);
        if (start < 0) return null;
        start += tag.Length + 2;
        var end = body.IndexOf($"</{tag}>", start, StringComparison.Ordinal);
        if (end < 0) return null;
        var value = Unescape(body[start..end]).Trim();
        return value.Length == 0 ? null : value;
    }

    /// <summary>Ein Durchgang, damit „&amp;lt;“ der Text „&lt;“ bleibt; unbekannte Entitäten bleiben stehen.</summary>
    private static string Unescape(string text) =>
        text.Contains('&') ? EntityPattern().Replace(text, m => m.Groups[1].Value switch
        {
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            _ => "'",
        }) : text;

    /// <summary>Ein Block genau an der Startstelle (<c>\G</c> mit <see cref="Regex.Match(string, int)"/>); sein Inhalt
    /// enthält kein weiteres öffnendes Tag, damit ein Block ohne schließendes Tag den nächsten nicht verschluckt.</summary>
    [GeneratedRegex(@"\G<task-notification>((?:(?!<task-notification>).)*?)</task-notification>",
                    RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex BlockPattern();

    [GeneratedRegex(@"&(amp|lt|gt|quot|apos);", RegexOptions.CultureInvariant)]
    private static partial Regex EntityPattern();
}
