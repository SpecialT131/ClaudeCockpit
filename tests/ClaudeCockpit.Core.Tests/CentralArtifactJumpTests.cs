// CentralArtifactJumpTests.cs – Sprungziel eines Cockpits zur Zentrale (CentralArtifactJump)
// Zweck: Ziel nur mit laufender Zentrale und gemerktem Reiter; trifft auch über den Link.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArtifactJumpTests
{
    private const string A = "https://claude.ai/artifact/aaa-111";
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Entry(string kind, int pid, long hwnd) => new(
        kind, pid, 1795131900000, hwnd, null, null, null, null, CockpitStates.Idle, null, null, null, null, null, null, null, 0,
        null, null, T0);

    private static CentralArtifactTabsData Tabs() => new([new ArtifactTabEntry("k1", A, "Eins")], "k1");

    [Fact]
    public void Target_nur_mit_laufender_Zentrale_und_gemerktem_Reiter()
    {
        var central = Entry(CockpitStatusKinds.Central, 4711, 0x1234);
        var cockpit = Entry(CockpitStatusKinds.Session, 99, 0x55);

        Assert.Same(central, CentralArtifactJump.Target([cockpit, central], Tabs(), "k1", A));
        Assert.Null(CentralArtifactJump.Target([cockpit], Tabs(), "k1", A));                  // keine Zentrale
        Assert.Null(CentralArtifactJump.Target([], Tabs(), "k1", A));
        Assert.Null(CentralArtifactJump.Target([central], null, "k1", A));                    // keine Datei
        Assert.Null(CentralArtifactJump.Target([central], Tabs(), "k9", "https://claude.ai/artifact/zzz"));   // nicht gemerkt
        Assert.Null(CentralArtifactJump.Target([Entry(CockpitStatusKinds.Central, 4711, 0)], Tabs(), "k1", A));   // ohne Fenster
    }

    [Fact]
    public void Target_trifft_auch_ueber_Link()
    {
        var central = Entry(CockpitStatusKinds.Central, 4711, 0x1234);
        Assert.Same(central, CentralArtifactJump.Target([central], Tabs(), "link:andererSchluessel", A));
    }
}
