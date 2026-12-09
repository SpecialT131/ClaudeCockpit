// JsonTests.cs – abgesicherte Leser für JSON (Text/Json.cs): einsame UTF-16-Ersatzzeichen werfen nie
// Stand: 2026-10-24
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Tests;

public sealed class JsonTests
{
    private static JsonElement Value(string jsonLiteral)
    {
        using var doc = JsonDocument.Parse(jsonLiteral);
        return doc.RootElement.Clone();
    }

    // Spalten: JSON-Text, Ergebnis streng (null = ungültig), Ergebnis ersetzend
    [Theory]
    [InlineData("""
        "a\ud800b"
        """, null, "a�b")]                     // hohes Ersatzzeichen allein
    [InlineData("""
        "a\udc00b"
        """, null, "a�b")]                     // tiefes Ersatzzeichen allein
    [InlineData("""
        "abc\ud83d"
        """, null, "abc�")]                    // abgeschnittenes Paar am Ende
    [InlineData("""
        "😀"
        """, "\U0001F600", "\U0001F600")]           // gültiges Paar
    [InlineData("""
        "\ud800\ud800"
        """, null, "��")]                 // zwei hohe hintereinander
    [InlineData("""
        "\udc00😀"
        """, null, "�\U0001F600")]             // tiefes allein vor einem gültigen Paar
    [InlineData("""
        "x\n\"\\\/\tä\ud800"
        """, null, "x\n\"\\/\tä�")]            // übrige Escapes bleiben richtig
    [InlineData("""
        "😀 ä\udfff"
        """, null, "\U0001F600 ä�")]           // rohe Zeichen neben einem Escape
    public void Einsame_Ersatzzeichen_sind_streng_ungültig_und_werden_sonst_ersetzt(string json, string? strict, string replaced)
    {
        var v = Value(json.Trim());
        Assert.Equal(strict is not null, v.TryGetString(out var s));
        Assert.Equal(strict, s);
        Assert.Equal(replaced, v.GetStringOrReplacement());
    }

    [Fact]
    public void Nur_Zeichenketten_sind_Text()
    {
        Assert.False(Value("12").TryGetString(out var s));
        Assert.Null(s);
        Assert.Null(Value("null").GetStringOrReplacement());
        Assert.Null(Value("[\"a\"]").GetStringOrReplacement());
    }

    [Fact]
    public void Feldzugriffe_werfen_bei_einsamen_Ersatzzeichen_nicht()
    {
        var e = Value("""{"t":"a\ud800","n":5,"l":"\udc00","ok":"x"}""");
        Assert.Equal("a�", e.Str("t"));
        Assert.Null(e.StrictStr("t"));
        Assert.Equal("5", e.StrictStr("n"));    // Zahlen weiter als Text, wie Str
        Assert.Equal("x", e.StrictStr("ok"));
        Assert.Equal(0, e.Long("l"));
        Assert.Equal("�", Json.Compact(e.GetProperty("l")));
        Assert.Equal("�", e.ObjOrJsonString("l")!.Value.GetStringOrReplacement());
    }

    [Fact]
    public void Ungültiger_Name_stört_die_Suche_nach_anderen_Feldern_nicht()
    {
        // TryGetProperty sucht von hinten und dekodiert dabei jeden Namen, der bis zum ersten Escape gleich anfängt
        // und roh mindestens so lang ist wie der gesuchte: „t\ud800“ beim Suchen nach „type“ → wirft.
        var e = Value("""{"type":"input","ab":1,"ab":2,"t\ud800":1,"a\ud800":0}""");
        Assert.True(e.TryGet("type", out var type));
        Assert.Equal("input", type.GetString());
        Assert.Equal("input", e.Str("type"));
        Assert.False(e.TryGet("t", out _));
        Assert.False(e.TryGet("tx", out _));
        Assert.True(e.TryGet("ab", out var ab));  // TryGetProperty wirft an „a\ud800“, gesucht wird weiter
        Assert.Equal(2, ab.GetInt32());           // doppelte Namen: der letzte gilt, wie bei TryGetProperty
        Assert.Null(e.Obj("ab"));
        Assert.False(e.Bool("tx"));
    }

    [Fact]
    public void Ungültiger_Name_wird_ersetzt()
    {
        var names = Value("""{"a\ud800":1,"b":2}""").EnumerateObject().Select(p => p.NameOrReplacement()).ToList();
        Assert.Equal(["a�", "b"], names);
    }

    [Fact]
    public void TextOf_liefert_nur_nicht_leeren_Text()   // ein Helfer für AttentionText und Hauptprotokoll
    {
        var e = Value("""{"t":"Hallo","leer":"","raum":" \n ","zahl":5,"obj":{},"null":null,"kaputt":"a\ud800"}""");
        Assert.Equal("Hallo", e.TextOf("t"));
        Assert.Null(e.TextOf("leer"));
        Assert.Null(e.TextOf("raum"));
        Assert.Null(e.TextOf("zahl"));      // anders als Str: Zahlen sind kein Text
        Assert.Null(e.TextOf("obj"));
        Assert.Null(e.TextOf("null"));
        Assert.Null(e.TextOf("fehlt"));
        Assert.Equal("a�", e.TextOf("kaputt"));   // ersetzend
        Assert.Null(Value("[1]").TextOf("t"));
    }
}
