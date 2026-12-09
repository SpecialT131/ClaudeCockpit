// GitHeadReaderTests.cs – Branch aus .git\HEAD für die Ordnerliste der Startseite (GitHeadReader)
// Zweck: Branch aus HEAD, Worktree mit gitdir-Datei (relativ und absolut), losgelöster HEAD,
//        kein git, kaputte gitdir-Datei – immer ein Wert oder null, nie eine Ausnahme.
// Stand: 2026-11-09
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class GitHeadReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cockpit-head-" + Guid.NewGuid().ToString("N"));

    public GitHeadReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Dir(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Branch_aus_HEAD()
    {
        var work = Dir("a");
        Directory.CreateDirectory(Path.Combine(work, ".git"));
        File.WriteAllText(Path.Combine(work, ".git", "HEAD"), "ref: refs/heads/feat/stufe-4\n");
        Assert.Equal("feat/stufe-4", GitHeadReader.TryReadBranch(work));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Worktree_mit_gitdir_Datei(bool absolute)
    {
        var main = Dir("main", ".git", "worktrees", "w1");
        File.WriteAllText(Path.Combine(main, "HEAD"), "ref: refs/heads/wt-branch\n");
        var work = Dir("w");
        var target = absolute ? main : Path.GetRelativePath(work, main);
        File.WriteAllText(Path.Combine(work, ".git"), "gitdir: " + target + "\n");
        Assert.Equal("wt-branch", GitHeadReader.TryReadBranch(work));
    }

    [Fact]
    public void Losgeloester_HEAD_liefert_null()
    {
        var work = Dir("d");
        Directory.CreateDirectory(Path.Combine(work, ".git"));
        File.WriteAllText(Path.Combine(work, ".git", "HEAD"), new string('a', 40) + "\n");
        Assert.Null(GitHeadReader.TryReadBranch(work));
    }

    [Fact]
    public void Kein_git_liefert_null()
    {
        Assert.Null(GitHeadReader.TryReadBranch(Dir("none")));
        Assert.Null(GitHeadReader.TryReadBranch(Path.Combine(_root, "gibt-es-nicht")));
        Assert.Null(GitHeadReader.TryReadBranch(""));
    }

    [Fact]
    public void Kaputte_gitdir_Datei_liefert_null()
    {
        var work = Dir("k");
        File.WriteAllText(Path.Combine(work, ".git"), "Unsinn ohne Zeiger");
        Assert.Null(GitHeadReader.TryReadBranch(work));
        File.WriteAllText(Path.Combine(work, ".git"), "gitdir: " + Path.Combine(_root, "weg"));
        Assert.Null(GitHeadReader.TryReadBranch(work));
        File.WriteAllText(Path.Combine(work, ".git"), "gitdir: \0\0");
        Assert.Null(GitHeadReader.TryReadBranch(work));
    }

    [Theory]
    [InlineData(@"\\host\share\x")]
    [InlineData("//host/share/x")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\?\C:\x")]
    [InlineData(@"C:x")]
    public void Gesperrtes_gitdir_Ziel_liefert_null(string target)
    {
        // Pfadregel (UrlPolicy.CheckLocalPath): UNC, Gerätepfad, laufwerksrelativ – kein Zugriff, kein Netz.
        var work = Dir("g");
        File.WriteAllText(Path.Combine(work, ".git"), "gitdir: " + target + "\n");
        Assert.Null(GitHeadReader.TryReadBranch(work));
    }

    [Fact]
    public void Gitdir_mit_Geraetepraefix_auf_vorhandenes_HEAD_liefert_null()
    {
        // Das Ziel existiert wirklich; nur die Pfadregel sperrt es (\\?\-Präfix).
        var real = Dir("main2", ".git", "worktrees", "w1");
        File.WriteAllText(Path.Combine(real, "HEAD"), "ref: refs/heads/darf-nicht\n");
        var work = Dir("g2");
        File.WriteAllText(Path.Combine(work, ".git"), @"gitdir: \\?\" + real + "\n");
        Assert.Null(GitHeadReader.TryReadBranch(work));
    }

    [Theory]
    [InlineData(@"\\host\share\ordner")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\?\C:\x")]
    public void Gesperrter_Ordner_liefert_null(string folder) => Assert.Null(GitHeadReader.TryReadBranch(folder));
}
