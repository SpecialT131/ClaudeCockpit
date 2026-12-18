// UpdateNotesTests.cs – Tests zu UpdateNotes: Zeilen „SHA-256 …“ und „Signatur …“ in den
//                       Release-Notizen
//                       und der Auszug für die Anzeige.
// Stand: 2026-12-15
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateNotesTests
{
    private const string File = "ClaudeCockpit-Setup-1.5.1.exe";
    private static readonly string Hex = "0123456789ABCDEF" + "FEDCBA9876543210" + "0123456789ABCDEF" + "FEDCBA9876543210";
    private const string Id = "0123456789abcdef";
    private static readonly string B64 = new string('A', 86) + "==";

    private static string Body(string file = File, string? hex = null, string? id = null, string eol = "\n", string tail = "")
        => $"Neu: Updates.{tail}{eol}{eol}SHA-256 {file}: {hex ?? Hex}{tail}{eol}Signatur {file}: {id ?? Id} {B64}{tail}{eol}";

    [Fact]
    public void FindLines_findet_beide_Zeilen()
    {
        var lines = UpdateNotes.FindLines(Body(), File);
        Assert.NotNull(lines);
        Assert.Equal(Hex, lines!.Sha256Hex);
        Assert.Equal(Id, lines.KeyId);
        Assert.Equal(B64, lines.SignatureBase64);
    }

    [Fact]
    public void FindLines_CRLF_und_Leerzeichen_am_Ende()
    {
        var lines = UpdateNotes.FindLines(Body(eol: "\r\n", tail: "  "), File);
        Assert.NotNull(lines);
        Assert.Equal(Hex, lines!.Sha256Hex);
        Assert.Equal(Id, lines.KeyId);
        Assert.Equal(B64, lines.SignatureBase64);
    }

    [Fact]
    public void FindLines_null_wenn()
    {
        var sha = $"SHA-256 {File}: {Hex}\n";
        var sig = $"Signatur {File}: {Id} {B64}\n";
        Assert.Null(UpdateNotes.FindLines(sha + sha + sig, File));          // SHA doppelt
        Assert.Null(UpdateNotes.FindLines(sha + sig + sig, File));          // Signatur doppelt
        Assert.Null(UpdateNotes.FindLines(sha, File));                      // Signatur fehlt
        Assert.Null(UpdateNotes.FindLines(sig, File));                      // SHA fehlt
        Assert.Null(UpdateNotes.FindLines(Body(id: "0123456789ABCDEF"), File));   // Id groß
        Assert.Null(UpdateNotes.FindLines(Body(id: "0123456789abcde"), File));    // Id 15 Zeichen
        Assert.Null(UpdateNotes.FindLines(Body(hex: Hex[..63]), File));           // Hex 63 Zeichen
        Assert.Null(UpdateNotes.FindLines(Body(file: "ClaudeCockpit-Setup-1.5.0.exe"), File)); // andere Datei
        Assert.Null(UpdateNotes.FindLines(null, File));
    }

    [Fact]
    public void FindLines_ignoriert_Zeilen_anderer_Dateien()
    {
        var other = Body(file: "ClaudeCockpit-Setup-1.5.0.exe", hex: new string('a', 64), id: "fedcba9876543210");
        var lines = UpdateNotes.FindLines(other + Body(), File);
        Assert.NotNull(lines);
        Assert.Equal(Hex, lines!.Sha256Hex);
        Assert.Equal(Id, lines.KeyId);
    }

    [Fact]
    public void Excerpt_erster_Absatz_in_einer_Zeile()
    {
        Assert.Equal("Neu: A und B", UpdateNotes.Excerpt("Neu: A\nund B\n\nZweiter"));
    }

    [Fact]
    public void Excerpt_ueberspringt_fuehrende_Leerzeilen_und_CRLF()
    {
        Assert.Equal("Neu: A und B", UpdateNotes.Excerpt("\n\r\n\nNeu: A\r\nund B\r\n\r\nZweiter"));
    }

    [Fact]
    public void Excerpt_ersetzt_Steuerzeichen_durch_Leerzeichen()
    {
        Assert.Equal("A B C", UpdateNotes.Excerpt("A\u0007B\u001b C"));
    }

    [Fact]
    public void Excerpt_kuerzt_auf_400()
    {
        var e = UpdateNotes.Excerpt(new string('x', 500));
        Assert.Equal(400, e.Length);
        Assert.EndsWith("…", e);
        Assert.Equal(400, UpdateNotes.Excerpt(new string('x', 400)).Length);
    }

    [Fact]
    public void Excerpt_leer_wenn_nur_SHA_und_Signatur_oder_null()
    {
        Assert.Equal("", UpdateNotes.Excerpt($"SHA-256 {File}: {Hex}\nSignatur {File}: {Id} {B64}\n"));
        Assert.Equal("", UpdateNotes.Excerpt(null));
    }

    [Fact]
    public void Excerpt_laesst_SHA_und_Signatur_jeder_Datei_aus()
    {
        var body = $"Neu\nSHA-256 Fremd.exe: {Hex}\nSignatur Fremd.exe: {Id} {B64}\nmehr\n";
        Assert.Equal("Neu mehr", UpdateNotes.Excerpt(body));
    }

    [Fact]
    public void Excerpt_Tab_wird_Leerzeichen()
    {
        Assert.Equal("A B", UpdateNotes.Excerpt("A\tB"));
    }

    [Fact]
    public void Excerpt_zerschneidet_kein_Surrogatpaar()
    {
        var e = UpdateNotes.Excerpt(new string('x', 398) + "\U0001F600" + "yyyy");
        Assert.True(e.Length <= 400);
        Assert.EndsWith("…", e);
        for (var i = 0; i < e.Length; i++)
        {
            if (char.IsHighSurrogate(e[i])) { Assert.True(i + 1 < e.Length && char.IsLowSurrogate(e[i + 1])); i++; }
            else Assert.False(char.IsLowSurrogate(e[i]));
        }
    }

    [Fact]
    public void FindLines_Dateiname_ordinal_gross_klein()
    {
        Assert.Null(UpdateNotes.FindLines(Body(), File.ToUpperInvariant()));
    }

    [Fact]
    public void FindLines_Tab_am_Zeilenende_wird_toleriert()
    {
        var lines = UpdateNotes.FindLines(Body(tail: "\t"), File);
        Assert.NotNull(lines);
        Assert.Equal(Hex, lines!.Sha256Hex);
    }

    [Fact]
    public void FindLines_null_Eingabe_und_Excerpt_werfen_nie()
    {
        Assert.Null(UpdateNotes.FindLines(null, File));
        Assert.Null(UpdateNotes.FindLines("", File));
        Assert.Equal("", UpdateNotes.Excerpt(""));
    }
}
