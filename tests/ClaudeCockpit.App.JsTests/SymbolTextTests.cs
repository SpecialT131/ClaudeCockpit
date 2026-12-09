// SymbolTextTests.cs – Tests für SymbolText (C#), plainWords (JS) und die Menge in rauchtest-cdp.ps1
// Zweck: Die drei Fassungen von „Wörter ohne Zeichen“ bleiben gleich.
// Stand: 2026-12-08
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.App.JsTests;

public partial class SymbolTextTests
{
    public static TheoryData<string, string> Cases => new()
    {
        { "◆ 1 wartet · ✻ 4 laufen", "1 wartet · 4 laufen" },
        { "✗ git ≥ 2.45 nötig", "git ≥ 2.45 nötig" },
        { "0/3 ✓", "0/3" },
        { "✏️ geändert", "geändert" },
        { "\uE91F läuft", "läuft" },
        { "🗄 Archiv", "Archiv" },
        { "Datei „Plan“", "Datei „Plan“" },
        { "a → b", "a → b" },
        { "  ▸  Bash  ", "Bash" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void SymbolText_Beispiele(string input, string expected)
    {
        Assert.Equal(expected, SymbolText.PlainWords(input));
        var m = JsModule.Load("icons.js");
        m.Check($"eq(plainWords({System.Text.Json.JsonSerializer.Serialize(input)}), {System.Text.Json.JsonSerializer.Serialize(expected)}, 'js');");
    }

    [Fact]
    public void Guarded_ist_die_Liste_des_Entwurfs()
    {
        var expected = new[]
        {
            0x273B, 0x25C6, 0x2219, 0x2713, 0x2717, 0x25A0, 0x29C9, 0x23F1, 0x1F5C4, 0x25C8, 0x21F1, 0x21E4, 0x1F3A4,
            0x25B8, 0x25BE, 0x25B2, 0x25BC, 0x2139, 0x26A0, 0x2B07, 0x2B05, 0x27A1, 0x26D4, 0x23F9, 0x1F4AC, 0x1F527,
            0x1F4C4, 0x1F4CE, 0x2709, 0x270E, 0x29D7, 0x231B, 0x23F3, 0x23F8, 0x25B6, 0x21AA, 0x25C0,
        };
        Assert.Equal(37, expected.Length);
        Assert.Equal(expected.OrderBy(x => x), SymbolText.Guarded.OrderBy(x => x));
        var extra = new[] { 0x25CB, 0x25D0, 0x2715, 0xFF0B, 0x2398, 0x21BB, 0x2387, 0x2197, 0x22EF, 0x25CF, 0x270F, 0xFE0F };
        Assert.Equal(expected.Concat(extra).OrderBy(x => x), SymbolText.Strip.OrderBy(x => x));
        Assert.True(SymbolText.IsStripped(0xE000));
        Assert.True(SymbolText.IsStripped(0xF8FF));
        Assert.False(SymbolText.IsStripped(0xDFFF));
        Assert.False(SymbolText.IsStripped(0xF900));
    }

}
