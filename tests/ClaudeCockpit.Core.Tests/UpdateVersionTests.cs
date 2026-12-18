// UpdateVersionTests.cs – Tests zu UpdateVersion: Tags „v1.5.1“, Texte „1.5.1“, die
//                         installierte Version aus der Assembly (drei Teile, Build −1 = 0) und der numerische Vergleich.
// Stand: 2026-12-15
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateVersionTests
{
    [Theory]
    [InlineData("v1.5.1", 1, 5, 1)]
    [InlineData("v0.0.0", 0, 0, 0)]
    [InlineData("v10.20.300", 10, 20, 300)]
    public void TryParseTag_akzeptiert(string tag, int major, int minor, int patch)
    {
        Assert.True(UpdateVersion.TryParseTag(tag, out var v));
        Assert.Equal(new UpdateVersion(major, minor, patch), v);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.5.1")]
    [InlineData("V1.5.1")]
    [InlineData("v1.5")]
    [InlineData("v1.5.1.0")]
    [InlineData("v1.05.1")]
    [InlineData("v1.5.1-rc1")]
    [InlineData("v1.5.1+abc")]
    [InlineData(" v1.5.1")]
    [InlineData("v1.5.1 ")]
    [InlineData("v-1.5.1")]
    [InlineData("v1.5.9999999999")]
    [InlineData("v\uFF11.5.1")]
    public void TryParseTag_lehnt_ab(string? tag)
    {
        Assert.False(UpdateVersion.TryParseTag(tag, out _));
    }

    [Fact]
    public void TryParse_ohne_v()
    {
        Assert.True(UpdateVersion.TryParse("1.5.1", out var v));
        Assert.Equal(new UpdateVersion(1, 5, 1), v);
        Assert.False(UpdateVersion.TryParse("v1.5.1", out _));
        Assert.False(UpdateVersion.TryParse(null, out _));
    }

    [Fact]
    public void Vergleich_numerisch()
    {
        Assert.True(new UpdateVersion(1, 10, 0) > new UpdateVersion(1, 9, 9));
        Assert.True(new UpdateVersion(1, 9, 9) < new UpdateVersion(1, 10, 0));
        Assert.True(new UpdateVersion(2, 0, 0) > new UpdateVersion(1, 99, 99));
        Assert.True(new UpdateVersion(1, 5, 1) >= new UpdateVersion(1, 5, 1));
        Assert.True(new UpdateVersion(1, 5, 1) <= new UpdateVersion(1, 5, 1));
        Assert.True(new UpdateVersion(1, 5, 1) == new UpdateVersion(1, 5, 1));
        Assert.Equal(0, new UpdateVersion(1, 5, 1).CompareTo(new UpdateVersion(1, 5, 1)));
    }

    [Fact]
    public void FromAssembly()
    {
        Assert.Equal(new UpdateVersion(1, 5, 0), UpdateVersion.FromAssembly(new Version(1, 5, 0, 0)));
        Assert.Equal(new UpdateVersion(1, 5, 0), UpdateVersion.FromAssembly(new Version(1, 5)));
        Assert.Null(UpdateVersion.FromAssembly(null));
    }

    [Fact]
    public void ToString_ohne_v()
    {
        Assert.Equal("1.5.1", new UpdateVersion(1, 5, 1).ToString());
    }
}
