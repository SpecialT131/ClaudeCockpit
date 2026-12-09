// ArtifactViewGuard.cs – Prüfung der WebView2-Umgebung der Anzeige claude.ai
// Stand: 2026-11-12
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Artifacts;

public enum ArtifactViewGuardResult { Ok, FolderMismatch, DebugSwitch, Unreadable }

public static class ArtifactViewGuard
{
    // Ein Schalter zählt nur am Anfang eines Arguments: Zeilenanfang, Leerraum oder öffnendes Anführungszeichen.
    // Präfixe „--“, „-“ und „/“ und Groß-/Kleinschreibung sind eine konservative Annahme nach dem Chromium-Quelltext
    // (base::CommandLine, kSwitchPrefixes), nicht gemessen; ein Treffer zu viel sperrt nur.
    private static readonly Regex Switch = new(
        @"(?:^|[\s""])(?:--|-|/)remote-debugging-",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static ArtifactViewGuardResult Check(string expectedFolder, string? actualFolder, string? browserCommandLine)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(actualFolder) || !SameFolder(expectedFolder, actualFolder))
                return ArtifactViewGuardResult.FolderMismatch;
            if (string.IsNullOrWhiteSpace(browserCommandLine)) return ArtifactViewGuardResult.Unreadable;
            return HasDebugSwitch(browserCommandLine) ? ArtifactViewGuardResult.DebugSwitch : ArtifactViewGuardResult.Ok;
        }
        catch
        {
            return ArtifactViewGuardResult.Unreadable;
        }
    }

    /// <summary>Trägt die Befehlszeile einen Debug-Schalter? Bei einer Ausnahme (z. B. Regex-Zeitlimit) true: im Zweifel gesperrt.</summary>
    public static bool HasDebugSwitch(string commandLine)
    {
        try
        {
            return !string.IsNullOrEmpty(commandLine) && Switch.IsMatch(commandLine);
        }
        catch
        {
            return true;
        }
    }

    // Nur absolute, gültige Pfade; relative würden gegen das Arbeitsverzeichnis aufgelöst und gelten als fremd.
    private static bool SameFolder(string a, string b)
    {
        try
        {
            if (!Path.IsPathFullyQualified(a) || !Path.IsPathFullyQualified(b)) return false;
            return string.Equals(Trim(Path.GetFullPath(a)), Trim(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string Trim(string p) => p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
