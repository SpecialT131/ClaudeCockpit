// JumpListPlanTests.cs – Tests der Sprungliste
// Stand: 2026-12-22
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.StartPage;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class JumpListPlanTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 9, 12, 0, 0, TimeSpan.Zero);

    private static RecentFolder F(string path) => new(path, T);

    [Fact]
    public void Ordner_werden_Aufgaben_mit_continue()
    {
        var plan = JumpListPlan.Build([F(@"C:\Projekte\a b")], _ => true, []);
        var entry = plan[0];
        Assert.Equal(["--cockpit-cwd", @"C:\Projekte\a b", "--cockpit-from-start", "--continue"], entry.Arguments);
        Assert.Equal(JumpListPlan.FolderCategory, entry.Category);
        Assert.Equal("a b", entry.Title);
        Assert.Equal(@"C:\Projekte\a b", entry.Description);
    }

    [Fact]
    public void Fehlende_Ordner_fehlen()
    {
        var plan = JumpListPlan.Build([F(@"C:\da"), F(@"C:\weg")], p => p == @"C:\da", []);
        Assert.Equal(2, plan.Count);   // der Ordner und „Ordner öffnen …“
        Assert.Equal(@"C:\da", plan[0].Arguments[1]);
    }

    [Fact]
    public void Hoechstens_10_Ordner()
    {
        var folders = Enumerable.Range(0, 15).Select(i => F($@"C:\o{i}")).ToArray();
        var plan = JumpListPlan.Build(folders, _ => true, []);
        Assert.Equal(JumpListPlan.MaxFolders + 1, plan.Count);
        Assert.Equal(@"C:\o9", plan[9].Arguments[1]);
    }

    [Fact]
    public void Hoechstens_10_vorhandene_Ordner_auch_wenn_fruehere_fehlen()
    {
        var folders = Enumerable.Range(0, 15).Select(i => F($@"C:\o{i}")).ToArray();
        var plan = JumpListPlan.Build(folders, p => p != @"C:\o0", []);
        Assert.Equal(11, plan.Count);
        Assert.Equal(@"C:\o1", plan[0].Arguments[1]);
    }

    [Fact]
    public void Ausgeblendete_Ordner_fehlen_und_die_naechsten_ruecken_nach()
    {
        var folders = Enumerable.Range(0, 11).Select(i => F($@"C:\o{i}")).ToArray();

        var plan = JumpListPlan.Build(folders, _ => true, [new HiddenProject(@"c:\O0", T)]);
        Assert.Equal(JumpListPlan.MaxFolders + 1, plan.Count);
        Assert.Equal(@"C:\o1", plan[0].Arguments[1]);
        Assert.Equal(@"C:\o10", plan[9].Arguments[1]);

        // Nach dem Ausblenden dort wieder gestartet: Er steht wieder drin.
        folders[0] = new RecentFolder(@"C:\o0", T.AddMinutes(1));
        Assert.Equal(@"C:\o0", JumpListPlan.Build(folders, _ => true, [new HiddenProject(@"c:\O0", T)])[0].Arguments[1]);
    }

    [Fact]
    public void Ordner_oeffnen_steht_am_Ende_ohne_Kategorie()
    {
        var plan = JumpListPlan.Build([F(@"C:\a")], _ => true, []);
        var last = plan[^1];
        Assert.Equal("Ordner öffnen …", last.Title);
        Assert.Equal("Claude Cockpit mit Ordnerwahl öffnen", last.Description);
        Assert.Equal(["--cockpit-pick-folder"], last.Arguments);
        Assert.Null(last.Category);
        Assert.Single(JumpListPlan.Build([], _ => true, []));
    }

    [Fact]
    public void Wurzel_als_Titel_ist_der_Pfad()
    {
        var plan = JumpListPlan.Build([F(@"C:\")], _ => true, []);
        Assert.Equal(@"C:\", plan[0].Title);
    }

    [Fact]
    public void Befehlszeile_haengt_an_den_Ordner_Backslash_Punkt_V14()
    {
        var line = JumpListPlan.ArgumentLine(["--cockpit-cwd", @"C:\Projekte\a b", "--continue"]);
        Assert.Equal(@"--cockpit-cwd ""C:\Projekte\a b\."" --continue", line);
        Assert.Equal(["--cockpit-cwd", @"C:\Projekte\a b\.", "--continue"], WindowsCommandLine.Split(line));
    }

    [Fact]
    public void Befehlszeile_der_Wurzel_kommt_als_Wurzel_an()
    {
        var line = JumpListPlan.ArgumentLine(["--cockpit-cwd", @"C:\", "--continue"]);
        Assert.Equal(["--cockpit-cwd", @"C:\.", "--continue"], WindowsCommandLine.Split(line));
    }

    [Fact]
    public void Befehlszeile_ohne_Ordner_bleibt_unveraendert()
    {
        Assert.Equal("--cockpit-pick-folder", JumpListPlan.ArgumentLine(["--cockpit-pick-folder"]));
    }
}
