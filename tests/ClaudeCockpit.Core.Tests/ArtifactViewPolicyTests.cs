// ArtifactViewPolicyTests.cs – Tests für ArtifactViewPolicy (Navigationsregeln der Anzeige claude.ai)
// Zweck: Hauptrahmen nur innerhalb https://claude.ai, sonst Browser über UrlPolicy.
// Stand: 2026-11-12
using ClaudeCockpit.Core.Artifacts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ArtifactViewPolicyTests
{
    [Theory]
    [InlineData("https://claude.ai/login", true, ArtifactNavigation.Allow)]
    [InlineData("https://claude.ai/login", false, ArtifactNavigation.Allow)]
    [InlineData("https://claude.ai/settings", false, ArtifactNavigation.Allow)]
    [InlineData("https://CLAUDE.AI/artifact/x", false, ArtifactNavigation.Allow)]
    [InlineData("https://a.claude.ai/x", true, ArtifactNavigation.Browser)]
    [InlineData("https://a.claude.ai/x", false, ArtifactNavigation.Block)]
    [InlineData("https://www.anthropic.com", true, ArtifactNavigation.Browser)]
    [InlineData("https://www.anthropic.com", false, ArtifactNavigation.Block)]
    [InlineData("http://claude.ai/", true, ArtifactNavigation.Browser)]
    [InlineData("http://claude.ai/", false, ArtifactNavigation.Block)]
    [InlineData("https://claude.ai:8443/x", false, ArtifactNavigation.Block)]
    [InlineData("https://claude.ai.example.com/x", true, ArtifactNavigation.Browser)]
    [InlineData("https://user@claude.ai/x", true, ArtifactNavigation.Browser)]
    [InlineData("file:///C:/x", true, ArtifactNavigation.Block)]
    [InlineData("file:///C:/x", false, ArtifactNavigation.Block)]
    [InlineData("javascript:alert(1)", true, ArtifactNavigation.Block)]
    [InlineData(null, true, ArtifactNavigation.Block)]
    [InlineData("", true, ArtifactNavigation.Block)]
    public void Hauptrahmen_nur_innerhalb_claude_ai(string? uri, bool user, ArtifactNavigation expected)
        => Assert.Equal(expected, ArtifactViewPolicy.MainFrame(uri, user));

    [Theory]
    [InlineData("https://claude.ai/login", true, ArtifactNavigation.Browser)]
    [InlineData("https://claude.ai/login", false, ArtifactNavigation.Block)]
    [InlineData("mailto:a@b.de", true, ArtifactNavigation.Browser)]
    [InlineData("mailto:a@b.de", false, ArtifactNavigation.Block)]
    [InlineData("file:///C:/x", true, ArtifactNavigation.Block)]
    [InlineData("javascript:alert(1)", true, ArtifactNavigation.Block)]
    [InlineData(null, true, ArtifactNavigation.Block)]
    public void Neues_Fenster_nie_in_der_Anzeige(string? uri, bool user, ArtifactNavigation expected)
        => Assert.Equal(expected, ArtifactViewPolicy.NewWindow(uri, user));
}
