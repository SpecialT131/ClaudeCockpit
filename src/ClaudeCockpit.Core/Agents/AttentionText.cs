// AttentionText.cs – Kurzform einer offenen Freigabe bzw. Frage
// Zweck: Eine Zeile mit höchstens 120 Zeichen für AttentionInfo.Summary und AttentionItem.Summary. Dieselbe Kurzform
//        dient als Schlüssel, der eine Freigabe (PermissionRequest, ohne tool_use_id – Doku hooks) ihrem Aufruf im
//        Protokoll zuordnet (gleicher Werkzeugname und gleiche Kurzform): Hook-Eingabe und tool_use.input ergeben
//        dieselbe Kurzform, weil beide hier gebildet werden.
// Stand: 2026-10-24
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Agents;

public static class AttentionText
{
    /// <summary>Höchstlänge der Kurzform einschließlich „…“.</summary>
    public const int MaxChars = 120;

    /// <summary>Kurzform der Eingabe eines Werkzeugs; ohne Eingabe (fehlend oder JSON <c>null</c>) „“. Wirft nie.</summary>
    public static string Summary(string? toolName, JsonElement? input)
    {
        if (input is not { } value || value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return string.Empty;
        if (value.ValueKind != JsonValueKind.Object) return Clip(Json.Compact(value));

        var text = toolName switch
        {
            "Bash" or "PowerShell" => FirstLineOrNull(value.TextOf("command")),
            "Edit" or "Write" or "Read" => value.TextOf("file_path"),
            "NotebookEdit" => value.TextOf("notebook_path"),
            "AskUserQuestion" => FirstQuestion(value),
            _ => null,
        };
        return Clip(text ?? FirstParameter(value));
    }

    private static string? FirstLineOrNull(string? s) => s is null ? null : TextUtil.FirstLine(s);

    /// <summary><c>questions[0].question</c>.</summary>
    private static string? FirstQuestion(JsonElement input)
    {
        if (!input.TryGet("questions", out var questions) || questions.ValueKind != JsonValueKind.Array) return null;
        foreach (var q in questions.EnumerateArray())
            return q.ValueKind == JsonValueKind.Object ? q.TextOf("question") : null;
        return null;
    }

    /// <summary>Wert des ersten Parameters: Text ersetzend, anderes kompakt; leeres Objekt → „“.</summary>
    private static string FirstParameter(JsonElement input)
    {
        foreach (var p in input.EnumerateObject())
            return Json.Compact(p.Value);
        return string.Empty;
    }

    /// <summary>Glätten (eine Zeile) und auf <see cref="MaxChars"/> einschließlich „…“ kürzen, nie mitten in einem
    /// Ersatzpaar (dann ein Zeichen weniger).</summary>
    private static string Clip(string s) => TextUtil.Clip(s, MaxChars);
}
