// ArtifactLinksTests.cs – Tests für ArtifactLinks.TryNormalize (Artefakt-Links für die Anzeige claude.ai)
// Zweck: nur die echte Form gilt; ExternalKey.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ArtifactLinksTests
{
    [Theory]
    [InlineData("https://claude.ai/artifact/AbC-12", "https://claude.ai/artifact/AbC-12")]
    [InlineData("https://claude.ai/code/artifact/26ab2924-1111-2222-3333-444455556666", "https://claude.ai/code/artifact/26ab2924-1111-2222-3333-444455556666")]
    [InlineData("https://CLAUDE.AI/artifact/x", "https://claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifact/x/", "https://claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifact/x?a=1#b", "https://claude.ai/artifact/x")]
    public void Nur_echte_Artefakt_Links_gelten(string uri, string expected)
    {
        Assert.True(ArtifactLinks.TryNormalize(uri, out var link));
        Assert.Equal(expected, link);
    }

    [Theory]
    [InlineData("https://claude.ai.example.com/artifact/x")]
    [InlineData("https://user@claude.ai/artifact/x")]
    [InlineData("https://user:pw@claude.ai/artifact/x")]
    [InlineData("http://claude.ai/artifact/x")]
    [InlineData("https://claude.ai:8443/artifact/x")]
    [InlineData("https://claude.ai:443/artifact/x")]
    [InlineData("https://claude.ai/artifact/x/../../login")]
    [InlineData("https://claude.ai/artifact/x/../y")]
    [InlineData("https://claude.ai/artifact/./x")]
    [InlineData("https://claude.ai/artifact/%2e%2e")]
    [InlineData("https://claude.ai/artifact/a%2Db")]
    [InlineData("https://claude.ai\\@evil/artifact/x")]
    [InlineData("https://claude.ai/artifact\\x")]
    [InlineData("https://a.claude.ai/artifact/x")]
    [InlineData("https://claude.ai/login")]
    [InlineData("https://claude.ai/code/x/artifact/y")]
    [InlineData("https://claude.ai//artifact/x")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifacts/x")]
    [InlineData("https://claude.ai/artifact/")]
    [InlineData("https://claude.ai/artifact/x y")]
    [InlineData(" https://claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifact/x\n")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/x")]
    public void Nur_echte_Artefakt_Links_gelten_Ungueltiges(string? uri)
    {
        Assert.False(ArtifactLinks.TryNormalize(uri, out var link));
        Assert.Null(link);
    }

    [Fact]   // Schlüssel für einen Link, den der Tracker nicht kennt (der Status trägt nie den Link)
    public void ExternalKey_aus_dem_normalisierten_Link()
    {
        // Erwartet: „link:“ + die ersten 16 Hex-Zeichen (klein) von SHA-256 über die UTF-8-Bytes des normalisierten Links
        // (gegengerechnet mit sha256sum).
        Assert.Equal("link:226b164273abe775", ArtifactLinks.ExternalKey("https://claude.ai/artifact/AbC-12"));
        Assert.Equal("link:375a03f8e2d68485", ArtifactLinks.ExternalKey("https://claude.ai/code/artifact/26ab2924-1111-2222-3333-444455556666"));
        // Schreibweisen desselben Artefakts ergeben denselben Schlüssel.
        Assert.Equal("link:226b164273abe775", ArtifactLinks.ExternalKey("https://CLAUDE.AI/artifact/AbC-12/?x=1#y"));
        var key = ArtifactLinks.ExternalKey("https://claude.ai/artifact/AbC-12");
        Assert.DoesNotContain("claude.ai", key);
        Assert.Matches("^link:[0-9a-f]{16}$", key);
        Assert.Throws<ArgumentNullException>(() => ArtifactLinks.ExternalKey(null!));
    }

    [Theory]
    [InlineData("https://claude.ai/artifact/abcdefghij", "efghij")]
    [InlineData("https://claude.ai/code/artifact/0a1b2c3d-4e5f-6789-abcd-ef0123456789", "456789")]
    [InlineData("https://claude.ai/artifact/abc", "abc")]
    public void ShortId_letzte_sechs_Zeichen(string link, string expected)
        => Assert.Equal(expected, ArtifactLinks.ShortId(link));
}
