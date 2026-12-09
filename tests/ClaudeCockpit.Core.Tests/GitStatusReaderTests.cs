// GitStatusReaderTests.cs – Zerlegen der git-Ausgabe (status --porcelain=v2 -z, log, diff, --version) und Zusammenführen
//                           zur Git-Anzeige (GitStatusReader.Combine); die git-Texte der Hinweise (HostTexts)
// Stand: 2026-12-08
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Git;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class GitStatusReaderTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);

    private static DiffLine Line(string op, string text) => new(op, text);

    private static GitStatusParse Status(params GitStatusEntry[] entries) => new("abcdef1234567", "main", null, 0, 0, entries);

    private static GitSnapshot Combine(GitStatusParse status, string repoRoot = @"C:\repo", string? workingDir = @"C:\repo") =>
        GitStatusReader.Combine(status, [], repoRoot, workingDir, _ => [], version: 1, at: T0);

    // ------------------------------------------------------------------ status

    [Fact]
    public void Status_mit_Upstream_Umlauten_Umbenennung_Konflikt_und_neuer_Datei()   // -z, Pfade roh
    {
        var z = string.Join('\0',
            "# branch.oid 1234567890abcdef1234567890abcdef12345678", "# branch.head main",
            "# branch.upstream origin/main", "# branch.ab +1 -2",
            "1 .M N... 100644 100644 100644 aaaa bbbb docs/plän ä.md",
            "2 R. N... 100644 100644 100644 aaaa bbbb R100 neu & %x% [1].md", "alt.md",
            "u UU N... 100644 100644 100644 100644 h1 h2 h3 konflikt.cs",
            "? neuer ordner/", "! ignoriert.txt", "# stash 3") + "\0";
        var s = GitStatusReader.ParseStatus(z);
        Assert.Equal(("1234567890abcdef1234567890abcdef12345678", "main", "origin/main", 1, 2), (s.Oid, s.Head, s.Upstream, s.Ahead, s.Behind));
        Assert.Equal(
            [new GitStatusEntry(".M", "docs/plän ä.md", null, false, false), new GitStatusEntry("R.", "neu & %x% [1].md", "alt.md", false, false),
             new GitStatusEntry("UU", "konflikt.cs", null, true, false), new GitStatusEntry("??", "neuer ordner/", null, false, true)],
            s.Entries);
    }

    [Fact]
    public void Status_ohne_Upstream_überspringt_kaputte_Zeilen()   // ohne Upstream keine Zeilen branch.upstream/ab
    {
        var z = string.Join('\0',
            "# branch.oid 1234567890abcdef1234567890abcdef12345678", "# branch.head feature/x",
            "1 A. N... 000000 100644 100644 0000000000000000000000000000000000000000 cccc neu-staged.md",
            "1 .M zu kurz",                        // weniger als 8 Felder vor dem Pfad
            "1 .M N... 100644 100644 100644 aaaa bbbb ",   // leerer Pfad
            "1 X N... 100644 100644 100644 aaaa bbbb x.md",   // XY nicht zwei Zeichen
            "u UU N... 100644 100644 konflikt.cs", // zu wenige Felder
            "x unbekannt",
            "? ",
            "",                                    // leerer Abschnitt mitten drin
            "# branch.ab kaputt",
            "1 M. N... 100644 100644 100644 aaaa bbbb b.md",
            "2 R. N... 100644 100644 100644 aaaa bbbb R100 ohne-ursprung.md");   // ohne folgenden Ursprung, ohne End-NUL
        var s = GitStatusReader.ParseStatus(z);
        Assert.Equal(("1234567890abcdef1234567890abcdef12345678", "feature/x", (string?)null, 0, 0), (s.Oid, s.Head, s.Upstream, s.Ahead, s.Behind));
        Assert.Equal(
            [new GitStatusEntry("A.", "neu-staged.md", null, false, false), new GitStatusEntry("M.", "b.md", null, false, false)],
            s.Entries);
    }

    [Fact]
    public void Status_Pfad_behält_Leerzeichen_und_Umbenennung_verbraucht_den_Ursprung()
    {
        var z = string.Join('\0',
            "2 RM N... 100644 100644 100644 aaaa bbbb R087 ziel  mit  zwei.md", "1 .M N... 100644 100644 100644 aaaa bbbb ursprung.md",
            "1 .M N... 100644 100644 100644 aaaa bbbb  führend.md") + "\0";
        var s = GitStatusReader.ParseStatus(z);
        // Der Abschnitt nach einer Zeile „2“ ist ihr Ursprung, auch wenn er wie ein Eintrag aussieht.
        Assert.Equal(
            [new GitStatusEntry("RM", "ziel  mit  zwei.md", "1 .M N... 100644 100644 100644 aaaa bbbb ursprung.md", false, false),
             new GitStatusEntry(".M", " führend.md", null, false, false)],
            s.Entries);
    }

    [Fact]
    public void Abgetrennter_HEAD_und_erster_Commit()
    {
        var s = GitStatusReader.ParseStatus("# branch.oid (initial)\0# branch.head (detached)\0");
        Assert.Equal(((string?)null, (string?)null, (string?)null, 0, 0), (s.Oid, s.Head, s.Upstream, s.Ahead, s.Behind));
        Assert.Empty(s.Entries);

        var snap = Combine(s);
        Assert.Equal(("ok", (string?)null, (string?)null), (snap.State, snap.Branch, snap.Head));
        Assert.Empty(snap.Changed);
        Assert.Equal(0, snap.ChangedTotal);
    }

    [Fact]
    public void Leere_Ausgabe_ergibt_leeren_Stand()
    {
        var s = GitStatusReader.ParseStatus("");
        Assert.Equal(((string?)null, (string?)null, (string?)null, 0, 0), (s.Oid, s.Head, s.Upstream, s.Ahead, s.Behind));
        Assert.Empty(s.Entries);
    }

    // ------------------------------------------------------------------ Combine

    [Fact]
    public void Combine_ordnet_zu_und_rechnet_Pfade()
    {
        var status = new GitStatusParse("abcdef1234567", "main", null, 0, 0,
            [new(".M", "sub/a.cs", null, false, false), new("M.", "b.cs", null, false, false)]);
        var snap = GitStatusReader.Combine(status, [new("abc1234", "Erster")], @"C:\repo", @"C:\repo\sub",
            p => p == @"C:\repo\sub\a.cs" ? ["Hauptsitzung", "prüfer"] : [], version: 3, at: T0);
        Assert.Equal(("ok", (string?)null, "main", "abcdef1", 3), (snap.State, snap.Hint, snap.Branch, snap.Head, snap.Version));
        // b.cs liegt außerhalb des Arbeitsordners: voller Pfad wie bei den Workfiles; sortiert nach RelPath
        Assert.Equal([(@"C:\repo\sub\a.cs", "a.cs", "modified", false, true), (@"C:\repo\b.cs", @"C:\repo\b.cs", "modified", true, false)],
            snap.Changed.Select(c => (c.Path, c.RelPath, c.Kind, c.Staged, c.Unstaged)));
        Assert.Equal(["Hauptsitzung", "prüfer"], snap.Changed[0].Agents);
        Assert.Empty(snap.Changed[1].Agents);
        Assert.Equal([new GitCommit("abc1234", "Erster")], snap.Commits);
        Assert.Equal((2, T0), (snap.ChangedTotal, snap.At));
    }

    [Theory]
    [InlineData(".M", false, false, "modified", false, true)]
    [InlineData("M.", false, false, "modified", true, false)]
    [InlineData("MM", false, false, "modified", true, true)]
    [InlineData("A.", false, false, "added", true, false)]
    [InlineData("AM", false, false, "added", true, true)]
    [InlineData(".D", false, false, "deleted", false, true)]
    [InlineData("D.", false, false, "deleted", true, false)]
    [InlineData("AD", false, false, "deleted", true, true)]    // Vorrang: deleted vor added
    [InlineData("R.", false, false, "renamed", true, false)]
    [InlineData("RM", false, false, "renamed", true, true)]
    [InlineData("RD", false, false, "deleted", true, true)]    // Vorrang: deleted vor renamed
    [InlineData("C.", false, false, "copied", true, false)]
    [InlineData(".T", false, false, "typechange", false, true)]
    [InlineData("TM", false, false, "typechange", true, true)] // Vorrang: typechange vor modified
    [InlineData("UU", true, false, "conflict", true, true)]
    [InlineData("AA", true, false, "conflict", true, true)]
    [InlineData("DU", true, false, "conflict", true, true)]    // Vorrang: conflict vor deleted
    [InlineData("??", false, true, "untracked", false, true)]
    public void Art_aus_XY(string xy, bool conflict, bool untracked, string kind, bool staged, bool unstaged)
    {
        var orig = xy[0] is 'R' or 'C' ? "alt.md" : null;
        var snap = Combine(Status(new GitStatusEntry(xy, "neu.md", orig, conflict, untracked)));
        var c = Assert.Single(snap.Changed);
        Assert.Equal((kind, staged, unstaged, orig), (c.Kind, c.Staged, c.Unstaged, c.OrigPath));
    }

    [Fact]
    public void Combine_Ursprung_Ordner_und_gesperrte_Pfade()
    {
        var status = Status(
            new GitStatusEntry("R.", "docs/neu.md", "alt/plan.md", false, false),
            new GitStatusEntry("??", "neuer ordner/", null, false, true),
            new GitStatusEntry(".M", "a*b.cs", null, false, false),          // besteht die Pfadregel nicht → fällt weg
            new GitStatusEntry("C.", "kopie.md", "x*y.md", false, false));    // Ursprung gesperrt → ohne Ursprung
        var snap = GitStatusReader.Combine(status, [new("a", "1"), new("b", "2"), new("c", "3"), new("d", "4")],
            @"C:\repo", workingDir: null, _ => [], version: 1, at: T0);
        Assert.Equal(
            [(@"C:\repo\docs\neu.md", @"docs\neu.md", "renamed", @"alt\plan.md"), (@"C:\repo\kopie.md", "kopie.md", "copied", null),
             (@"C:\repo\neuer ordner\", @"neuer ordner\", "untracked", (string?)null)],
            snap.Changed.Select(c => (c.Path, c.RelPath, c.Kind, c.OrigPath)));
        Assert.Equal(3, snap.ChangedTotal);   // nach dem Wegfall gesperrter Pfade
        Assert.Equal(["a", "b", "c"], snap.Commits.Select(c => c.Hash));   // höchstens 3
    }

    [Fact]
    public void Combine_relativ_zum_Arbeitsordner_sonst_voller_Pfad()   // Regel der Workfiles
    {
        var status = Status(new GitStatusEntry("R.", "sub/neu.md", "oben.md", false, false));
        var c = Assert.Single(GitStatusReader.Combine(status, [], @"C:\repo", @"C:\repo\sub", _ => [], version: 1, at: T0).Changed);
        Assert.Equal(("neu.md", @"C:\repo\oben.md"), (c.RelPath, c.OrigPath));
    }

    [Fact]
    public void Combine_gleicher_Name_innerhalb_und_außerhalb_des_Arbeitsordners()
    {
        var status = Status(new GitStatusEntry(".M", "README.md", null, false, false), new GitStatusEntry(".M", "sub/README.md", null, false, false));
        var snap = GitStatusReader.Combine(status, [], @"C:\repo", @"C:\repo\sub", _ => [], version: 1, at: T0);
        // sortiert nach RelPath ohne Groß-/Kleinschreibung: „C:\repo\README.md“ vor „README.md“
        Assert.Equal([(@"C:\repo\README.md", @"C:\repo\README.md"), (@"C:\repo\sub\README.md", "README.md")],
            snap.Changed.Select(c => (c.Path, c.RelPath)));
    }

    [Theory]
    [InlineData(null)]                    // kein Arbeitsordner
    [InlineData(@"\\server\s\repo")]      // besteht die Pfadregel nicht: wie keiner
    public void Combine_ohne_Arbeitsordner_relativ_zur_Wurzel(string? workingDir)
    {
        var status = Status(new GitStatusEntry("R.", "sub/neu.md", "oben.md", false, false));
        var c = Assert.Single(GitStatusReader.Combine(status, [], @"C:\repo", workingDir, _ => [], version: 1, at: T0).Changed);
        Assert.Equal((@"sub\neu.md", "oben.md"), (c.RelPath, c.OrigPath));
    }

    [Fact]
    public void Combine_Agenten_ordinal_ohne_Doppelte()
    {
        var snap = GitStatusReader.Combine(Status(new GitStatusEntry(".M", "a.cs", null, false, false)), [], @"C:\repo", @"C:\repo",
            _ => ["prüfer", "Hauptsitzung", "prüfer", "Prüfer"], version: 1, at: T0);
        Assert.Equal(["prüfer", "Hauptsitzung", "Prüfer"], Assert.Single(snap.Changed).Agents);
    }

    [Fact]
    public void Sortiert_und_begrenzt()   // höchstens MaxChanges Einträge, ChangedTotal vor dem Kürzen
    {
        var snap = Combine(Status(new GitStatusEntry(".M", "b.cs", null, false, false), new GitStatusEntry(".M", "A.cs", null, false, false)));
        Assert.Equal(["A.cs", "b.cs"], snap.Changed.Select(c => c.RelPath));

        var many = Enumerable.Range(0, GitStatusReader.MaxChanges + 1).Reverse()
            .Select(i => new GitStatusEntry(".M", $"f{i:D4}.cs", null, false, false)).ToArray();
        var asked = 0;
        var big = GitStatusReader.Combine(Status(many), [], @"C:\repo", @"C:\repo", _ => { asked++; return []; }, version: 1, at: T0);
        Assert.Equal((2000, 2000, 2001), (GitStatusReader.MaxChanges, big.Changed.Count, big.ChangedTotal));
        Assert.Equal(("f0000.cs", "f1999.cs"), (big.Changed[0].RelPath, big.Changed[^1].RelPath));
        Assert.Equal(2000, asked);   // Agenten nur für die gezeigten Einträge
    }

    // ------------------------------------------------------------------ --version, log

    [Theory]
    [InlineData("git version 2.49.0.windows.1\n", "2.49.0")]
    [InlineData("git version 2.45.0", "2.45.0")]
    [InlineData("git version 2.44.1.windows.2", "2.44.1")]
    [InlineData("PowerShell 7.5", null)]
    [InlineData("", null)]
    [InlineData("git version 2.49", null)]
    [InlineData("git version 99999999999.1.0", null)]
    public void Version_von_git(string stdout, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), GitStatusReader.ParseVersion(stdout));
    }

    [Fact]
    public void Mindestversion_ist_2_45()
    {
        Assert.Equal(new Version(2, 45, 0), GitStatusReader.MinVersion);
        Assert.True(GitStatusReader.ParseVersion("git version 2.45.0") >= GitStatusReader.MinVersion);
        Assert.True(GitStatusReader.ParseVersion("git version 2.44.1.windows.2") < GitStatusReader.MinVersion);
    }

    [Fact]
    public void Log_mit_Betreff()
    {
        Assert.Equal(
            [new GitCommit("abc1234", "Erster Commit"), new GitCommit("def5678", "Zweiter: mit Doppelpunkt"), new GitCommit("fff0000", "")],
            GitStatusReader.ParseLog("abc1234 Erster Commit\r\ndef5678 Zweiter: mit Doppelpunkt\nfff0000\n"));
        Assert.Empty(GitStatusReader.ParseLog(""));
    }

    [Fact]
    public void Log_Betreff_begrenzt_und_ohne_Steuerzeichen()   // Notizen 5A, Nr. 3: höchstens 200 Zeichen, Tab bleibt
    {
        var genau = new string('y', 200);
        var commits = GitStatusReader.ParseLog(string.Join('\n',
            "aaa1111 " + new string('x', 300),
            "bbb2222 " + genau,
            "ccc3333 a\u0001b\u001b[31mc\td\u007fe\u0085f",
            "ddd4444 " + new string('z', 198) + "\U0001F600" + "rest") + "\n");
        Assert.Equal(new string('x', 199) + "…", commits[0].Subject);
        Assert.Equal(genau, commits[1].Subject);                       // genau 200 Zeichen bleiben
        Assert.Equal("a b [31mc\td e f", commits[2].Subject);          // Steuerzeichen (auch C1) → Leerzeichen
        Assert.Equal(new string('z', 198) + "…", commits[3].Subject);  // kein halbes Ersatzpaar
        Assert.Equal(["aaa1111", "bbb2222", "ccc3333", "ddd4444"], commits.Select(c => c.Hash));
    }

    [Fact]
    public void Log_nur_Zeilen_mit_Hash()   // gpg schreibt bei log.showSignature vor die Commits (gemessen)
    {
        var commits = GitStatusReader.ParseLog(string.Join('\n',
            "gpg: directory '/c/Users/prüfer/.gnupg' created",
            "gpg: CRC error; 1A2B3C - 4D5E6F",
            "gpg: premature eof (in CRC)",
            "gpg: verify signatures failed: Unexpected error",
            "6996100 signierter Commit",
            "Good \"git\" signature for prüfer@example.invalid with ED25519 key SHA256:abc",
            "bf24bf7 erster",
            "abc zu kurz",
            "ABCDEF1 groß geschrieben",
            new string('a', 65) + " zu lang",
            new string('0', 40) + " ganzer Hash",
            new string('b', 64) + " SHA-256",
            "face") + "\n");
        Assert.Equal(
            [new GitCommit("6996100", "signierter Commit"), new GitCommit("bf24bf7", "erster"),
             new GitCommit(new string('0', 40), "ganzer Hash"), new GitCommit(new string('b', 64), "SHA-256"),
             new GitCommit("face", "")],
            commits);
    }

    // ------------------------------------------------------------------ feste Aufrufe

    [Fact]
    public void Feste_Aufrufe_genau()
    {
        Assert.Equal(["--version"], GitStatusReader.VersionArgs);
        Assert.Equal(["--no-optional-locks", "--no-lazy-fetch", "status", "--porcelain=v2", "--branch", "-z"], GitStatusReader.StatusArgs);
        Assert.Equal(["--no-optional-locks", "--no-lazy-fetch", "log", "--no-show-signature", "-n", "3", "--format=%h %s"],
            GitStatusReader.LogArgs);
        Assert.Equal(
            ["--no-optional-locks", "--no-lazy-fetch", "-c", "diff.autoRefreshIndex=false", "diff", "--no-color", "--no-ext-diff",
             "--no-textconv", "HEAD", "--", "docs/neu plan.md"],
            GitStatusReader.DiffArgs(@"docs\neu plan.md"));
        Assert.Equal(["--no-optional-locks", "--no-lazy-fetch", "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
            GitStatusReader.LsFilesArgs);
    }

    [Fact]
    public void DiffArgs_mit_Ursprung_einer_Umbenennung()   // sonst zeigt git die Datei als neu angelegt
    {
        Assert.Equal(
            ["--no-optional-locks", "--no-lazy-fetch", "-c", "diff.autoRefreshIndex=false", "diff", "--no-color", "--no-ext-diff",
             "--no-textconv", "HEAD", "--", "docs/neu.md", "docs/alt name.md"],
            GitStatusReader.DiffArgs(@"docs\neu.md", @"docs\alt name.md"));
        Assert.Equal(GitStatusReader.DiffArgs("a.md"), GitStatusReader.DiffArgs("a.md", null));
    }

    [Fact]
    public void RenameOrigin_aus_dem_Stand()
    {
        IReadOnlyList<GitChange> changed =
        [
            new(@"C:\p\docs\neu.md", @"docs\neu.md", "renamed", @"docs\alt.md", true, false, []),
            new(@"C:\p\kopie.md", "kopie.md", "copied", "vorlage.md", true, false, []),
            new(@"C:\p\a.md", "a.md", "modified", null, false, true, []),
            new(@"D:\x\b.md", @"D:\x\b.md", "renamed", @"D:\x\c.md", true, false, []),
        ];
        Assert.Equal(@"C:\p\docs\alt.md", GitStatusReader.RenameOrigin(changed, @"c:\P\docs\NEU.md", @"C:\p"));
        Assert.Equal(@"D:\x\c.md", GitStatusReader.RenameOrigin(changed, @"D:\x\b.md", @"C:\p"));   // außerhalb: voller Pfad
        Assert.Null(GitStatusReader.RenameOrigin(changed, @"C:\p\kopie.md", @"C:\p"));            // Kopie: Ursprung bleibt
        Assert.Null(GitStatusReader.RenameOrigin(changed, @"C:\p\a.md", @"C:\p"));
        Assert.Null(GitStatusReader.RenameOrigin(changed, @"C:\p\fehlt.md", @"C:\p"));
    }

    // ------------------------------------------------------------------ diff

    [Fact]
    public void Diff_zerlegt()
    {
        var stdout = string.Join('\n',
            "diff --git a/src/M.cs b/src/M.cs",
            "index 1111111..2222222 100644",
            "--- a/src/M.cs",
            "+++ b/src/M.cs",
            "@@ -3,2 +3,3 @@ void M()",
            " z",
            "-y",
            "+x",
            @"\ No newline at end of file",
            "diff --git a/x.png b/x.png",
            "index 3333333..4444444 100644",
            "Binary files a/x.png and b/x.png differ",
            "diff --git a/neu.md b/neu.md",
            "new file mode 100644",
            "index 0000000..5555555",
            "--- /dev/null",
            "+++ b/neu.md",
            "@@ -0,0 +1 @@",
            "+neu") + "\n";
        Assert.Equal(
            [Line("@", "@@ -3,2 +3,3 @@ void M()"), Line(" ", "z"), Line("-", "y"), Line("+", "x"),
             Line("@", "Binärdatei: kein Text-Diff"),
             Line("@", "@@ -0,0 +1 @@"), Line("+", "neu")],
            GitStatusReader.ParseDiff(stdout));
    }

    [Fact]
    public void Diff_Kopf_nur_bis_zum_ersten_Abschnitt()   // Inhaltszeilen mit „---“/„+++“ bleiben; Kopf in Anführungszeichen
    {
        var stdout = string.Join('\n',
            @"diff --git ""a/docs/pl\303\244n \303\244.md"" ""b/docs/pl\303\244n \303\244.md""",
            "index 1111111..2222222 100644",
            @"--- ""a/docs/pl\303\244n \303\244.md""" + "\t",
            @"+++ ""b/docs/pl\303\244n \303\244.md""" + "\t",
            "@@ -1,4 +1,4 @@",
            " a\r",
            "",                 // leere Kontextzeile (diff.suppressBlankEmpty)
            "--- x\r",          // entfernte Zeile „-- x“
            "+++ y\r",          // neue Zeile „++ y“
            " ende") + "\n";
        Assert.Equal(
            [Line("@", "@@ -1,4 +1,4 @@"), Line(" ", "a"), Line(" ", ""), Line("-", "-- x"), Line("+", "++ y"), Line(" ", "ende")],
            GitStatusReader.ParseDiff(stdout));
    }

    [Fact]
    public void Diff_begrenzt_wie_DiffBuilder()   // ein Kopf „@@“ und 400 Inhaltszeilen = 401 Einträge
    {
        var stdout = "diff --git a/a.txt b/a.txt\n--- a/a.txt\n+++ b/a.txt\n@@ -1,400 +1,400 @@\n"
                     + string.Concat(Enumerable.Range(0, 400).Select(i => $"+z{i}\n"));
        var lines = GitStatusReader.ParseDiff(stdout);
        Assert.Equal(DiffBuilder.MaxLines, lines.Count);
        Assert.Equal(Line("@", "@@ -1,400 +1,400 @@"), lines[0]);
        Assert.Equal(Line("+", "z297"), lines[^2]);
        Assert.Equal(Line("@", "… 102 weitere Zeilen"), lines[^1]);

        var longLine = GitStatusReader.ParseDiff("@@ -1 +1 @@\n+" + new string('x', 600) + "\n");
        Assert.Equal(DiffBuilder.MaxLineChars + 1, longLine[1].Text.Length);   // gekürzt mit „…“
    }

    [Fact]
    public void Diff_zaehlt_ueber_den_ganzen_Diff_auch_wenn_die_Zeilen_gekuerzt_sind()
    {
        var stdout = "diff --git a/a.txt b/a.txt\n--- a/a.txt\n+++ b/a.txt\n@@ -1,400 +1,400 @@\n"
                     + string.Concat(Enumerable.Range(0, 400).Select(i => $"-alt{i}\n"))
                     + string.Concat(Enumerable.Range(0, 400).Select(i => $"+neu{i}\n"));
        var result = GitStatusReader.ParseDiffCounted(stdout);
        Assert.Equal(DiffBuilder.MaxLines, result.Lines.Count);
        Assert.StartsWith("… ", result.Lines[^1].Text);
        Assert.Equal(400, result.Added);
        Assert.Equal(400, result.Removed);
    }

    [Fact]
    public void Diff_zaehlt_nur_Inhaltszeilen_im_kleinen_Diff()
    {
        var stdout = string.Join('\n',
            "diff --git a/a b/a", "--- a/a", "+++ b/a",
            "@@ -1,3 +1,4 @@", " k", "-x", "+y", "+z", "\\ No newline at end of file",
            "diff --git a/b.png b/b.png", "Binary files a/b.png and b/b.png differ") + "\n";
        var result = GitStatusReader.ParseDiffCounted(stdout);
        Assert.Equal(2, result.Added);
        Assert.Equal(1, result.Removed);
        Assert.Equal(GitStatusReader.ParseDiff(stdout), result.Lines);
    }

    [Fact]
    public void Diff_leer_zaehlt_null()
    {
        var result = GitStatusReader.ParseDiffCounted("");
        Assert.Empty(result.Lines);
        Assert.Equal(0, result.Added);
        Assert.Equal(0, result.Removed);
    }

    [Fact]
    public void Diff_ohne_Unterschied_ist_leer()   // nicht verfolgte oder fehlende Datei → leere Ausgabe
    {
        Assert.Empty(GitStatusReader.ParseDiff(""));
        Assert.Empty(GitStatusReader.ParseDiff("diff --git a/a b/a\nold mode 100644\nnew mode 100755\n"));
    }

    // ------------------------------------------------------------------ Texte

    [Fact]
    public void Git_Texte()
    {
        Assert.Equal("git wurde nicht gefunden (Einstellung git.path oder git.exe im PATH).", HostTexts.GitNotFound);
        Assert.Equal("git ≥ 2.45 nötig", HostTexts.GitTooOld);
        Assert.Equal("git status ist fehlgeschlagen (Exit-Code 128).", HostTexts.GitFailed(128));
        Assert.Equal("git status ist fehlgeschlagen (Exit-Code -1).", HostTexts.GitFailed(-1));
        Assert.Equal("git status ist fehlgeschlagen (Zeitlimit 10 s).", HostTexts.GitFailed(null));
        Assert.Equal("git status ist fehlgeschlagen (Ausgabe über 32 MiB).", HostTexts.GitFailedTooLarge);
        Assert.Equal("Der Diff gegen HEAD ist nicht verfügbar.", HostTexts.GitDiffFailed);
    }

    [Fact]
    public void Grenzen_von_git_stehen_in_Core_neben_den_Texten()   // Grenze und Hinweis an einer Stelle
    {
        Assert.Equal((TimeSpan.FromSeconds(10), 32 * 1024 * 1024), (GitStatusReader.RunTimeout, GitStatusReader.MaxOutputBytes));
        // Die Zahlen der Hinweise kommen aus den Konstanten.
        Assert.Contains($"≥ {GitStatusReader.MinVersion.ToString(2)} ", HostTexts.GitTooOld, StringComparison.Ordinal);
        Assert.Contains($"Zeitlimit {GitStatusReader.RunTimeout.TotalSeconds:0} s", HostTexts.GitFailed(null), StringComparison.Ordinal);
        Assert.Contains($"über {GitStatusReader.MaxOutputBytes / (1024 * 1024)} MiB", HostTexts.GitFailedTooLarge, StringComparison.Ordinal);
    }

    [Fact]
    public void Binaer_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        var stdout = string.Join('\n',
            "diff --git a/x.png b/x.png",
            "index 3333333..4444444 100644",
            "Binary files a/x.png and b/x.png differ") + "\n";
        Assert.Equal([Line("@", "Binary file: no text diff")], GitStatusReader.ParseDiff(stdout));
    }
}
