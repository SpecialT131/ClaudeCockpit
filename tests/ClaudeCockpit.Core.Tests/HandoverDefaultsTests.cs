// Zweck: IsCliOld: „alt“ nur, wenn die Version streng lesbar ist (UpdateVersion.TryParse) und unter 2.1.336 liegt; ab
//        2.1.336 rechnet Claude used_percentage gegen das Fenster der automatischen Verdichtung (Doku-Prüfung 4). Unbekannt
//        oder mit Zusatz → kein Hinweis.
// Stand: 2026-12-21
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverDefaultsTests
{
    [Theory]
    [InlineData("2.1.335", true)]
    [InlineData("2.0.999", true)]
    [InlineData("1.9.400", true)]
    [InlineData("2.1.336", false)]
    [InlineData("2.1.353", false)]
    [InlineData("2.2.0", false)]
    [InlineData("10.0.0", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("2.1.336-beta", false)]
    [InlineData("2.1.335-beta", false)]
    [InlineData("v2.1.335", false)]
    public void IsCliOld(string? version, bool old) => Assert.Equal(old, HandoverDefaults.IsCliOld(version));
}
