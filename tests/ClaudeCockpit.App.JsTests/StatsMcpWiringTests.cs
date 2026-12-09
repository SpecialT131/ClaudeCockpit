// StatsMcpWiringTests.cs – Wächter: Hauptseite und Zentrale hängen den Eintrag „Statistik für Claude“ an das Einstellungsmenü
//                          und lesen den Haken aus config.sidebar.statsMcp.
// Stand: 2026-12-02
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed class StatsMcpWiringTests
{
    private static string Code(string name) =>
        Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, name)), @"^\s*//[^\n]*", "", RegexOptions.Multiline);

    [Fact]
    public void Hauptseite_reicht_Getter_und_Setter_an_das_Menue_und_liest_config()
    {
        var main = Code("main.js");
        Assert.Contains("getStatsMcp: () => statsMcp", main);
        Assert.Contains("setStatsMcp: applyStatsMcp", main);
        Assert.Contains("applyStatsMcp(message.sidebar?.statsMcp)", main);
    }

    [Fact]
    public void Zentrale_reicht_Getter_und_Setter_an_das_Menue_und_liest_config()
    {
        var page = Code("central-page.js");
        Assert.Contains("getStatsMcp: () => statsMcp", page);
        Assert.Contains("setStatsMcp: on => { statsMcp = on; }", page);
        Assert.Contains("statsMcp = sidebar.statsMcp === true;", page);
    }
}
