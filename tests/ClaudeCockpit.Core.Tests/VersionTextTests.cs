// VersionTextTests.cs – Anzeige der Version mit drei Stellen
// Stand: 2026-11-09

using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class VersionTextTests
{
    [Fact]
    public void Format_zeigt_drei_Stellen()
    {
        Assert.Equal("1.0.0", VersionText.Format(new Version(1, 0, 0, 0)));
        Assert.Equal("1.2.0", VersionText.Format(new Version(1, 2)));
        Assert.Equal("0.0.0", VersionText.Format(null));
    }
}
