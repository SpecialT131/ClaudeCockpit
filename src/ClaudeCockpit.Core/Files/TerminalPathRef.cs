// TerminalPathRef.cs – Pfadangabe aus Terminaltext: Anführungszeichen, Backticks und :Zeile[:Spalte]
// Stand: 2026-11-25
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Files;

public sealed record TerminalPathRef(string Path, int? Line, int? Column)
{
    // [0-9] statt \d: \d träfe in .NET auch andere Unicode-Ziffern, und int.Parse würfe dann (Text aus Claudes Ausgabe).
    private static readonly Regex Suffix = new(@"^(?<p>.+?):(?<l>[0-9]{1,9})(?::(?<c>[0-9]{1,9}))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Zerlegt den Text; null bei leerem Text, nur einem Laufwerk („C:“) oder leerem Pfad.</summary>
    public static TerminalPathRef? Parse(string? text)
    {
        if (text is null) return null;
        var s = text.Trim();
        if (s.Length >= 2 && (s[0] == '"' || s[0] == '\'' || s[0] == '`') && s[^1] == s[0]) s = s[1..^1].Trim();
        if (s.Length == 0) return null;

        int? line = null, column = null;
        var m = Suffix.Match(s);
        // Der Laufwerksdoppelpunkt trennt nie: ein Pfadteil aus einem einzelnen Buchstaben („C:12“) bleibt ganz.
        if (m.Success && m.Groups["p"].Length > 1)
        {
            var l = int.Parse(m.Groups["l"].Value, CultureInfo.InvariantCulture);
            int? c = m.Groups["c"].Success ? int.Parse(m.Groups["c"].Value, CultureInfo.InvariantCulture) : null;
            if (l >= 1 && (c is null || c >= 1))
            {
                s = m.Groups["p"].Value;
                line = l;
                column = c;
            }
        }
        if (s.Length == 2 && char.IsAsciiLetter(s[0]) && s[1] == ':') return null;
        return new TerminalPathRef(s, line, column);
    }

    /// <summary>Absoluter, geprüfter Pfad (<see cref="SessionPaths.CheckFilePath"/>) oder null: relative Pfade
    /// gelten ab <paramref name="workDir"/> (muss ein absoluter Laufwerkspfad sein); UNC, <c>\\?\</c>, Gerätepfade,
    /// Pfade mit führendem Trenner ohne Laufwerk, Datenströme und Ungültiges → null.</summary>
    public static string? Resolve(TerminalPathRef path, string? workDir)
    {
        ArgumentNullException.ThrowIfNull(path);
        var p = path.Path;
        if (string.IsNullOrWhiteSpace(p)) return null;
        if (p[0] is '\\' or '/') return null;
        if (p.Length >= 2 && p[1] == ':') return SessionPaths.CheckFilePath(p);
        if (SessionPaths.CheckFilePath(workDir) is not { } root) return null;
        return SessionPaths.CheckFilePath(root.TrimEnd('\\') + "\\" + p);
    }
}
