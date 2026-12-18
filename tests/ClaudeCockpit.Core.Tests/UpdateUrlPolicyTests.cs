// UpdateUrlPolicyTests.cs – Tests zu UpdateUrlPolicy: erlaubte Adressen für den Abruf
//                           der neuesten Fassung, den Download samt Weiterleitungen und die Seite der Fassung; Prüf-Feed
//                           nur http://127.0.0.1:‹port›/.
// Stand: 2026-12-15
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateUrlPolicyTests
{
    private const string Latest = "https://api.github.com/repos/SpecialT131/ClaudeCockpit/releases/latest";

    [Fact]
    public void GitHub_Grundwerte()
    {
        var p = UpdateUrlPolicy.GitHub;
        Assert.False(p.IsTestFeed);
        Assert.Equal(new Uri(Latest), p.LatestReleaseUri);
        Assert.Equal(5, UpdateUrlPolicy.MaxRedirects);
        Assert.Same(p, UpdateUrlPolicy.GitHub);
    }

    [Theory]
    [InlineData(Latest, true)]
    [InlineData(Latest + "?x=1", false)]
    [InlineData(Latest + "#f", false)]
    [InlineData("http://api.github.com/repos/SpecialT131/ClaudeCockpit/releases/latest", false)]
    [InlineData("https://api.github.com/repos/other/x/releases/latest", false)]
    [InlineData("https://api.github.com:8443/repos/SpecialT131/ClaudeCockpit/releases/latest", false)]
    [InlineData("https://user@api.github.com/repos/SpecialT131/ClaudeCockpit/releases/latest", false)]
    [InlineData("https://github.com/repos/SpecialT131/ClaudeCockpit/releases/latest", false)]
    public void AllowsApi(string url, bool expected)
        => Assert.Equal(expected, UpdateUrlPolicy.GitHub.AllowsApi(new Uri(url)));

    [Theory]
    [InlineData("https://github.com/SpecialT131/ClaudeCockpit/releases/download/v1.5.1/ClaudeCockpit-Setup-1.5.1.exe", true)]
    [InlineData("https://objects.githubusercontent.com/x?X-Amz-Signature=abc", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("https://GitHub.com/x", true)]
    [InlineData("http://github.com/x", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://evilgithubusercontent.com/x", false)]
    [InlineData("https://githubusercontent.com/x", false)]
    [InlineData("https://user@github.com/x", false)]
    [InlineData("https://github.com:8443/x", false)]
    [InlineData("https://140.82.121.4/x", false)]
    [InlineData("file:///C:/x", false)]
    public void AllowsDownload(string url, bool expected)
        => Assert.Equal(expected, UpdateUrlPolicy.GitHub.AllowsDownload(new Uri(url)));

    [Fact]
    public void AllowsDownload_relative_Adresse_false()
        => Assert.False(UpdateUrlPolicy.GitHub.AllowsDownload(new Uri("/x", UriKind.Relative)));

    [Theory]
    [InlineData("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1", true)]
    [InlineData("https://github.com/other/ClaudeCockpit/releases/tag/v1.5.1", false)]
    [InlineData("http://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1", false)]
    [InlineData("https://github.com:8443/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1", false)]
    [InlineData("https://user@github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1", false)]
    [InlineData("https://github.com/SpecialT131/ClaudeCockpit/issues/1", false)]
    [InlineData("https://github.com/SpecialT131/ClaudeCockpit/releases/../issues/1", false)]
    [InlineData("https://api.github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1", false)]
    public void AllowsReleasePage(string url, bool expected)
        => Assert.Equal(expected, UpdateUrlPolicy.GitHub.AllowsReleasePage(new Uri(url)));

    [Fact]
    public void TryCreateTestFeed_gueltig()
    {
        Assert.True(UpdateUrlPolicy.TryCreateTestFeed("http://127.0.0.1:5123/", out var p));
        Assert.NotNull(p);
        Assert.True(p!.IsTestFeed);
        Assert.Equal(new Uri("http://127.0.0.1:5123/releases/latest"), p.LatestReleaseUri);
        Assert.True(p.AllowsApi(new Uri("http://127.0.0.1:5123/releases/latest")));
        Assert.False(p.AllowsApi(new Uri("http://127.0.0.1:5123/releases/latest?x=1")));
        Assert.False(p.AllowsApi(new Uri(Latest)));
        Assert.True(p.AllowsDownload(new Uri("http://127.0.0.1:5123/a.exe")));
        Assert.False(p.AllowsDownload(new Uri("http://127.0.0.1:5124/a.exe")));
        Assert.False(p.AllowsDownload(new Uri("https://127.0.0.1:5123/a.exe")));
        Assert.False(p.AllowsDownload(new Uri("http://localhost:5123/a.exe")));
        Assert.False(p.AllowsDownload(new Uri("https://github.com/x")));
    }

    [Theory]
    [InlineData("http://localhost:5123/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("https://127.0.0.1:5123/")]
    [InlineData("http://127.0.0.1:5123/x/")]
    [InlineData("http://127.0.0.1:5123")]
    [InlineData("http://127.0.0.1:5123/\n")]
    [InlineData("http://127.0.0.1:0/")]
    [InlineData("http://127.0.0.1:65536/")]
    [InlineData("http://user@127.0.0.1:5123/")]
    [InlineData("http://127.0.0.2:5123/")]
    [InlineData("")]
    [InlineData(null)]
    public void TryCreateTestFeed_ungueltig(string? feed)
    {
        Assert.False(UpdateUrlPolicy.TryCreateTestFeed(feed, out var p));
        Assert.Null(p);
    }

    [Fact]
    public void Feed_AllowsReleasePage_immer_false()
    {
        Assert.True(UpdateUrlPolicy.TryCreateTestFeed("http://127.0.0.1:5123/", out var p));
        Assert.False(p!.AllowsReleasePage(new Uri("https://github.com/SpecialT131/ClaudeCockpit/releases/tag/v1.5.1")));
        Assert.False(p.AllowsReleasePage(new Uri("http://127.0.0.1:5123/releases/tag/v1.5.1")));
    }

    [Fact]
    public void Redact()
    {
        Assert.Equal("https://objects.githubusercontent.com/a/b",
            UpdateUrlPolicy.Redact(new Uri("https://objects.githubusercontent.com/a/b?X-Amz-Signature=geheim#f")));
        Assert.Equal("http://127.0.0.1:5123/a.exe", UpdateUrlPolicy.Redact(new Uri("http://u:p@127.0.0.1:5123/a.exe?t=1")));
        Assert.Equal("", UpdateUrlPolicy.Redact(new Uri("/x?y=1", UriKind.Relative)));
    }
}
