// ClearLoaderSearch.cs – Suche nach einem SessionStart-Hook, der nach /clear den Übergabebericht lädt („Lader“)
// Zweck: Unendlich-Sitzung: Das Cockpit meldet, ob ein Lader vorhanden ist. Gesucht wird nur lesend in
//        Claudes Einstellungsdateien in der Reihenfolge von StatusLineSources: <cwd>\.claude\settings.local.json
//        („local“), <cwd>\.claude\settings.json („project“), <ClaudeHome>\settings.json („user“); ohne Managed und ohne
//        Flag-Datei. Gezählt werden nur Gruppen unter hooks.SessionStart mit mindestens einem Hook, deren Matcher auf
//        „clear“ trifft. Kaputtes oder fehlendes JSON = kein Treffer, nie ein Wurf; die Suche schreibt nie etwas
//        (Unverrückbare Regel: Claudes Dateien nie verändern).
//        Matcher-Regel (https://code.claude.com/docs/en/hooks, „Matcher patterns“, abgerufen 2026-12-10): „"*", "" oder
//        weggelassen = alle Vorkommen“; „nur Buchstaben, Ziffern, _, -, Leerzeichen, , und |“ = genaue Zeichenkette oder
//        Liste genauer Zeichenketten, getrennt durch | oder , mit Leerraum drumherum; „jedes andere Zeichen“ = JavaScript-
//        Ausdruck, ungeankert (RegExp.prototype.test trifft irgendwo im Wert: „Edit.*“ trifft auch „NotebookEdit“).
//        SessionStart-Werte: startup, resume, clear, compact, fork. Die Doku nennt die Groß-/Kleinschreibung nicht:
//        **Annahme** genau (wie JavaScript-Standard und Vergleich der genauen Zeichenkette). **Annahme:** „Buchstabe“
//        heißt ASCII; ein .NET-Ausdruck verhält sich für einfache Muster wie der JavaScript-Ausdruck; ein ungültiger
//        Ausdruck trifft nie.
// Stand: 2026-12-10
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.SessionSwitch;

/// <param name="ClaudeHome">Claudes Nutzerordner (von außen bestimmt).</param>
/// <param name="WorkingDirectory">Arbeitsordner der Sitzung.</param>
public sealed record ClearLoaderInputs(string ClaudeHome, string WorkingDirectory);

public static class ClearLoaderSearch
{
    private const string Clear = "clear";

    /// <summary>„local“, „project“, „user“ für die höchste Ebene mit einem Lader, sonst <c>null</c>. Liest nur.</summary>
    public static string? Find(ClearLoaderInputs inputs, Func<string, string?> readFile)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(readFile);
        if (HasLoader(Path.Combine(inputs.WorkingDirectory, ".claude", "settings.local.json"), readFile)) return "local";
        if (HasLoader(Path.Combine(inputs.WorkingDirectory, ".claude", "settings.json"), readFile)) return "project";
        if (HasLoader(Path.Combine(inputs.ClaudeHome, "settings.json"), readFile)) return "user";
        return null;
    }

    private static bool HasLoader(string path, Func<string, string?> readFile)
    {
        try
        {
            var root = StatusLineSources.ParseFile(path, readFile);
            if (root?["hooks"] is not JsonObject hooks || hooks["SessionStart"] is not JsonArray groups) return false;
            foreach (var node in groups)
            {
                if (node is not JsonObject group) continue;
                if (group["hooks"] is not JsonArray { Count: > 0 }) continue;
                string? matcher = null;
                if (group.TryGetPropertyValue("matcher", out var m) && m is not null)
                {
                    if (m is JsonValue v && v.TryGetValue<string>(out var s)) matcher = s;
                    else continue; // kein Text: trifft nicht
                }
                if (MatchesClear(matcher)) return true;
            }
            return false;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Trifft der Matcher einer SessionStart-Gruppe auf den Wert „clear“ (Regel im Kopf)?</summary>
    internal static bool MatchesClear(string? matcher)
    {
        if (string.IsNullOrEmpty(matcher) || matcher == "*") return true;
        if (matcher.All(IsSimple))
            return matcher.Split('|', ',').Any(item => string.Equals(item.Trim(), Clear, StringComparison.Ordinal));
        try
        {
            return Regex.IsMatch(Clear, matcher, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool IsSimple(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ' ' or ',' or '|';
}
