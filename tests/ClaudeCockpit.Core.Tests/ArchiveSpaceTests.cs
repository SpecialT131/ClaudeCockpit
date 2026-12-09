// ArchiveSpaceTests.cs – Platzurteil des Archivs (ArchiveSpace)
// Stand: 2026-11-05
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveSpaceTests
{
    [Theory]
    [InlineData(11L << 30, ArchiveSpaceState.Ok)]
    [InlineData(10L << 30, ArchiveSpaceState.Ok)]
    [InlineData(9L << 30, ArchiveSpaceState.Low)]
    [InlineData(2L << 30, ArchiveSpaceState.Low)]
    [InlineData(1L << 30, ArchiveSpaceState.Paused)]
    [InlineData(0L, ArchiveSpaceState.Paused)]
    public void Platzurteil(long free, ArchiveSpaceState expected) =>
        Assert.Equal(expected, ArchiveSpace.Judge(free));

    [Fact]
    public void Verdichten_braucht_Kopie_und_Reserve()
    {
        Assert.True(ArchiveSpace.EnoughForPack(1L << 30, 3L << 30));
        Assert.False(ArchiveSpace.EnoughForPack(2L << 30, 3L << 30));
    }
}
