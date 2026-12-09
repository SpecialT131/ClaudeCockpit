// GuideCouplingTests.cs – Kopplung zwischen Core und der Tabelle der Hinweise (guide-hints.js)
// Zweck: Der Code „working“ des Hosts (NotReadyCodes.Working) und die Konstante
//        NOT_READY_WORKING der Seite sowie die Kennungen cockpit.offer und whatsnew.guide (GuideRules.OfferId, WhatsNewId) bleiben gleich.
//        Code statt deutschem Satz; alle fünf Codes stehen auch im Textmodul der Seite.
// Stand: 2026-12-05
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Guide;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class GuideCouplingTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Repository.Root(), .. parts]));

    [Fact]
    public void Code_working_gleich_in_Tracker_und_Seite()
    {
        Assert.Equal("working", NotReadyCodes.Working);
        Assert.Contains("NOT_READY_WORKING = 'working'", Read("src", "ClaudeCockpit.App", "wwwroot", "js", "guide-hints.js"));
    }

    [Fact]
    public void Alle_Codes_haben_einen_Satz_in_beiden_Textmodulen()
    {
        string[] codes = [NotReadyCodes.Starting, NotReadyCodes.Ended, NotReadyCodes.Question, NotReadyCodes.Permission, NotReadyCodes.Working];
        foreach (var lang in new[] { "de", "en" })
        {
            var module = Read("src", "ClaudeCockpit.App", "wwwroot", "js", "texts", $"session.{lang}.js");
            foreach (var code in codes) Assert.Contains($"{code}:", module);
        }
    }

    [Fact]
    public void Kennungen_des_Angebots_und_der_Neuigkeit_gleich_in_Core_und_Seite()
    {
        var hints = Read("src", "ClaudeCockpit.App", "wwwroot", "js", "guide-hints.js");
        Assert.Contains($"'{GuideRules.OfferId}'", hints);
        Assert.Contains($"'{GuideRules.WhatsNewId}'", hints);
    }
}
