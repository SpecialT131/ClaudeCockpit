// LicenseTests.cs – Prüft die Lizenzdatei LICENSE im Wurzelordner und die Lizenzseite des Setups (installer/LICENSE.rtf)
// Zweck: Der Lizenztext ab Zeile 3 darf sich nie ändern (Länge und SHA-256 der Quelle, Version 1.0.0 der PolyForm-Lizenzen);
//        die Lizenzseite des Setups gibt denselben Wortlaut wieder, nur formatiert (Überschriften, Hervorhebungen).
// Stand: 2026-12-14
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed class LicenseTests
{
    [Fact]
    public void LICENSE_beginnt_mit_dem_Hinweis_und_enthaelt_PolyForm_Strict_unveraendert()
    {
        var path = Path.Combine(Repository.Root(), "LICENSE");
        Assert.True(File.Exists(path), $"Datei fehlt: {path}");
        var text = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");

        var lines = text.Split('\n');
        Assert.Equal("Required Notice: Copyright 2026 SpecialT131 (https://github.com/SpecialT131/ClaudeCockpit)", lines[0]);
        Assert.Equal("", lines[1]);

        var rest = string.Join("\n", lines.Skip(2));
        var bytes = Encoding.UTF8.GetBytes(rest);
        Assert.Equal(3593, bytes.Length);
        Assert.Equal("9eb48619fbc193ab7bb327b090cfcc703000265b83e670f81f231d0b1c43c56e",
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    [Fact]
    public void Lizenzseite_des_Setups_gibt_LICENSE_wortgetreu_wieder()
    {
        var root = Repository.Root();
        var license = File.ReadAllText(Path.Combine(root, "LICENSE"), Encoding.UTF8).Replace("\r\n", "\n");
        var expected = license.Split('\n').Where(l => l.Length > 0).Select(PlainFromMarkdown).ToList();

        var path = Path.Combine(root, "installer", "LICENSE.rtf");
        Assert.True(File.Exists(path), $"Datei fehlt: {path}");
        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.All(b => b < 0x80), "LICENSE.rtf enthält Zeichen außerhalb von 7-Bit-ASCII (RTF maskiert sie).");
        var rtf = Encoding.ASCII.GetString(bytes);
        Assert.StartsWith("{\\rtf1\\ansi", rtf, StringComparison.Ordinal);

        Assert.Equal(expected, ParagraphsOfRtf(rtf));
    }

    [Fact]
    public void RTF_Leser_des_Tests_kennt_Gruppen_Masken_und_Unicode()
    {
        var rtf = "{\\rtf1\\ansi{\\fonttbl{\\f0 Segoe UI;}}{\\*\\generator x;}{\\info{\\title T}}\\uc1\n"
                  + "\\pard\\b\\fs20 Kopf\\b0\\par\n\\pard Ein {\\b fettes} Wort\\'2c \\{x\\} und \\u8364?.\\par\n}";
        Assert.Equal(["Kopf", "Ein fettes Wort, {x} und €."], ParagraphsOfRtf(rtf));
    }

    // Die Markdown-Auszeichnung der Quelle fällt weg: „# “ und „## “ vor Überschriften, „<…>“ um die Adresse, „*“ der
    // Hervorhebungen (LICENSE enthält sonst kein „*“).
    private static string PlainFromMarkdown(string line)
    {
        if (line.StartsWith("## ", StringComparison.Ordinal)) line = line[3..];
        else if (line.StartsWith("# ", StringComparison.Ordinal)) line = line[2..];
        if (line.StartsWith('<') && line.EndsWith('>')) line = line[1..^1];
        return line.Replace("*", "", StringComparison.Ordinal);
    }

    // Kleiner RTF-Leser: Text je Absatz (\par) ohne Schrift- und Farbtabelle, \info und {\*…}-Gruppen. Jedes Zeichen
    // der Datei muss zu einem Baustein gehören, sonst schlägt der Test fehl (keine stillen Lücken).
    private static List<string> ParagraphsOfRtf(string rtf)
    {
        var tokens = new Regex(@"\\([a-z]+)(-?\d+)? ?|\\'([0-9a-f]{2})|\\([\\{}*])|([{}])|([\r\n]+)|([^\\{}\r\n]+)",
            RegexOptions.CultureInvariant);
        var hidden = new HashSet<string>(StringComparer.Ordinal) { "fonttbl", "colortbl", "info", "stylesheet" };
        var paragraphs = new List<string>();
        var text = new StringBuilder();
        var outer = new Stack<bool>();
        var skipping = false;
        var groupStart = false;
        var fallback = 0;
        var position = 0;
        foreach (Match m in tokens.Matches(rtf))
        {
            Assert.Equal(position, m.Index);
            position = m.Index + m.Length;
            if (m.Groups[6].Success) continue;
            if (m.Groups[5].Success)
            {
                if (m.Value == "{") { outer.Push(skipping); groupStart = true; }
                else { skipping = outer.Pop(); groupStart = false; }
                continue;
            }
            var atStart = groupStart;
            groupStart = false;
            if (m.Groups[1].Success)
            {
                var word = m.Groups[1].Value;
                if (atStart && hidden.Contains(word)) skipping = true;
                if (skipping) continue;
                switch (word)
                {
                    case "par": paragraphs.Add(text.ToString()); text.Clear(); break;
                    case "line": text.Append('\n'); break;
                    case "tab": text.Append('\t'); break;
                    case "u":
                        var code = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                        text.Append((char)(code < 0 ? code + 65536 : code));
                        fallback = 1;
                        break;
                }
            }
            else if (m.Groups[4].Success)
            {
                if (m.Groups[4].Value == "*") { if (atStart) skipping = true; continue; }
                if (!skipping) text.Append(m.Groups[4].Value);
            }
            else if (m.Groups[3].Success)
            {
                if (skipping) continue;
                if (fallback > 0) { fallback--; continue; }
                text.Append((char)Convert.ToInt32(m.Groups[3].Value, 16));
            }
            else if (!skipping)
            {
                var value = m.Groups[7].Value;
                if (fallback > 0) { value = value[1..]; fallback = 0; }
                text.Append(value);
            }
        }
        Assert.Equal(rtf.Length, position);
        Assert.Empty(outer);
        Assert.Equal("", text.ToString().Trim());
        return paragraphs;
    }
}
