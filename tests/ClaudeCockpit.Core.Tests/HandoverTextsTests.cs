// Zweck: nichts leer, Englisch ohne deutsche Zeichen, jeder Text
//        beginnt mit dem Präfix und hat höchstens 2000 Zeichen (auch im ungünstigsten Fall), Wechselbitte mit und ohne
//        Automatik, der Bericht trägt nie die Fertig-Marke, Vorlage oder eingebaute Gliederung.
// Stand: 2026-12-22
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverTextsTests
{
    private const string GermanChars = "äöüÄÖÜß„“";
    private const string Sid = "7fa50d5a-1111-2222-3333-444455556666";
    private const string Path = ".cockpit/handover/2026-12-21_1412-7fa50d5a.md";
    private static readonly string Long = "C:/" + new string('x', 120) + "/.cockpit/handover/2026-12-21_1412-7fa50d5a.md";

    private static string[] All(HandoverTexts t, string path, string? template, string mark, int percent) =>
    [
        t.Report(percent, 30, path, template), t.Report(percent, 30, path, null), t.Remind(percent, 35, path),
        t.Switch(percent, 40, path, mark, true), t.Switch(percent, 40, path, mark, false), t.Line(percent, path, mark),
        t.Compact(path, template), t.Compact(path, null), t.Pointer(path, "2026-12-21 14:12"),
    ];

    [Fact]
    public void HandoverTexts_de_en_vollständig()
    {
        var mark = HandoverMark.Line(Sid);
        using (UiText.Use(UiLanguage.De))
        {
            var t = HandoverTexts.Current;
            Assert.False(string.IsNullOrWhiteSpace(t.Prefix));
            Assert.False(string.IsNullOrWhiteSpace(t.Outline));
            Assert.Equal("Hinweis von Claude Cockpit (Übergabe-Routine, vom Nutzer für dieses Projekt eingeschaltet):", t.Prefix);
            foreach (var s in All(t, Path, ".cockpit/handover/TEMPLATE.md", mark, 41)) Assert.False(string.IsNullOrWhiteSpace(s));
        }
        using (UiText.Use(UiLanguage.En))
        {
            var t = HandoverTexts.Current;
            Assert.False(string.IsNullOrWhiteSpace(t.Prefix));
            Assert.False(string.IsNullOrWhiteSpace(t.Outline));
            foreach (var s in All(t, Path, ".cockpit/handover/TEMPLATE.md", mark, 41).Append(t.Prefix).Append(t.Outline))
            {
                Assert.False(string.IsNullOrWhiteSpace(s));
                Assert.True(s.IndexOfAny(GermanChars.ToCharArray()) < 0, s);
            }
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Jeder_Hinweis_höchstens_2000_Zeichen_und_beginnt_mit_Präfix(UiLanguage lang)
    {
        var mark = HandoverMark.Line("a1b2c3d4-aaaa-bbbb-cccc-0123456789ab");
        Assert.Equal(36, "a1b2c3d4-aaaa-bbbb-cccc-0123456789ab".Length);
        using (UiText.Use(lang))
        {
            var t = HandoverTexts.Current;
            foreach (var s in All(t, Long, Long, mark, 100))
            {
                Assert.True(s.Length <= HandoverRoutine.MaxContextChars, s.Length + ": " + s);
                Assert.StartsWith(t.Prefix, s, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Wechselbitte_mit_und_ohne_Automatik(UiLanguage lang)
    {
        var mark = HandoverMark.Line(Sid);
        using (UiText.Use(lang))
        {
            var t = HandoverTexts.Current;
            var auto = t.Switch(41, 40, Path, mark, true);
            var manual = t.Switch(41, 40, Path, mark, false);
            Assert.NotEqual(auto, manual);
            Assert.Contains(mark, auto);
            Assert.Contains(mark, manual);
            Assert.Contains(Path, auto);
            if (lang == UiLanguage.De)
            {
                Assert.EndsWith("Dann wechselt das Cockpit die Sitzung selbst (`/clear`, danach der eingestellte Folge-Prompt); die neue Sitzung bekommt den Pfad des Berichts.", auto);
                Assert.EndsWith("dann dem Nutzer den Wechsel empfehlen.", manual);
                Assert.Contains("41 %", auto);
            }
            else
            {
                Assert.Contains("the Cockpit switches the session itself", auto);
                Assert.EndsWith("then recommend the user to switch.", manual);
                Assert.Contains("41%", auto);
            }
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Bericht_ohne_Marke_mit_Vorlage_oder_Gliederung(UiLanguage lang)
    {
        using (UiText.Use(lang))
        {
            var t = HandoverTexts.Current;
            const string tpl = ".cockpit/handover/TEMPLATE.md";
            var withTpl = t.Report(31, 30, Path, tpl);
            var without = t.Report(31, 30, Path, null);
            Assert.DoesNotContain("handover-complete", withTpl);
            Assert.DoesNotContain("handover-complete", without);
            Assert.Contains(Path, withTpl);
            Assert.Contains(tpl, withTpl);
            Assert.DoesNotContain(t.Outline, withTpl);
            Assert.Contains(t.Outline, without);
            var compactTpl = t.Compact(Path, tpl);
            var compactNo = t.Compact(Path, null);
            Assert.DoesNotContain("handover-complete", compactTpl);
            Assert.Contains(tpl, compactTpl);
            Assert.Contains(t.Outline, compactNo);
            Assert.DoesNotContain(t.Outline, compactTpl);
        }
    }

    [Fact]
    public void Zeiger_nennt_Pfad_Zeit_und_Archivordner()
    {
        using (UiText.Use(UiLanguage.De))
        {
            var s = HandoverTexts.Current.Pointer(Path, "2026-12-21 14:12");
            Assert.Contains(Path, s);
            Assert.Contains("2026-12-21 14:12", s);
            Assert.Contains(".cockpit/handover/archive/", s);
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Zeiger_absoluter_Ordner_archiviert_daneben(UiLanguage lang)
    {
        // Liegt der Ordner außerhalb des Projekts, steht der Pfad absolut mit „\“; das Archiv liegt
        // daneben, nicht im Projekt.
        using (UiText.Use(lang))
        {
            var t = HandoverTexts.Current;
            Assert.Contains(@"`D:\Reports\handover\archive\`", t.Pointer(@"D:\Reports\handover\2026-12-21_1412-7fa50d5a.md", "2026-12-21 14:12"));
            Assert.Contains(@"`D:/Reports/handover\archive\`", t.Pointer(@"D:/Reports/handover\2026-12-21_1412-7fa50d5a.md", "2026-12-21 14:12"));
            Assert.Contains("`.cockpit/handover/archive/`", t.Pointer(Path, "2026-12-21 14:12"));
            Assert.Contains("`archive/`", t.Pointer("2026-12-21_1412-7fa50d5a.md", "2026-12-21 14:12"));
        }
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Satz_mit_der_Marke_nennt_die_Berichtsdatei(UiLanguage lang)
    {
        // Schicht A liest die Marke nur aus der letzten Zeile der Berichtsdatei; der Satz mit der Marke muss die Datei nennen.
        var mark = HandoverMark.Line(Sid);
        using (UiText.Use(lang))
        {
            var t = HandoverTexts.Current;
            foreach (var s in new[] { t.Switch(41, 40, Path, mark, true), t.Switch(41, 40, Path, mark, false), t.Line(46, Path, mark) })
            {
                var from = s.IndexOf(mark, StringComparison.Ordinal);
                Assert.True(from >= 0, s);
                var start = s.LastIndexOf(". ", from, StringComparison.Ordinal);
                var end = s.IndexOf(". ", from, StringComparison.Ordinal);
                var sentence = s[(start < 0 ? 0 : start + 2)..(end < 0 ? s.Length : end)];
                Assert.Contains("`" + Path + "`", sentence);
                Assert.Contains(lang == UiLanguage.De ? "allerletzte Zeile" : "very last line", sentence);
            }
        }
    }
}
