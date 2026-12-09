// ClaudeHomeTests.cs – Claudes Projektordner (ClaudeHome.ProjectsDir)
// Stand: 2026-11-05
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Tests;

public sealed class ClaudeHomeTests
{
    private static Func<string, string?> Env(string? config, string? profile) =>
        n => n == "CLAUDE_CONFIG_DIR" ? config : n == "USERPROFILE" ? profile : null;

    [Fact]
    public void Quelle_aus_Option_vor_CLAUDE_CONFIG_DIR_vor_USERPROFILE()
    {
        var env = Env(@"E:\cfg", @"C:\Users\u");
        Assert.Equal(@"D:\opt\projects", ClaudeHome.ProjectsDir(@"D:\opt", env));
        Assert.Equal(@"D:\opt\projects", ClaudeHome.ProjectsDir(@"D:\opt\projects", env));
        Assert.Equal(@"E:\cfg\projects", ClaudeHome.ProjectsDir(null, env));
        Assert.Equal(@"C:\Users\u\.claude\projects", ClaudeHome.ProjectsDir(null, Env(null, @"C:\Users\u")));
        Assert.Equal(@"C:\Users\u\.claude\projects", ClaudeHome.ProjectsDir("", Env("  ", @"C:\Users\u")));
    }

    [Fact]
    public void Ungueltige_Quelle_gibt_null()
    {
        Assert.Null(ClaudeHome.ProjectsDir(@"\\server\x", Env(null, @"C:\u")));
        Assert.Null(ClaudeHome.ProjectsDir(null, Env(null, null)));
    }
}
