// SessionPaths.cs
// Stand: 2026-12-06
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Files;

/// <summary>Ergebnis von <see cref="SessionPaths.CheckPreview"/>: <see cref="Path"/> != null → erlaubt (der geprüfte,
/// normalisierte Pfad); sonst <see cref="DeniedReason"/> (in der Sprache des Prozesses, nie mit dem Pfad).</summary>
public sealed record PreviewAccess(string? Path, string? DeniedReason);

public static class SessionPaths
{
    /// <summary>Grund, wenn die Datei weder im Arbeitsordner liegt noch ein Workfile der Sitzung ist.</summary>
    public static string OutsideRoot => FileTexts.Current.OutsideRoot;

    /// <summary>Grund, wenn die Pfadregel oder die Sperre alternativer Datenströme den Pfad ablehnt.</summary>
    public static string Blocked => FileTexts.Current.PathBlocked;

    public static string? CheckFilePath(string? raw)
    {
        var path = UrlPolicy.CheckLocalPath(raw);
        // Nach der Pfadregel steht an Index 1 der Doppelpunkt des Laufwerks; jeder weitere trennt einen Datenstrom ab.
        return path is not null && path.IndexOf(':', 2) < 0 ? path : null;
    }

    /// <summary>
    /// Pfad relativ zur Wurzel in der Schreibweise der Datei; null, wenn die Wurzel null ist
    /// oder der Pfad nicht darunter liegt (auch gleich der Wurzel). Beide Pfade müssen geprüft sein
    /// (<see cref="UrlPolicy.CheckLocalPath"/>); hier wird nicht normalisiert.
    /// </summary>
    public static string? Relative(string checkedPath, string? checkedRoot) =>
        checkedRoot is not null && PrefixIfUnder(checkedPath, checkedRoot) is { } prefix ? checkedPath[prefix.Length..] : null;

    /// <summary>
    /// Liegt der Pfad unter der Wurzel? Grenze am <c>\</c> (<c>C:\a</c> umfasst nicht <c>C:\ab</c>), ohne Groß- und
    /// Kleinschreibung nur für A–Z (alle anderen Zeichen genau gleich); die Wurzel selbst liegt nicht darunter. Eine
    /// Laufwerkswurzel (<c>C:\</c>) umfasst das ganze Laufwerk. Beide Pfade müssen geprüft sein
    /// (<see cref="UrlPolicy.CheckLocalPath"/>); eine Wurzel, die nicht mit <c>X:\</c> beginnt, umfasst nichts.
    /// </summary>
    public static bool IsUnder(string checkedPath, string checkedRoot) => PrefixIfUnder(checkedPath, checkedRoot) is not null;

    /// <summary>
    /// Liegt der Endpfad einer Datei unter dem Endpfad der Wurzel? Genau (ordinal) –
    /// Windows liefert für beide die Schreibweise der Platte –, Grenze am <c>\</c>, Wurzel mit oder ohne <c>\</c> am
    /// Ende, die Wurzel selbst liegt nicht darunter; leere Wurzel umfasst nichts. Zur Sicherheit liegt ein Rest mit einem
    /// leeren Segment oder einem Segment <c>.</c>/<c>..</c> (Trenner <c>\</c> oder <c>/</c>) nie darunter (ein Endpfad
    /// enthält so etwas nicht). Nicht <see cref="IsUnder"/>: Das umfasst auf <c>\\?\…</c> nichts. Reine
    /// Zeichenkettenarbeit für die App (Vorschau, Bilder, Ordnersuche; Regel für Junctions und symbolische Links).
    /// </summary>
    public static bool IsUnderFinalPath(string finalPath, string finalRoot)
    {
        ArgumentNullException.ThrowIfNull(finalPath);
        ArgumentNullException.ThrowIfNull(finalRoot);
        if (finalRoot.Length == 0) return false;
        var prefixLength = finalRoot.EndsWith('\\') ? finalRoot.Length : finalRoot.Length + 1;
        if (finalPath.Length <= prefixLength
            || !finalPath.StartsWith(finalRoot, StringComparison.Ordinal)
            || finalPath[prefixLength - 1] != '\\')
            return false;

        var rest = finalPath.AsSpan(prefixLength);
        foreach (var segment in rest.SplitAny('\\', '/'))
        {
            var name = rest[segment];
            if (name.Length == 0 || name is "." or "..") return false;
        }
        return true;
    }

    /// <summary>
    /// Endpfad-Regel der App nach <see cref="CheckPreview"/>: Die Datei ist einmal geöffnet, <paramref name="finalPath"/> ist der Endpfad
    /// dieses Handles, <paramref name="finalRoot"/> der des Arbeitsordners (beide mit denselben Flags). Liegt der Endpfad
    /// darunter (<see cref="IsUnderFinalPath"/>), ist die Datei erlaubt, ohne <paramref name="isWorkfile"/> zu fragen;
    /// sonst nur, wenn <paramref name="checkedPath"/> (der geprüfte Pfad, nie der Endpfad) ein Workfile ist – eine
    /// Junction oder ein symbolischer Link im Arbeitsordner nach außen ergibt sonst <see cref="OutsideRoot"/>. Ein
    /// fehlender Endpfad gilt als nicht darunter.
    /// </summary>
    public static PreviewAccess CheckFinalPath(string checkedPath, string? finalPath, string? finalRoot, Func<string, bool> isWorkfile)
    {
        ArgumentNullException.ThrowIfNull(checkedPath);
        ArgumentNullException.ThrowIfNull(isWorkfile);
        var under = finalPath is not null && finalRoot is not null && IsUnderFinalPath(finalPath, finalRoot);
        return under || isWorkfile(checkedPath) ? new PreviewAccess(checkedPath, null) : new PreviewAccess(null, OutsideRoot);
    }

    /// <summary>
    /// Vergleich geprüfter Pfade als Schlüssel nach derselben Regel wie die Ordnergrenze (<see cref="SameChar"/>):
    /// A–Z ohne Groß-/Kleinschreibung, alle anderen Zeichen genau; der Hash faltet ebenso nur A–Z. Für die
    /// Workfile-Ausnahme (<c>WorkFileTracker</c>), damit „D:\notes\ΜC.md“ (griechisches My) kein Workfile ist, wenn
    /// „D:\notes\µC.md“ eines ist. Normalisiert nicht.
    /// </summary>
    public static IEqualityComparer<string> PathComparer { get; } = new AsciiFoldComparer();

    /// <summary>
    /// Regel 13.6 der Vorschau: <paramref name="rawPath"/> → <see cref="CheckFilePath"/> (gesperrt →
    /// <see cref="Blocked"/>) → unter der Wurzel erlaubt → sonst <paramref name="isWorkfile"/> mit dem geprüften Pfad
    /// (nie dem rohen; im Arbeitsordner nicht gefragt) → sonst <see cref="OutsideRoot"/>. Die Wurzel wird zur Sicherheit
    /// noch einmal durch die Pfadregel geschickt (für geprüfte Wurzeln ohne Wirkung); null oder gesperrt → nur
    /// Workfiles. Der Grund nennt nie den Pfad (Protokoll und Reiter).
    /// </summary>
    public static PreviewAccess CheckPreview(string? rawPath, string? checkedRoot, Func<string, bool> isWorkfile)
    {
        ArgumentNullException.ThrowIfNull(isWorkfile);
        if (CheckFilePath(rawPath) is not { } path) return new PreviewAccess(null, Blocked);

        var root = UrlPolicy.CheckLocalPath(checkedRoot);
        if (root is not null && IsUnder(path, root)) return new PreviewAccess(path, null);
        return isWorkfile(path) ? new PreviewAccess(path, null) : new PreviewAccess(null, OutsideRoot);
    }

    /// <summary>
    /// Präfix der Wurzel, wenn der Pfad länger ist und damit beginnt (<see cref="SameChar"/>: A–Z ohne Groß-/Kleinschreibung,
    /// sonst genau); sonst null. Eine Wurzel, die nicht mit <c>X:\</c> beginnt, ist ungeprüft und umfasst nichts (sonst
    /// würde etwa „C:“ zum ganzen Laufwerk).
    /// </summary>
    private static string? PrefixIfUnder(string path, string root)
    {
        if (root is not { Length: >= 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':' || root[2] != '\\') return null;
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        if (path.Length <= prefix.Length) return null;
        for (var i = 0; i < prefix.Length; i++)
            if (!SameChar(path[i], prefix[i])) return null;
        return prefix;
    }

    /// <summary>
    /// Gleiches Zeichen für die Ordnergrenze: genau gleich oder derselbe ASCII-Buchstabe in anderer Schreibweise. Weder OrdinalIgnoreCase noch char.ToUpperInvariant (macht aus „ſ“
    /// U+017F ein „S“).
    /// </summary>
    private static bool SameChar(char a, char b) =>
        a == b || (char.IsAsciiLetter(a) && char.IsAsciiLetter(b) && (a | 0x20) == (b | 0x20));

    /// <summary><see cref="PathComparer"/>: gleich, wenn gleich lang und jedes Zeichen nach <see cref="SameChar"/>
    /// gleich; der Hash über die Zeichen mit a–z als A–Z, also für Gleiche gleich.</summary>
    private sealed class AsciiFoldComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x is null || y is null || x.Length != y.Length) return false;
            for (var i = 0; i < x.Length; i++)
                if (!SameChar(x[i], y[i])) return false;
            return true;
        }

        public int GetHashCode(string obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            var hash = new HashCode();
            foreach (var c in obj) hash.Add(char.IsAsciiLetterLower(c) ? (char)(c - 0x20) : c);
            return hash.ToHashCode();
        }
    }
}
