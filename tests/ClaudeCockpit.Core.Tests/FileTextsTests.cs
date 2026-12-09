// FileTextsTests.cs – Texte zu Dateien, git, Vorschau, Suche und Editor in beiden Sprachen
// Zweck: Deutsch bleibt wortgleich, Englisch ohne deutsche Zeichen, die Kürzungsmarke folgt
//        der Sprache (und fehlt bei marker: ""), „… n weitere Zeilen“ mit Einzahl und Mehrzahl, die Gründe zu config.json
//        bleiben unter Englisch deutsch.
// Stand: 2026-12-06
using System.Reflection;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class FileTextsTests
{
    private const string GermanChars = "äöüÄÖÜß„“";

    private static List<(string Name, string Text)> AllTexts(FileTexts texts)
    {
        var result = new List<(string, string)>();
        foreach (var p in typeof(FileTexts).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.PropertyType == typeof(string)) result.Add((p.Name, (string)p.GetValue(texts)!));
        foreach (var m in typeof(FileTexts).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (m.ReturnType != typeof(string) || m.IsSpecialName) continue;
            var arg = m.GetParameters()[0].ParameterType;
            var args = new object?[] { arg == typeof(long) ? 2L : arg == typeof(int?) ? (int?)3 : "x" };
            result.Add((m.Name, (string)m.Invoke(texts, args)!));
        }
        // GitFailed auch mit Zeitlimit (null)
        result.Add(("GitFailed(null)", texts.GitFailed(null)));
        return result;
    }

    [Fact]
    public void Gruende_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = UiText.Use(UiLanguage.En);
        var all = AllTexts(FileTexts.Current);
        Assert.True(all.Count >= 33, all.Count.ToString());
        foreach (var (name, text) in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(text), name);
            Assert.True(text.IndexOfAny(GermanChars.ToCharArray()) < 0, $"{name}: {text}");
        }
    }

    [Fact]
    public void Gruende_deutsch_und_englisch_unterscheiden_sich()
    {
        List<(string, string)> de, en;
        using (UiText.Use(UiLanguage.De)) de = AllTexts(FileTexts.Current);
        using (UiText.Use(UiLanguage.En)) en = AllTexts(FileTexts.Current);
        Assert.Equal(de.Count, en.Count);
        for (var i = 0; i < de.Count; i++)
            if (de[i].Item1 is not ("ExeFilter" or "ExeAndScriptFilter" or "EditorArgsWithoutFile" or "FileNotFound" or "EditorPathDenied"))
                Assert.NotEqual(de[i].Item2, en[i].Item2);
    }

    [Fact]
    public void Gruende_deutsch_wortgleich()
    {
        using var _ = UiText.Use(UiLanguage.De);
        Assert.Equal("Datei nicht gefunden: C:\a.md", HostTexts.FileNotFound("C:\a.md"));
        Assert.Equal("Pfad gesperrt: Das Cockpit öffnet nur Dateien auf lokalen Laufwerken.", HostTexts.PathDenied);
        Assert.Equal("editor.preset „custom“ braucht editor.path.", HostTexts.EditorCustomWithoutPath);
        Assert.Equal("git wurde nicht gefunden (Einstellung git.path oder git.exe im PATH).", HostTexts.GitNotFound);
        Assert.Equal("git ≥ 2.45 nötig", HostTexts.GitTooOld);
        Assert.Equal("git status ist fehlgeschlagen (Exit-Code 128).", HostTexts.GitFailed(128));
        Assert.Equal("git status ist fehlgeschlagen (Zeitlimit 10 s).", HostTexts.GitFailed(null));
        Assert.Equal("git status ist fehlgeschlagen (Ausgabe über 32 MiB).", HostTexts.GitFailedTooLarge);
        Assert.Equal("von einem anderen Programm gesperrt", HostTexts.PreviewLocked);
        Assert.Equal("kein Zugriff", HostTexts.PreviewNoAccess);
        Assert.Equal("ein Ordner, keine Datei", HostTexts.PreviewFolder);
        Assert.Equal("außerhalb des Arbeitsordners", SessionPaths.OutsideRoot);
        Assert.Equal("Pfad gesperrt", SessionPaths.Blocked);
        Assert.Equal("Programm zum Öffnen wählen", FileTexts.Current.ChooseProgramTitle);
        Assert.Equal("Programme (*.exe)|*.exe", FileTexts.Current.ExeFilter);
        Assert.Equal("— alt —", FileTexts.Current.EditOld);
    }

    [Fact]
    public void Gruende_englisch_ueber_die_Fassade()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("File not found: C:\a.md", HostTexts.FileNotFound("C:\a.md"));
        Assert.Equal("git ≥ 2.45 required", HostTexts.GitTooOld);
        Assert.Equal("git status failed (exit code 1).", HostTexts.GitFailed(1));
        Assert.Equal("git status failed (time limit 10 s).", HostTexts.GitFailed(null));
        Assert.Equal("git status failed (output over 32 MiB).", HostTexts.GitFailedTooLarge);
        Assert.Equal("outside the working folder", SessionPaths.OutsideRoot);
        Assert.Equal("path blocked", SessionPaths.Blocked);
        Assert.Equal("locked by another program", HostTexts.PreviewLocked);
    }

    [Fact]
    public void Truncate_ohne_Marke_folgt_der_Sprache()
    {
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("ab\n… (gekürzt)", TextUtil.Truncate("abcd", 2));
            Assert.Equal("ab\n… (gekürzt)", TextUtil.TruncateWithin("abcdefghijklmnopqrstuvwxyz0123456789", 2 + "\n… (gekürzt)".Length));
            Assert.Equal("ab", TextUtil.Truncate("abcd", 2, marker: ""));
        }
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("ab\n… (truncated)", TextUtil.Truncate("abcd", 2));
            Assert.Equal("ab\n… (truncated)", TextUtil.TruncateWithin("abcdefghijklmnopqrstuvwxyz0123456789", 2 + "\n… (truncated)".Length));
            Assert.Equal("ab", TextUtil.Truncate("abcd", 2, marker: ""));
            Assert.Equal("a…", TextUtil.Truncate("abc", 1, "…"));
        }
    }

    [Fact]
    public void MoreLines_englisch_eins_und_viele()
    {
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("… 1 more line", FileTexts.Current.MoreLines(1));
            Assert.Equal("… 5 more lines", FileTexts.Current.MoreLines(5));
        }
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("… 5 weitere Zeilen", FileTexts.Current.MoreLines(5));
            Assert.Equal("… 1 weitere Zeilen", FileTexts.Current.MoreLines(1));
        }
    }

    [Fact]
    public void ConfigStore_Lesegrund_bleibt_deutsch_unter_Englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("kein Zugriff", ConfigStore.ReadErrorReason(new UnauthorizedAccessException()));
        Assert.Equal("von einem anderen Programm gesperrt", ConfigStore.ReadErrorReason(new IOException("x", unchecked((int)0x80070020))));
    }
}
