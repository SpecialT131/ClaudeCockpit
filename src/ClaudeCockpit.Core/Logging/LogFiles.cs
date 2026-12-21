// LogFiles.cs – Namen und Aufbewahrung der Protokolldateien des Cockpits und seiner Programme
// Stand: 2026-12-21
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Logging;

public static partial class LogFiles
{
    /// <summary>So viele Tage bleiben Protokolle liegen; ältere löscht die App beim Start.</summary>
    public const int RetentionDays = 14;

    /// <summary>Suchmuster für <c>Directory.EnumerateFiles</c>; die genaue Prüfung macht <see cref="IsExpired"/>. Trifft
    /// auch die Protokolle des Servers (<see cref="McpFileName"/>).</summary>
    public const string SearchPattern = "cockpit-*.log";

    /// <summary>Name der Protokolldatei eines Tages, z. B. <c>cockpit-2026-10-20.log</c>.</summary>
    public static string FileName(DateOnly day) =>
        "cockpit-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";

    /// <summary>Name der Protokolldatei von cockpit-mcp.exe für einen Tag, z. B. <c>cockpit-mcp-2026-11-18.log</c>.</summary>
    public static string McpFileName(DateOnly day) =>
        "cockpit-mcp-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";

    /// <summary>Name der Protokolldatei des Hilfsprogramms cockpit-update.exe für einen Tag, z. B. <c>cockpit-update-2026-12-17.log</c>.</summary>
    public static string UpdateFileName(DateOnly day) =>
        "cockpit-update-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";

    public static string HandoverFileName(DateOnly day) =>
        "cockpit-handover-" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log";

    /// <summary>Ob die Datei <paramref name="fileName"/> (ohne Ordner) älter als <see cref="RetentionDays"/> Tage ist.</summary>
    public static bool IsExpired(string? fileName, DateOnly today)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        var m = NamePattern().Match(fileName);
        if (!m.Success) return false;
        if (!DateOnly.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return false;
        return day < today.AddDays(-RetentionDays);
    }

    [GeneratedRegex(@"^cockpit-(?:mcp-|update-|handover-)?([0-9]{4}-[0-9]{2}-[0-9]{2})\.log\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
