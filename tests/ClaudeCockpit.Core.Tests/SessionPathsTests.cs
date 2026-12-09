// SessionPathsTests.cs
// Zweck: UNC, \\?\, 8.3, „..“, Groß-/Kleinschreibung, Geschwisterordner,
//        Punkt/Leerzeichen am Ende, Datenströme, Gerätenamen (auch erst nach der Normalisierung, Fixpunkt), Laufwerkswurzel;
//        Fix 3A: Fixpunkt, Ordnergrenze faltet nur A–Z; PathComparer mit derselben Faltung für die
//        Workfile-Ausnahme. Vergleich der Endpfade \\?\…; Endpfad-Regel mit Workfile-Ausnahme. Reine Zeichenketten, kein Dateisystem.
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionPathsTests
{
    private const string Root = @"C:\proj";
    private static readonly Func<string, bool> NoWorkfile = _ => false;

    /// <summary>Roh → erwarteter geprüfter Pfad; Wurzel <see cref="Root"/>.</summary>
    public static readonly TheoryData<string, string> Allowed = new()
    {
        { @"C:\proj\docs\plan.md", @"C:\proj\docs\plan.md" },
        { @"c:\PROJ\Docs\Plan.md", @"c:\PROJ\Docs\Plan.md" },          // Groß-/Kleinschreibung egal
        { @"C:\proj\docs\..\plan.md", @"C:\proj\plan.md" },
        { @"C:\proj\plan.md. ", @"C:\proj\plan.md" },                  // Punkt und Leerzeichen am Ende (Win32-Normalisierung)
        { @"C:\proj.\plan.md", @"C:\proj\plan.md" },                   // Ordner mit einem Punkt am Ende
        { @"C:\proj\a %PATH% & ^ ! [1] ä.md", @"C:\proj\a %PATH% & ^ ! [1] ä.md" },
        { @"C:/proj/plan.md", @"C:\proj\plan.md" },                    // „/“ als Trennzeichen
        { @"C:\proj\PLAN~1.MD", @"C:\proj\PLAN~1.MD" },                // Kurzname unter der Wurzel bleibt darunter
        { @"C:\proj\.\docs\\plan.md", @"C:\proj\docs\plan.md" },       // „.“ und doppelter Trenner
    };

    /// <summary>Roh, Wurzel → erwarteter Grund.</summary>
    public static readonly TheoryData<string, string?, string> Denied = new()
    {
        { @"C:\proj2\plan.md", Root, SessionPaths.OutsideRoot },             // Geschwister mit gleichem Anfang
        { @"C:\proj ...\a.md", Root, SessionPaths.OutsideRoot },             // Geschwister: drei Punkte bleiben stehen
        { @"C:\proj.txt", Root, SessionPaths.OutsideRoot },
        { @"C:\proj", Root, SessionPaths.OutsideRoot },                      // die Wurzel selbst ist keine Datei darin
        { @"C:\proj\", Root, SessionPaths.OutsideRoot },                     // … auch nicht mit „\“ am Ende
        { @"C:\proj\..", Root, SessionPaths.OutsideRoot },
        { @"C:\proj\docs\..\..\geheim.txt", Root, SessionPaths.OutsideRoot },
        { @"C:\proj\a\..\..\proj2\x.md", Root, SessionPaths.OutsideRoot },
        { @"D:\proj\x.md", Root, SessionPaths.OutsideRoot },                 // anderes Laufwerk
        { @"C:\PROJEK~1\plan.md", @"C:\Projekt Alpha", SessionPaths.OutsideRoot },   // 8.3-Kurzname: nur Zeichenkette, also abgelehnt
        // Geschwister, das nur .NET für gleich hält: griechisches My U+039C gegen das Mikrozeichen U+00B5 der Wurzel.
        { "C:\\Daten\\\u039CC-Projekt\\geheim.md", "C:\\Daten\\\u00B5C-Projekt", SessionPaths.OutsideRoot },
        { @"C:\proj\x.md:strom", Root, SessionPaths.Blocked },               // alternativer Datenstrom
        { @"C:\proj\x.md::$DATA", Root, SessionPaths.Blocked },
        { @"C:\proj\x.md:strom. ", Root, SessionPaths.Blocked },             // Datenstrom nach der Normalisierung
        { @"C:\proj\a.md:", Root, SessionPaths.Blocked },                    // Doppelpunkt am Ende
        // Gerätename: GetFullPath deutet „NUL“ zu \\.\NUL um (gemessen auf Windows 11 Build 26200, wie BridgeTests);
        // ein späteres Rot hier ist Win32-Verhalten, kein Fehler der Pfadregel.
        { @"C:\proj\NUL", Root, SessionPaths.Blocked },
        // Gerätename erst nach der Normalisierung am Ende (C:\proj\NUL): kein Fixpunkt, die Pfadregel sperrt.
        { @"C:\proj\NUL\.", Root, SessionPaths.Blocked },
        { @"C:\proj\NUL\x\..", Root, SessionPaths.Blocked },
        { @"C:\proj\nul...\.", Root, SessionPaths.Blocked },
        { @"C:\proj\NUL .\.", Root, SessionPaths.Blocked },
        { @"\\server\share\proj\x.md", Root, SessionPaths.Blocked },
        { @"//server/share/proj/x.md", Root, SessionPaths.Blocked },
        { @"\\?\C:\proj\x.md", Root, SessionPaths.Blocked },
        { @"\\.\C:\proj\x.md", Root, SessionPaths.Blocked },
        { @"\??\C:\proj\x.md", Root, SessionPaths.Blocked },
        { @"proj\x.md", Root, SessionPaths.Blocked },
        { @"C:proj\x.md", Root, SessionPaths.Blocked },                      // laufwerksrelativ
        { @"\proj\x.md", Root, SessionPaths.Blocked },
        { @"C:\proj\*.md", Root, SessionPaths.Blocked },
        { "", Root, SessionPaths.Blocked },
        { "   ", Root, SessionPaths.Blocked },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void Vorschau_im_Arbeitsordner_ist_erlaubt(string raw, string expected)
    {
        var access = SessionPaths.CheckPreview(raw, Root, NoWorkfile);
        Assert.Equal(((string?)expected, (string?)null), (access.Path, access.DeniedReason));
    }

    [Theory]
    [MemberData(nameof(Denied))]
    public void Vorschau_außerhalb_oder_gesperrt(string raw, string? root, string reason)
    {
        var access = SessionPaths.CheckPreview(raw, root, NoWorkfile);
        Assert.Equal(((string?)null, (string?)reason), (access.Path, access.DeniedReason));
    }

    [Fact]
    public void Wurzel_mit_abschließendem_Trenner_und_Laufwerkswurzel()
    {
        Assert.Equal(@"C:\proj\a.md", SessionPaths.CheckPreview(@"C:\proj\a.md", @"C:\proj\", NoWorkfile).Path);
        Assert.Equal(@"C:\a.md", SessionPaths.CheckPreview(@"C:\a.md", @"C:\", NoWorkfile).Path);
        Assert.Equal(@"C:\proj\a.md", SessionPaths.CheckPreview(@"C:\proj\a.md", @"C:\", NoWorkfile).Path);
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(@"D:\a.md", @"C:\", NoWorkfile).DeniedReason);
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(@"C:\", @"C:\", NoWorkfile).DeniedReason);
    }

    [Fact]
    public void Ungeprüfte_Wurzel_sperrt_statt_zu_erweitern()
    {
        // Die Wurzel wird selbst noch einmal geprüft; eine Wurzel, die die Pfadregel nicht besteht, umfasst nichts.
        foreach (var root in new[] { "", "C:", @"\\server\share", @"\\?\C:\proj", "proj", @"C:\x\*" })
            Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(@"C:\proj\a.md", root, NoWorkfile).DeniedReason);

        // Eine unnormalisierte, aber gültige Wurzel wirkt wie ihre normalisierte Form.
        Assert.Equal(@"C:\proj\a.md", SessionPaths.CheckPreview(@"C:\proj\a.md", @"C:/proj/docs/..", NoWorkfile).Path);
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(@"C:\proj2\a.md", @"C:\proj.", NoWorkfile).DeniedReason);
    }

    [Fact]
    public void Workfile_außerhalb_ist_erlaubt_mit_geprüftem_Pfad()
    {
        var seen = new List<string>();
        var access = SessionPaths.CheckPreview(@"D:\x\..\pläne\plan.md", Root, p => { seen.Add(p); return true; });
        Assert.Equal(((string?)@"D:\pläne\plan.md", (string?)null), (access.Path, access.DeniedReason));
        Assert.Equal([@"D:\pläne\plan.md"], seen);   // nie der rohe Pfad

        var calls = 0;
        var inside = SessionPaths.CheckPreview(@"C:\proj\docs\plan.md", Root, _ => { calls++; return false; });
        Assert.Equal(@"C:\proj\docs\plan.md", inside.Path);
        Assert.Equal(0, calls);                      // im Arbeitsordner wird isWorkfile nicht gefragt
    }

    [Fact]
    public void Gesperrter_Pfad_fragt_isWorkfile_nie()
    {
        var calls = 0;
        foreach (var raw in new[] { @"C:\proj\x.md:strom", @"\\server\share\x.md", "", @"C:\proj\NUL", @"D:\x\NUL\." })
        {
            var access = SessionPaths.CheckPreview(raw, Root, _ => { calls++; return true; });
            Assert.Equal(((string?)null, (string?)SessionPaths.Blocked), (access.Path, access.DeniedReason));
        }
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Ohne_Arbeitsordner_nur_Workfiles()
    {
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckPreview(@"C:\proj\a.md", null, NoWorkfile).DeniedReason);
        Assert.Equal(@"C:\proj\a.md", SessionPaths.CheckPreview(@"C:\proj\a.md", null, _ => true).Path);
        Assert.Equal(((string?)null, (string?)SessionPaths.Blocked),
            (SessionPaths.CheckPreview(null, null, _ => true).Path, SessionPaths.CheckPreview(null, null, _ => true).DeniedReason));
        Assert.Equal(SessionPaths.Blocked, SessionPaths.CheckPreview(null, Root, _ => true).DeniedReason);
    }

    [Fact]
    public void Grund_nennt_nie_den_Pfad()
    {
        Assert.Equal("außerhalb des Arbeitsordners", SessionPaths.OutsideRoot);
        Assert.Equal("Pfad gesperrt", SessionPaths.Blocked);
        foreach (var row in Denied)
        {
            var raw = (string)row[0];
            var reason = SessionPaths.CheckPreview(raw, (string?)row[1], NoWorkfile).DeniedReason;
            Assert.NotNull(reason);
            if (raw.Trim().Length > 0) Assert.DoesNotContain(raw.Trim(), reason, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("proj", reason, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(@"\", reason);
        }
    }

    [Theory]
    [InlineData(@"C:\proj\x.md:strom")]
    [InlineData(@"C:\proj\x.md::$DATA")]
    [InlineData(@"C:\proj\a.md:")]
    [InlineData(@"C:/proj/x.md:strom")]
    [InlineData(@"C:\proj\x.md:strom. ")]
    [InlineData(@"\\server\share\x.md")]
    [InlineData(@"\\?\C:\proj\x.md")]
    [InlineData(@"C:proj\x.md")]
    [InlineData(@"C:\proj\NUL\.")]          // kein Fixpunkt: die nächste Normalisierung machte \\.\NUL daraus
    [InlineData(@"C:\proj\NUL\x\..")]
    [InlineData(@"C:\proj\nul...\.")]
    [InlineData(@"C:\proj\NUL .\.")]
    [InlineData("")]
    [InlineData(null)]
    public void CheckFilePath_sperrt_Datenströme_und_was_die_Pfadregel_sperrt(string? raw)
    {
        Assert.Null(SessionPaths.CheckFilePath(raw));
    }

    [Theory]
    [InlineData(@"C:/proj/docs/../plan.md", @"C:\proj\plan.md")]
    [InlineData(@"C:\proj\plan.md. ", @"C:\proj\plan.md")]
    [InlineData(@"C:\proj\a %PATH% & ^ ! [1] ä.md", @"C:\proj\a %PATH% & ^ ! [1] ä.md")]
    [InlineData(@"C:\PROGRA~1\x.txt", @"C:\PROGRA~1\x.txt")]   // kein Dateizugriff: Kurzname bleibt Kurzname
    [InlineData(@"C:\proj\a:b\..\x.md", @"C:\proj\x.md")]      // „:“ in einem weggekürzten Segment: das Ergebnis zählt
    public void CheckFilePath_normalisiert_wie_die_Pfadregel(string raw, string expected)
    {
        Assert.Equal(expected, SessionPaths.CheckFilePath(raw));
        Assert.Equal(UrlPolicy.CheckLocalPath(raw), SessionPaths.CheckFilePath(raw));   // ohne Datenstrom wie die Pfadregel
    }

    [Fact]
    public void Null_Zeichen_ist_gesperrt()
    {
        // Als Fact, nicht als Theorie: ein Null-Zeichen im Anzeigenamen eines Testfalls verträgt nicht jeder Testadapter.
        Assert.Null(SessionPaths.CheckFilePath("C:\\proj\\x\0.md"));
        Assert.Equal(SessionPaths.Blocked, SessionPaths.CheckPreview("C:\\proj\\x\0.md", Root, _ => true).DeniedReason);
    }

    [Theory]
    [InlineData(@"C:\proj\a.md", @"C:\proj", true)]
    [InlineData(@"C:\proj2\a.md", @"C:\proj", false)]
    [InlineData(@"C:\proj", @"C:\proj", false)]
    [InlineData(@"C:\proj\", @"C:\proj", false)]
    [InlineData(@"C:\PROJ\a.md", @"C:\proj", true)]
    [InlineData(@"C:\proj\a.md", @"C:\proj\", true)]
    [InlineData(@"C:\a.md", @"C:\", true)]
    [InlineData(@"C:\", @"C:\", false)]
    [InlineData(@"D:\proj\a.md", @"C:\proj", false)]
    [InlineData(@"C:\proj\a.md", "", false)]
    [InlineData(@"C:\proj\a.md", "C:", false)]
    // Groß-/Kleinschreibung nur für A–Z, alle anderen Zeichen genau.
    [InlineData("C:\\Daten\\\u039CC\\x.md", "C:\\Daten\\\u00B5C", false)]   // griechisches My gegen Mikrozeichen
    [InlineData("C:\\DATEN\\\u00B5C\\x.md", "C:\\daten\\\u00B5C", true)]    // A–Z gefaltet, µ gleich geschrieben
    [InlineData("C:\\\u017Frc\\x.md", @"C:\src", false)]                    // langes s U+017F: char.ToUpperInvariant macht S daraus
    [InlineData(@"C:\Prüfung\x.md", @"C:\Prüfung", true)]
    [InlineData(@"C:\PRÜFUNG\x.md", @"C:\Prüfung", false)]                  // strenger: Ü und ü gelten als verschieden
    [InlineData(@"C:\PRüFUNG\x.md", @"C:\prüfung", true)]
    [InlineData(@"C:\a~b\x.md", @"C:\a^b", false)]                         // ^ und ~, [ und { unterscheidet nur Bit 0x20,
    [InlineData(@"C:\a{b\x.md", @"C:\a[b", false)]                         // sind aber keine Buchstaben
    public void IsUnder_mit_Ordnergrenze(string path, string root, bool expected)
    {
        Assert.Equal(expected, SessionPaths.IsUnder(path, root));
    }

    [Theory]
    [InlineData(@"C:\proj\docs\plan.md", @"C:\proj", @"docs\plan.md")]
    [InlineData(@"C:\Proj\Docs\Plan.md", @"C:\proj", @"Docs\Plan.md")]   // Schreibweise der Datei
    [InlineData(@"C:\proj\docs\plan.md", @"C:\proj\", @"docs\plan.md")]
    [InlineData(@"C:\a\b.md", @"C:\", @"a\b.md")]
    [InlineData(@"C:\proj2\plan.md", @"C:\proj", null)]
    [InlineData(@"C:\proj", @"C:\proj", null)]
    [InlineData(@"C:\proj\", @"C:\proj", null)]
    [InlineData(@"D:\proj\a.md", @"C:\proj", null)]
    [InlineData(@"C:\proj\a.md", null, null)]
    [InlineData("C:\\Daten\\\u039CC\\x.md", "C:\\Daten\\\u00B5C", null)]    // nur A–Z ohne Groß-/Kleinschreibung
    [InlineData(@"C:\PRüFUNG\Docs\x.md", @"C:\prüfung", @"Docs\x.md")]
    public void Relative(string path, string? root, string? expected)
    {
        Assert.Equal(expected, SessionPaths.Relative(path, root));
    }

    // Endpfade (GetFinalPathNameByHandleW, Rohform \\?\…) vergleicht IsUnderFinalPath genau (ordinal): Windows liefert
    // die Schreibweise der Platte für Datei und Wurzel mit denselben Flags.
    [Theory]
    [InlineData(@"\\?\C:\proj\a.md", @"\\?\C:\proj", true)]
    [InlineData(@"\\?\C:\proj\a.md", @"\\?\C:\proj\", true)]             // Wurzel mit „\“ am Ende
    [InlineData(@"\\?\C:\proj\docs\x\y.md", @"\\?\C:\proj", true)]
    [InlineData(@"\\?\C:\proj2\a.md", @"\\?\C:\proj", false)]            // Geschwisterordner mit gleichem Anfang
    [InlineData(@"\\?\C:\proj", @"\\?\C:\proj", false)]                  // die Wurzel selbst
    [InlineData(@"\\?\C:\proj\", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\proj", @"\\?\C:\proj\", false)]
    [InlineData(@"\\?\C:\a.md", @"\\?\C:\", true)]                       // Laufwerkswurzel
    [InlineData(@"\\?\C:\proj\a.md", @"\\?\C:", true)]                   // Laufwerk ohne „\“
    [InlineData(@"\\?\D:\proj\a.md", @"\\?\C:\", false)]
    [InlineData(@"\\?\C:\Proj\a.md", @"\\?\C:\proj", false)]             // andere Schreibweise: genau
    [InlineData(@"\\?\c:\proj\a.md", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\Prüfung\a.md", @"\\?\C:\Prüfung", true)]
    [InlineData(@"\\?\UNC\server\share\proj\a.md", @"\\?\UNC\server\share\proj", true)]
    [InlineData(@"\\?\UNC\server\share\proj2\a.md", @"\\?\UNC\server\share\proj", false)]
    [InlineData(@"\\?\UNC\server\share\proj\a.md", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\proj\a.md", @"\\?\UNC\server\share\proj", false)]
    [InlineData(@"\\?\C:\proj\..\geheim.md", @"\\?\C:\proj", false)]     // „..“ und „.“ als Segment: nie darunter
    [InlineData(@"\\?\C:\proj\.\a.md", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\proj\a\..", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\proj\a/../../geheim.md", @"\\?\C:\proj", false)]
    [InlineData(@"\\?\C:\proj\\a.md", @"\\?\C:\proj", false)]            // leeres Segment
    [InlineData(@"\\?\C:\proj\a..md", @"\\?\C:\proj", true)]             // Punkte im Namen sind erlaubt
    [InlineData(@"\\?\C:\proj\...", @"\\?\C:\proj", true)]
    [InlineData(@"\\?\C:\proj\a.md", "", false)]                          // leere Wurzel umfasst nichts
    [InlineData("", @"\\?\C:\proj", false)]
    [InlineData(@"C:\proj\a.md", @"C:\proj", true)]                        // genau, auch ohne \\?\ (nur Zeichenketten)
    public void IsUnderFinalPath_genau_mit_Ordnergrenze(string finalPath, string finalRoot, bool expected)
    {
        Assert.Equal(expected, SessionPaths.IsUnderFinalPath(finalPath, finalRoot));
    }

    [Fact]
    public void IsUnderFinalPath_ohne_Wurzel_oder_Pfad()
    {
        Assert.Throws<ArgumentNullException>(() => SessionPaths.IsUnderFinalPath(null!, @"\\?\C:\proj"));
        Assert.Throws<ArgumentNullException>(() => SessionPaths.IsUnderFinalPath(@"\\?\C:\proj\a.md", null!));
    }

    // Endpfad-Regel der App: nach CheckPreview, einmal öffnen, Endpfad
    // auf diesem Handle; liegt er nicht unter dem Endpfad der Wurzel, gilt nur noch die Workfile-Ausnahme mit dem
    // geprüften Pfad (nie dem Endpfad). Fehlt ein Endpfad, ist die Regel nicht bestanden.
    [Fact]
    public void CheckFinalPath_Endpfad_unter_der_Wurzel_oder_Workfile()
    {
        var asked = new List<string>();
        Func<string, bool> workfile = p => { asked.Add(p); return p == @"C:\proj\link\x.md"; };

        Assert.Equal(new PreviewAccess(@"C:\proj\a.md", null),
            SessionPaths.CheckFinalPath(@"C:\proj\a.md", @"\\?\C:\proj\a.md", @"\\?\C:\proj", workfile));
        Assert.Empty(asked);                                                  // darunter: Workfiles nicht gefragt

        // Junction im Arbeitsordner nach außen: Endpfad außerhalb → nur als Workfile (13.6), gefragt mit dem geprüften Pfad.
        Assert.Equal(new PreviewAccess(null, SessionPaths.OutsideRoot),
            SessionPaths.CheckFinalPath(@"C:\proj\link\y.md", @"\\?\C:\aussen\y.md", @"\\?\C:\proj", workfile));
        Assert.Equal(new PreviewAccess(@"C:\proj\link\x.md", null),
            SessionPaths.CheckFinalPath(@"C:\proj\link\x.md", @"\\?\C:\aussen\x.md", @"\\?\C:\proj", workfile));
        Assert.Equal([@"C:\proj\link\y.md", @"C:\proj\link\x.md"], asked);

        // Geschwisterordner und andere Schreibweise des Endpfads: außerhalb.
        Assert.Equal(SessionPaths.OutsideRoot,
            SessionPaths.CheckFinalPath(@"C:\proj2\a.md", @"\\?\C:\proj2\a.md", @"\\?\C:\proj", workfile).DeniedReason);
        Assert.Equal(SessionPaths.OutsideRoot,
            SessionPaths.CheckFinalPath(@"C:\proj\a.md", @"\\?\C:\Proj\a.md", @"\\?\C:\proj", workfile).DeniedReason);
    }

    [Fact]
    public void CheckFinalPath_ohne_Endpfad_nur_Workfiles()
    {
        Func<string, bool> workfile = p => p == @"C:\proj\w.md";
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckFinalPath(@"C:\proj\a.md", null, @"\\?\C:\proj", workfile).DeniedReason);
        Assert.Equal(SessionPaths.OutsideRoot, SessionPaths.CheckFinalPath(@"C:\proj\a.md", @"\\?\C:\proj\a.md", null, workfile).DeniedReason);
        Assert.Equal(@"C:\proj\w.md", SessionPaths.CheckFinalPath(@"C:\proj\w.md", null, null, workfile).Path);
        Assert.Throws<ArgumentNullException>(() => SessionPaths.CheckFinalPath(null!, null, null, workfile));
        Assert.Throws<ArgumentNullException>(() => SessionPaths.CheckFinalPath(@"C:\proj\a.md", null, null, null!));
    }

    [Fact]
    public void PathComparer_faltet_wie_die_Ordnergrenze_nur_A_bis_Z()
    {
        var c = SessionPaths.PathComparer;
        Assert.True(c.Equals(@"C:\A\b.md", @"c:\a\B.MD"));
        Assert.Equal(c.GetHashCode(@"C:\A\b.md"), c.GetHashCode(@"c:\a\B.MD"));
        Assert.True(c.Equals(@"C:\Prüfung\a.md", @"c:\prüfung\A.MD"));                 // Umlaut gleich geschrieben
        Assert.Equal(c.GetHashCode(@"C:\Prüfung\a.md"), c.GetHashCode(@"c:\prüfung\A.MD"));
        Assert.False(c.Equals("D:\\notes\\\u039CC.md", "D:\\notes\\\u00B5C.md"));     // griechisches My gegen Mikrozeichen
        Assert.False(c.Equals(@"C:\PRÜFUNG\a.md", @"C:\Prüfung\a.md"));                // Ü und ü wie in IsUnder verschieden
        Assert.False(c.Equals("C:\\\u017Frc\\a.md", @"C:\src\a.md"));                 // langes s U+017F
        Assert.False(c.Equals(@"C:\a~b", @"C:\a^b"));                                  // nur Bit 0x20, keine Buchstaben
        Assert.False(c.Equals(@"C:\a", @"C:\a\"));
        Assert.True(c.Equals(null, null));
        Assert.False(c.Equals(@"C:\a", null));
        Assert.Equal(2, new HashSet<string>(["D:\\notes\\\u00B5C.md", "D:\\notes\\\u039CC.md", @"d:\NOTES\" + "\u00B5c.MD"], c).Count);
    }
}
