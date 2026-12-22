// HiddenProjectsTests.cs – Liste der in der Zentrale ausgeblendeten Projekte (HiddenProjects)
// Stand: 2026-12-22
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class HiddenProjectsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T1 = T0.AddMinutes(1);

    [Fact]
    public void Hide_setzt_oben_ein_und_ersetzt_denselben_Ordner()
    {
        Assert.Equal([new HiddenProject(@"C:\Proj", T1)], HiddenProjects.Hide([new(@"c:\proj", T0)], "C:/Proj/", T1));
        Assert.Equal([new HiddenProject(@"D:\b", T1), new HiddenProject(@"C:\a", T0)],
                     HiddenProjects.Hide([new(@"C:\a", T0)], @"D:\b", T1));
    }

    [Fact]
    public void Hide_wirft_die_aeltesten_ueber_500_weg()
    {
        // Der älteste Eintrag steht bewusst nicht am Ende: Es zählt die Zeit, nicht der Platz.
        var list = Enumerable.Range(0, HiddenProjects.Max).Select(i => new HiddenProject($@"C:\p{i}", T0.AddMinutes(i))).ToArray();

        var result = HiddenProjects.Hide(list, @"C:\neu", T0.AddDays(-1));   // auch mit verstellter Uhr bleibt der neue

        Assert.Equal(500, result.Count);
        Assert.Equal(@"C:\neu", result[0].Path);
        Assert.DoesNotContain(result, p => p.Path == @"C:\p0");
        Assert.Contains(result, p => p.Path == @"C:\p1");
    }

    [Fact]
    public void Hide_lehnt_einen_Pfad_ohne_Laufwerk_ab() =>
        Assert.Throws<ArgumentException>(() => HiddenProjects.Hide([], @"relativ\ordner", T0));

    [Fact]
    public void Unhide_trifft_andere_Schreibweise()
    {
        Assert.Empty(HiddenProjects.Unhide([new(@"C:\Proj", T0)], @"c:\proj\"));
        Assert.Equal([new HiddenProject(@"C:\Proj", T0)], HiddenProjects.Unhide([new(@"C:\Proj", T0)], @"C:\Proj2"));
    }

    [Fact]
    public void IsHidden_bis_zur_gleichen_Zeit()
    {
        HiddenProject[] list = [new(@"C:\Proj", T0)];

        Assert.True(HiddenProjects.IsHidden(list, new RecentFolder(@"c:\proj", T0.AddHours(-1))));
        Assert.True(HiddenProjects.IsHidden(list, new RecentFolder(@"C:\Proj", T0)));
        Assert.False(HiddenProjects.IsHidden(list, new RecentFolder(@"C:\Proj", T0.AddMilliseconds(1))));
        Assert.False(HiddenProjects.IsHidden(list, new RecentFolder(@"C:\Anderes", T0)));
        Assert.False(HiddenProjects.IsHidden([], new RecentFolder(@"C:\Proj", T0)));
    }

    [Fact]
    public void Json_Form()
    {
        Assert.Equal("""{"projects":[{"path":"C:\\Proj","hiddenAt":"2026-12-22T10:00:00.000Z"}]}""",
                     HiddenProjects.ToJson([new(@"C:\Proj", T0)]));
        Assert.Equal("""{"projects":[]}""", HiddenProjects.ToJson([]));

        HiddenProject[] list = [new(@"C:\Größe", T1), new(@"\\server\freigabe\p", T0)];
        Assert.Equal(list, HiddenProjects.FromJson(HiddenProjects.ToJson(list)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"projects":1}""")]
    [InlineData("""{"folders":[]}""")]
    [InlineData("""{"projects":[1,{"hiddenAt":"2026-12-22T10:00:00.000Z"},{"path":"C:\\a"}]}""")]
    [InlineData("""{"projects":[{"path":"C:\\a","hiddenAt":"gestern"},{"path":"C:\\a","hiddenAt":5}]}""")]
    [InlineData("""{"projects":[{"path":"relativ","hiddenAt":"2026-12-22T10:00:00.000Z"}]}""")]
    [InlineData("{\"projects\":[{\"path\":\"C:\\\\a\",\"hiddenAt\":\"\\ud800\"}]}")]
    [InlineData("{\"projects\":[{\"path\":\"\ud800\",\"hiddenAt\":\"x\"}]}")]
    public void FromJson_wirft_nie_und_laesst_Unbrauchbares_weg(string? json) => Assert.Empty(HiddenProjects.FromJson(json));

    [Fact]
    public void FromJson_nimmt_je_Ordner_den_ersten_Eintrag_und_hoechstens_500()
    {
        Assert.Equal([new HiddenProject(@"C:\Proj", T1)], HiddenProjects.FromJson(
            """{"projects":[{"path":"C:/Proj/","hiddenAt":"2026-12-22T10:01:00.000Z","neu":1},{"path":"c:\\proj","hiddenAt":"2026-12-22T10:00:00.000Z"}]}"""));

        var many = Enumerable.Range(0, 501).Select(i => new HiddenProject($@"C:\p{i}", T0)).ToArray();
        Assert.Equal(500, HiddenProjects.FromJson(HiddenProjects.ToJson(many)).Count);
        Assert.Empty(HiddenProjects.FromJson("""{"projects":[]}""" + new string(' ', HiddenProjects.MaxJsonLength)));
    }
}
