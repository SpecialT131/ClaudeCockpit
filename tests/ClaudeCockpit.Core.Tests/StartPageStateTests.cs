// StartPageStateTests.cs – Ordneransicht der Ordnerliste (StartPageState), heute für central-state der Zentrale
// Stand: 2026-11-20
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class StartPageStateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 9, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Fehlender_Ordner_ist_nicht_vorhanden_und_ohne_Branch()
    {
        var asked = new List<string>();
        var views = StartPageState.Folders([new(@"C:\da", T0), new(@"C:\weg", T0.AddMinutes(-1))],
            p => p == @"C:\da", p => { asked.Add(p); return "main"; });
        Assert.Equal(new StartFolderView(@"C:\da", "da", "main", T0, true), views[0]);
        Assert.Equal(new StartFolderView(@"C:\weg", "weg", null, T0.AddMinutes(-1), false), views[1]);
        Assert.Equal([@"C:\da"], asked);
    }

    [Fact]
    public void Name_ist_der_Ordnername()
    {
        var views = StartPageState.Folders([new(@"C:\a\Projekt", T0), new(@"C:\", T0)], _ => true, _ => null);
        Assert.Equal(HostTexts.FolderName(@"C:\a\Projekt"), views[0].Name);
        Assert.Equal("Projekt", views[0].Name);
        Assert.Equal("", HostTexts.FolderName(@"C:\"));
        Assert.Equal(@"C:\", views[1].Name);   // leerer Name → der Pfad selbst
    }
}
