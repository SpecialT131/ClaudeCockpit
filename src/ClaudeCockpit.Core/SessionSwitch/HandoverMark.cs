// Stand: 2026-12-21
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.SessionSwitch;

public static partial class HandoverMark
{
    /// <summary>Wie viele Bytes vom Dateiende gelesen werden.</summary>
    public const int TailBytes = 4096;

    [GeneratedRegex(@"^<!-- handover-complete: ([^\s<>]+) -->\z", RegexOptions.CultureInvariant)]
    private static partial Regex MarkLine();

    /// <summary>Die Markenzeile für <paramref name="sessionId"/>; wirft bei leerer Kennung oder einer mit Leerraum, „&lt;“ oder „&gt;“ (<see cref="Read"/> erkennt sie nie).</summary>
    public static string Line(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        if (sessionId.Length == 0 || sessionId.Any(c => char.IsWhiteSpace(c) || c is '<' or '>'))
            throw new ArgumentException("Ungültige Sitzungskennung für die Fertig-Marke.", nameof(sessionId)); // de: Programmierfehler
        return "<!-- handover-complete: " + sessionId + " -->";
    }

    /// <summary>Kennung der Marke in der letzten nicht leeren Zeile von <paramref name="tail"/> oder <c>null</c>.</summary>
    public static string? Read(string tail)
    {
        ArgumentNullException.ThrowIfNull(tail);
        var text = tail.TrimStart('\uFEFF');
        var end = text.Length;
        while (end > 0)
        {
            var start = text.LastIndexOf('\n', end - 1) + 1;
            var line = text.AsSpan(start, end - start).TrimEnd();
            if (line.Length > 0)
            {
                var m = MarkLine().Match(line.ToString());
                return m.Success ? m.Groups[1].Value : null;
            }
            end = start - 1;
        }
        return null;
    }
}
