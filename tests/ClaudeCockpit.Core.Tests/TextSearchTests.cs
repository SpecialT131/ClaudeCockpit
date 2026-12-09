// TextSearchTests.cs – Inhaltssuche je Zeile, Ausschnitte und Rang der Dateinamentreffer der Ordnersuche
// Stand: 2026-10-25
using System.Text;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TextSearchTests
{
    [Fact]
    public void Treffer_je_Zeile_ohne_Groß_und_Kleinschreibung()
    {
        var hits = TextSearch.FindInText("Erste Zeile\r\nZweite mit Runbook\n    Dritte runbook runbook", "RUNBOOK", 20);
        Assert.Equal([new LineHit(2, "Zweite mit Runbook", 11, 7), new LineHit(3, "Dritte runbook runbook", 7, 7)], hits);
    }

    [Fact]
    public void Umlaute_ohne_Groß_und_Kleinschreibung()
    {
        Assert.Equal([new LineHit(1, "Größe", 0, 5)], TextSearch.FindInText("Größe", "GRÖßE", 20));
        Assert.Empty(TextSearch.FindInText("Größe", "GRÖSSE", 20));   // ß gegen SS zählt nicht (OrdinalIgnoreCase)
    }

    [Fact]
    public void Höchstens_maxHits()
    {
        var text = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"Zeile {i} mit Treffer"));
        var hits = TextSearch.FindInText(text, "treffer", 20);
        Assert.Equal(20, hits.Count);
        Assert.Equal(Enumerable.Range(1, 20), hits.Select(h => h.Line));
        Assert.Empty(TextSearch.FindInText(text, "treffer", 0));
    }

    [Fact]
    public void Nur_der_erste_Treffer_einer_Zeile_zählt()
    {
        Assert.Equal([new LineHit(1, "a x b x", 2, 1)], TextSearch.FindInText("a x b x", "x", 20));
    }

    [Fact]
    public void Zeilennummern_zählen_jedes_Zeilenende_und_letzte_Zeile_ohne_Umbruch()
    {
        var hits = TextSearch.FindInText("\n\r\nx\n\nx", "x", 20);
        Assert.Equal([3, 5], hits.Select(h => h.Line));
        Assert.All(hits, h => Assert.Equal("x", h.Snippet));   // „\r“ am Zeilenende gehört nicht zum Ausschnitt
    }

    [Fact]
    public void Ausschnitt_langer_Zeile()
    {
        var line = new string('x', 1000) + "Treffer" + new string('y', 1000);
        var hit = Assert.Single(TextSearch.FindInText(line, "treffer", 20));
        Assert.True(hit.Snippet.Length <= TextSearch.MaxSnippetChars);
        Assert.Equal(TextSearch.MaxSnippetChars, hit.Snippet.Length);
        Assert.StartsWith("…", hit.Snippet);
        Assert.EndsWith("…", hit.Snippet);
        Assert.Equal("Treffer", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        Assert.Equal(1, hit.Line);
    }

    [Fact]
    public void Ausschnitt_am_Anfang_und_am_Ende_einer_langen_Zeile()
    {
        var start = Assert.Single(TextSearch.FindInText("Treffer" + new string('y', 500), "treffer", 20));
        Assert.Equal((0, 7), (start.MatchStart, start.MatchLength));
        Assert.False(start.Snippet.StartsWith('…'));
        Assert.EndsWith("…", start.Snippet);
        Assert.Equal(TextSearch.MaxSnippetChars, start.Snippet.Length);

        var end = Assert.Single(TextSearch.FindInText(new string('x', 500) + "Treffer", "treffer", 20));
        Assert.StartsWith("…", end.Snippet);
        Assert.EndsWith("Treffer", end.Snippet);
        Assert.Equal("Treffer", end.Snippet.Substring(end.MatchStart, end.MatchLength));
        Assert.True(end.Snippet.Length <= TextSearch.MaxSnippetChars);
    }

    [Fact]
    public void Treffer_länger_als_der_Ausschnitt_endet_am_Ausschnitt()
    {
        var query = new string('q', 200);
        var hit = Assert.Single(TextSearch.FindInText(new string('x', 100) + query + new string('y', 100), query, 20));
        Assert.True(hit.Snippet.Length <= TextSearch.MaxSnippetChars);
        Assert.True(hit.MatchStart + hit.MatchLength <= hit.Snippet.Length);
        Assert.EndsWith("…", hit.Snippet);
        Assert.Equal(hit.Snippet.Length - 1, hit.MatchStart + hit.MatchLength);   // bis vor das „…“
        Assert.All(hit.Snippet.Substring(hit.MatchStart, hit.MatchLength), c => Assert.Equal('q', c));
    }

    [Theory]
    [InlineData("", 200, "x")]       // Beispiel des Plans: Fenster beginnt vor einer hohen Hälfte
    [InlineData("", 200, "zx")]      // Fenster begänne auf einer tiefen Hälfte
    [InlineData("xy", 200, "")]      // Fenster endete hinter einer hohen Hälfte
    [InlineData("x", 200, "")]
    public void Ausschnitt_teilt_kein_Ersatzpaar(string before, int emojis, string after)
    {
        var text = before + string.Concat(Enumerable.Repeat("😀", emojis)) + after;
        var hit = Assert.Single(TextSearch.FindInText(text, "x", 20));
        Assert.Equal(string.Concat(hit.Snippet.EnumerateRunes()), hit.Snippet);
        Assert.True(hit.Snippet.Length <= TextSearch.MaxSnippetChars);
        Assert.Equal("x", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        Assert.DoesNotContain('�', hit.Snippet);
    }

    [Fact]
    public void Zeile_von_5_MB()
    {
        var half = new string('a', 2_500_000);
        var hit = Assert.Single(TextSearch.FindInText(half + "Treffer" + half, "treffer", 20));
        Assert.True(hit.Snippet.Length <= TextSearch.MaxSnippetChars);
        Assert.Equal("Treffer", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
    }

    [Fact]
    public void Leere_Suche()
    {
        Assert.Empty(TextSearch.FindInText("abc\ndef", "", 20));
        Assert.Empty(TextSearch.FindInText("", "abc", 20));
    }

    [Fact]
    public void Führender_Leerraum_fällt_weg_außer_der_Treffer_liegt_darin()
    {
        Assert.Equal([new LineHit(1, "Wort", 0, 4)], TextSearch.FindInText("\t  Wort", "wort", 20));
        var inLead = Assert.Single(TextSearch.FindInText("a\n    b", "  b", 20));
        Assert.Equal("  b", inLead.Snippet.Substring(inLead.MatchStart, inLead.MatchLength));
        Assert.Equal(2, inLead.Line);
    }

    [Fact]
    public void Kurze_Zeile_mit_viel_Leerraum_bleibt_ganz()
    {
        var line = new string(' ', 100) + new string('w', 150);   // 250 Zeichen, ohne Leerraum 150
        var hit = Assert.Single(TextSearch.FindInText(line, "w", 20));
        Assert.Equal((new string('w', 150), 0, 1), (hit.Snippet, hit.MatchStart, hit.MatchLength));
    }

    [Theory]
    [InlineData(@"docs\runbooks\release.md", "runbook", 1)]
    [InlineData(@"docs\runbooks\release.md", "release", 2)]
    [InlineData(@"docs\runbooks\release.md", "RELEASE.MD", 2)]
    [InlineData(@"docs\runbooks\release.md", "docs/run", 1)]   // „/“ gilt als „\“
    [InlineData(@"docs\runbooks\release.md", @"s\rel", 1)]
    [InlineData("docs/runbooks/release.md", "release", 2)]       // auch im Pfad
    [InlineData(@"plan\plan.md", "plan", 2)]
    [InlineData("a.md", "x", 0)]
    [InlineData("a.md", "", 0)]
    [InlineData(@"Größe\daten.csv", "GRÖßE", 1)]
    public void NameMatchRank(string relPath, string query, int expected)
    {
        Assert.Equal(expected, TextSearch.NameMatchRank(relPath, query));
    }

    [Fact]
    public void Grenzen_der_Suche()
    {
        Assert.Equal((160, 20), (TextSearch.MaxSnippetChars, TextSearch.MaxHitsPerFile));
        Assert.Equal((200, 1024 * 1024, 250, 250),
            (SearchLimits.MaxResults, SearchLimits.MaxContentFileBytes, SearchLimits.TypingPauseMs, SearchLimits.BatchIntervalMs));
    }

    [Fact]
    public void Ausschnitte_sind_immer_gültiges_UTF16()
    {
        // Zufällige Zeilen aus Emojis, Umlauten und ASCII: jeder Ausschnitt besteht aus ganzen Zeichen.
        var random = new Random(4711);
        string[] parts = ["😀", "ä", "x", " ", "y", "𝄞"];
        for (var round = 0; round < 200; round++)
        {
            var sb = new StringBuilder();
            var count = random.Next(1, 400);
            for (var i = 0; i < count; i++) sb.Append(parts[random.Next(parts.Length)]);
            foreach (var hit in TextSearch.FindInText(sb.ToString(), "y", 20))
            {
                Assert.Equal(string.Concat(hit.Snippet.EnumerateRunes()), hit.Snippet);
                Assert.True(hit.Snippet.Length <= TextSearch.MaxSnippetChars);
                Assert.Equal("y", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
            }
        }
    }
}
