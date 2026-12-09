// CentralLinksTests.cs – Links in der Zentrale: Datei-Links gesperrt; das Zurückhalten von Artefakt-Links ist entfallen
// Stand: 2026-12-07
using System.Reflection;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralLinksTests
{
    [Fact]
    public void O3_ist_entfallen_kein_Zurueckhalten_und_kein_Hinweis()
    {
        Assert.Null(typeof(CentralLinks).GetMethod("HoldsArtifactLink", BindingFlags.Public | BindingFlags.Static));
        Assert.Null(typeof(HostTexts).GetField("CentralArtifactNoView", BindingFlags.Public | BindingFlags.Static));
        Assert.NotNull(typeof(HostTexts).GetProperty("CentralArtifactUnknown", BindingFlags.Public | BindingFlags.Static));   // bleibt
    }

    [Theory]
    [InlineData("file:///C:/temp/a.txt")]
    [InlineData("FILE:///D:/x/y.md")]
    public void Datei_Links_sperrt_der_Host_der_Zentrale_A_K1(string uri) => Assert.True(CentralLinks.BlocksFileLink(uri));

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("mailto:a@example.com")]
    [InlineData("https://claude.ai/artifact/abc-123")]
    [InlineData("file://server/share/a.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    public void Andere_Links_sperrt_BlocksFileLink_nicht(string? uri) => Assert.False(CentralLinks.BlocksFileLink(uri));

    [Fact]
    public void OpenCentralLink_ruft_BlocksFileLink_vor_LinkOpener_A_K1()
    {
        var text = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "CentralWindow.Settings.cs"));
        var from = text.IndexOf("private void OpenCentralLink(", StringComparison.Ordinal);
        Assert.True(from >= 0);
        var to = text.IndexOf("\n    }", from, StringComparison.Ordinal);   // Ende des Rumpfs
        Assert.True(to > from);
        var body = text[from..to];
        var block = body.IndexOf("CentralLinks.BlocksFileLink(", StringComparison.Ordinal);
        Assert.True(block >= 0, "OpenCentralLink sperrt Datei-Links nicht");
        Assert.True(block < body.IndexOf("LinkOpener.Open(", StringComparison.Ordinal), "die Sperre muss vor LinkOpener stehen");
    }
}
