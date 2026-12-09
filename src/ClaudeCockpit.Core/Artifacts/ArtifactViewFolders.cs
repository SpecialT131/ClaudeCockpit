// ArtifactViewFolders.cs – Pfadregeln für den Datenordner der Anzeige claude.ai: normalisieren, „echt unter dem Temp-Ordner“
// Stand: 2026-11-18
namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Grund, aus dem <see cref="ArtifactViewFolders.CheckTempOnly"/> den Wert einer Prüf-Option ablehnt.</summary>
public enum TempOnlyProblem
{
    /// <summary>Gültig: voll qualifiziert und echt unter dem Temp-Ordner.</summary>
    None,

    /// <summary>Kein Wert (null, leer oder nur Leerraum).</summary>
    Missing,

    /// <summary>Kein vollständiger Pfad (relativ, nur Laufwerk ohne Trenner).</summary>
    NotFullyQualified,

    /// <summary>Path.GetFullPath lehnt ihn ab (etwa ein NUL im Pfad).</summary>
    Invalid,

    /// <summary>Nicht echt unter dem Temp-Ordner (<see cref="ArtifactViewFolders.IsUnderTemp"/>).</summary>
    NotUnderTemp,
}

public static class ArtifactViewFolders
{
    /// <summary>Normalisierter, voll qualifizierter Ordner ohne abschließenden Trenner (Kopf); null, wenn ungültig, ein
    /// Gerätepfad oder nur eine Wurzel.</summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return null;
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return null;
            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Wert einer Prüf-Option, die nur echt unter dem Temp-Ordner gilt (Kopf, „CheckTempOnly“): bei
    /// <see cref="TempOnlyProblem.None"/> ist <paramref name="full"/> der mit <see cref="Path.GetFullPath(string)"/>
    /// normalisierte Wert (ein abschließender Trenner bleibt), sonst null. Wirft nicht.</summary>
    public static TempOnlyProblem CheckTempOnly(string? value, string? tempRoot, out string? full)
    {
        full = null;
        if (string.IsNullOrWhiteSpace(value)) return TempOnlyProblem.Missing;
        if (!Path.IsPathFullyQualified(value)) return TempOnlyProblem.NotFullyQualified;
        string normalized;
        try
        {
            normalized = Path.GetFullPath(value);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return TempOnlyProblem.Invalid;
        }
        if (!IsUnderTemp(normalized, tempRoot)) return TempOnlyProblem.NotUnderTemp;
        full = normalized;
        return TempOnlyProblem.None;
    }

    /// <summary>Liegt <paramref name="path"/> echt unter <paramref name="tempRoot"/> (Kopf)? Nie der Temp-Ordner selbst, nie
    /// ein Vorfahr.</summary>
    public static bool IsUnderTemp(string? path, string? tempRoot)
    {
        if (Normalize(path) is not { } full || Normalize(tempRoot) is not { } root) return false;
        return full.Length > root.Length + 1
               && full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
