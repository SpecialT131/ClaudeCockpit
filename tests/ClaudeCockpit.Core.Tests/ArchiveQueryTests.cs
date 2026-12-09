// ArchiveQueryTests.cs – Suchbegriffe des Archivs: Zerlegen, MATCH-Ausdruck, Faltung wie FTS5 trigram, Fundstellen im Text
// Stand: 2026-11-06
using System.Text;
using ClaudeCockpit.Core.Archive;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveQueryTests
{
    [Fact]
    public void Kurzer_Begriff_ergibt_Hinweis()
    {
        Assert.Equal("Jeder Suchbegriff braucht mindestens 3 Zeichen.", ArchiveQuery.Parse("Lader ab").Error);
        Assert.Equal("Jeder Suchbegriff braucht mindestens 3 Zeichen.", ArchiveQuery.Parse("\"ä\"").Error);
        // Zwei Emoji sind vier UTF-16-Zeichen, aber nur zwei Zeichen für FTS5 (Codepunkte).
        Assert.NotNull(ArchiveQuery.Parse("😀😀").Error);
        Assert.Null(ArchiveQuery.Parse("😀😀😀").Error);
        Assert.Null(ArchiveQuery.Parse("abc").Error);

        var empty = ArchiveQuery.Parse("   ");
        Assert.True(empty.IsEmpty);
        Assert.Null(empty.Error);
    }

    [Fact]
    public void Leerraum_trennt_und_Anfuehrungszeichen_bilden_eine_Phrase()
    {
        var q = ArchiveQuery.Parse("  Lader  \"und Übung\" C:\\src\\Core ");
        Assert.Equal(["Lader", "und Übung", "C:/src/Core"], q.Terms);
        Assert.Null(q.Error);
        Assert.False(q.IsEmpty);
        Assert.Equal("\"Lader\" AND \"und Übung\" AND \"C:/src/Core\"", q.ToMatch());

        // Offenes Anführungszeichen: Phrase bis zum Ende; leere Phrase entfällt; " in einem Begriff wird verdoppelt.
        Assert.Equal(["abc def"], ArchiveQuery.Parse("\"abc def").Terms);
        Assert.Equal(["abc"], ArchiveQuery.Parse("\"\" abc").Terms);
        Assert.Equal("\"a\"\"b\"", new ArchiveQuery(["a\"b"], null).ToMatch());
    }

    [Fact]
    public void Find_liefert_jedes_Vorkommen_ohne_Ueberlappung()
    {
        var q = ArchiveQuery.Parse("LACEMENT abc");
        var found = ArchiveQuery.Find("AgentWindowPlacement und abcabc aaaa", q);
        Assert.Equal([(12, 8), (25, 3), (28, 3)], found.ToList());
        Assert.Equal([(0, 3)], ArchiveQuery.Find("aaaa", ArchiveQuery.Parse("aaa")).ToList());
        Assert.Empty(ArchiveQuery.Find("Aepfel", ArchiveQuery.Parse("äpfel")));
        Assert.Equal([(0, 5)], ArchiveQuery.Find("ÄPFEL", ArchiveQuery.Parse("äpfel")).ToList());
    }

    /// <summary>Je Zeichen b der Stichprobe eine Zeile „qq‹b›“; je Zeichen a die Frage „qq‹a›“. FTS5 findet die Zeile
    /// genau dann, wenn Find in ihr ein Vorkommen findet – damit stimmt die Faltung von Fold mit der des Tokenizers
    /// überein (Latin-1, Latin Extended A/B, Griechisch, Kyrillisch, ß/ẞ, İ/ı, ſ, µ, Kelvin, Ångström, Σ/σ/ς, Deseret,
    /// Emoji, U+FFFE/U+FFFF).</summary>
    [Fact]
    public void Vorkommen_stimmen_mit_FTS5_ueberein()
    {
        var sample = new List<string>();
        void Range(int from, int to)
        {
            for (var c = from; c <= to; c++) sample.Add(char.ConvertFromUtf32(c));
        }
        Range('A', 'Z');
        Range('a', 'z');
        Range(0x00A0, 0x024F);   // Latin-1, Latin Extended-A/B
        Range(0x0370, 0x03FF);   // Griechisch
        Range(0x0400, 0x04FF);   // Kyrillisch
        Range(0x1E9A, 0x1EA1);   // ẞ und Nachbarn
        foreach (var c in new[] { 0x2126, 0x212A, 0x212B, 0x2C00, 0x2C30, 0xA640, 0xA641, 0xFF21, 0xFF41, 0xFFFD, 0xFFFE, 0xFFFF })
            sample.Add(((char)c).ToString());
        Range(0x10400, 0x1044F); // Deseret (einzige Faltung außerhalb der BMP)
        sample.Add("😀");
        sample.Add("🅰");

        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Exec(db, "CREATE VIRTUAL TABLE t USING fts5(text, tokenize='trigram', content='', contentless_delete=1);");
        using (var tx = db.BeginTransaction())
        {
            using var insert = db.CreateCommand();
            insert.CommandText = "INSERT INTO t(rowid, text) VALUES($id, $text);";
            var id = insert.Parameters.Add("$id", SqliteType.Integer);
            var text = insert.Parameters.Add("$text", SqliteType.Text);
            for (var i = 0; i < sample.Count; i++)
            {
                id.Value = i + 1;
                text.Value = "qq" + sample[i];
                insert.ExecuteNonQuery();
            }
            tx.Commit();
        }

        var mismatches = new List<string>();
        using var match = db.CreateCommand();
        match.CommandText = "SELECT rowid FROM t WHERE t MATCH $q;";
        var qp = match.Parameters.Add("$q", SqliteType.Text);
        for (var a = 0; a < sample.Count; a++)
        {
            var query = new ArchiveQuery(["qq" + sample[a]], null);   // direkt: Parse trennte an Leerraum wie U+00A0
            Assert.Null(query.Error);
            qp.Value = query.ToMatch();
            var hits = new HashSet<long>();
            using (var reader = match.ExecuteReader())
                while (reader.Read()) hits.Add(reader.GetInt64(0));
            for (var b = 0; b < sample.Count; b++)
            {
                var fts = hits.Contains(b + 1);
                var find = ArchiveQuery.Find("qq" + sample[b], query).Count > 0;
                if (fts != find) mismatches.Add($"U+{char.ConvertToUtf32(sample[a], 0):X4} / U+{char.ConvertToUtf32(sample[b], 0):X4}: FTS5 {fts}, Find {find}");
            }
        }
        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches.Take(30)));

        // Bekannte Fälle ausdrücklich
        Assert.Equal("σσσ", ArchiveQuery.Fold("Σσς"));
        Assert.Equal("ßß", ArchiveQuery.Fold("ẞß"));
        Assert.Equal("İi", ArchiveQuery.Fold("İI"));
        Assert.Equal("äöü", ArchiveQuery.Fold("ÄÖÜ"));
        Assert.Equal("sμ", ArchiveQuery.Fold("ſµ"));
    }

    [Fact]
    public void Fold_aendert_die_Laenge_nie()
    {
        var s = new StringBuilder("AbcÄ\uD801\uDC00x\uD800y\uFFFF");
        var folded = ArchiveQuery.Fold(s.ToString());
        Assert.Equal(s.Length, folded.Length);
        Assert.Equal("abcä\uD801\uDC28x\uFFFDy\uFFFD", folded);
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
