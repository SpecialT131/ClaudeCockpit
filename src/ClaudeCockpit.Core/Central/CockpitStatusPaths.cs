// CockpitStatusPaths.cs – Orte der Statusdateien, Dateiname je Prozess, Name des Mutex der Zentrale
// Stand: 2026-12-17
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ClaudeCockpit.Core.Central;

/// <summary>Orte und Namen der Statusdateien und der Zentrale. Regeln im Kopf der Datei.</summary>
public static class CockpitStatusPaths
{
    /// <summary>Datei der Zentrale mit dem letzten bekannten Kontingent, im Ordner der Statusdateien. Der Leser
    /// der Statusdateien übergeht sie (passt nicht zu <see cref="FileName"/>).</summary>
    public const string QuotaFileName = "central-quota.json";

    private const string FolderName = "cockpits";
    private const string Extension = ".json";
    private const string DefaultCentralMutexName = @"Local\ClaudeCockpit.Central";

    /// <summary><c>‹localAppData›\ClaudeCockpit\cockpits</c>.</summary>
    public static string Default(string localAppData)
    {
        ArgumentNullException.ThrowIfNull(localAppData);
        return Path.Combine(localAppData, "ClaudeCockpit", FolderName);
    }

    /// <summary><c>‹pid›-‹startedMs›.json</c>, etwa <c>4711-1795131913123.json</c>.</summary>
    public static string FileName(int pid, long startedMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        ArgumentOutOfRangeException.ThrowIfNegative(startedMs);
        return string.Create(CultureInfo.InvariantCulture, $"{pid}-{startedMs}{Extension}");
    }

    /// <summary>Zerlegt einen Dateinamen in der Form von <see cref="FileName"/>; jede andere Form → false (Ausgaben
    /// 0).</summary>
    public static bool TryParseFileName(string? name, out int pid, out long startedMs)
    {
        pid = 0;
        startedMs = 0;
        if (name is null || !name.EndsWith(Extension, StringComparison.Ordinal)) return false;
        var stem = name.AsSpan(0, name.Length - Extension.Length);
        var dash = stem.IndexOf('-');
        if (dash < 0) return false;
        var pidText = stem[..dash];
        var startedText = stem[(dash + 1)..];
        if (!IsAsciiDigits(pidText) || !IsAsciiDigits(startedText)) return false;
        if (!int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var p) || p <= 0) return false;
        if (!long.TryParse(startedText, NumberStyles.None, CultureInfo.InvariantCulture, out var s)) return false;
        if (!string.Equals(FileName(p, s), name, StringComparison.Ordinal)) return false;   // führende Nullen
        pid = p;
        startedMs = s;
        return true;
    }

    /// <summary>Mutex der Zentrale: <c>Local\ClaudeCockpit.Central</c>, mit Prüf-Ordner
    /// <paramref name="testFolder"/> <c>Local\ClaudeCockpit.Central.‹16 Hex›</c>.</summary>
    public static string CentralMutexName(string? testFolder)
    {
        if (testFolder is null) return DefaultCentralMutexName;
        if (!Path.IsPathFullyQualified(testFolder))
            throw new ArgumentException("Der Prüf-Ordner der Zentrale muss ein voller Pfad sein.", nameof(testFolder));
        return DefaultCentralMutexName + "." + FolderHash(testFolder);
    }

    /// <summary>16 Hex-Zeichen (klein): Anfang von SHA-256 über den vollen Pfad in Großbuchstaben (UTF-8), ohne Trennzeichen
    /// am Ende; gemeinsam mit <c>UpdatePaths</c> (Mutex-Suffix für Prüf-Ordner). Kein voller Pfad → ArgumentException.</summary>
    internal static string FolderHash(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
            throw new ArgumentException("Der Prüf-Ordner muss ein voller Pfad sein.", nameof(folder));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
        return Convert.ToHexStringLower(hash, 0, 8);
    }

    private static bool IsAsciiDigits(ReadOnlySpan<char> text) =>
        !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');
}
