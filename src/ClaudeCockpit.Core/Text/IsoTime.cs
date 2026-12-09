// IsoTime.cs – Zeitpunkte der 2c-Verträge als Text (ISO 8601 in UTC mit Millisekunden und „Z“)
// Stand: 2026-10-27
using System.Globalization;

namespace ClaudeCockpit.Core.Text;

public static class IsoTime
{
    /// <summary>
    /// Zeitpunkt als Text in UTC mit Millisekunden und „Z“ (<c>yyyy-MM-ddTHH:mm:ss.fffZ</c>, gregorianischer Kalender,
    /// unabhängig von der Kultur des Threads); Bruchteile unter einer Millisekunde werden abgeschnitten.
    /// </summary>
    public static string Format(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
