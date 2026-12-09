// FormatProfileTests.cs – Formatprofil aus der Kultur (FormatProfile)
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class FormatProfileTests
{
    [Fact]
    public void From_de_DE_ist_German()
    {
        var p = FormatProfile.From(CultureInfo.GetCultureInfo("de-DE"));
        Assert.Equal(FormatProfile.German, p);
        Assert.Equal(",", p.Decimal);
        Assert.Equal(".", p.Group);
        Assert.Equal(DateOrder.DayMonthYear, p.Order);
        Assert.Equal(".", p.DateSeparator);
        Assert.True(p.DayPadded);
        Assert.True(p.MonthPadded);
        Assert.True(p.FourDigitYear);
        Assert.False(p.Clock12);
        Assert.True(p.HourPadded);
        Assert.Equal("", p.Am);
        Assert.Equal("", p.Pm);
    }

    [Fact]
    public void From_en_US()
    {
        var p = FormatProfile.From(CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(".", p.Decimal);
        Assert.Equal(",", p.Group);
        Assert.Equal(DateOrder.MonthDayYear, p.Order);
        Assert.Equal("/", p.DateSeparator);
        Assert.False(p.DayPadded);
        Assert.False(p.MonthPadded);
        Assert.True(p.FourDigitYear);
        Assert.True(p.Clock12);
        Assert.Equal("AM", p.Am);
        Assert.Equal("PM", p.Pm);
    }

    [Fact]
    public void From_hu_HU_und_sv_SE()
    {
        var hu = FormatProfile.From(CultureInfo.GetCultureInfo("hu-HU"));
        Assert.Equal(DateOrder.YearMonthDay, hu.Order);
        Assert.Equal(". ", hu.DateSeparator);
        Assert.Equal(DateOrder.YearMonthDay, FormatProfile.From(CultureInfo.GetCultureInfo("sv-SE")).Order);
    }

    [Fact]
    public void From_jede_Kultur_gibt_ein_gueltiges_Profil()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            var p = FormatProfile.From(culture);
            foreach (var text in new[] { p.Decimal, p.Group, p.DateSeparator })
            {
                Assert.InRange(text.Length, 1, 8);
                Assert.DoesNotContain(text.AsEnumerable(), c => char.IsControl(c));
            }
            Assert.NotEqual(p.Decimal, p.Group);
            if (p.Clock12)
            {
                Assert.InRange(p.Am.Length, 1, 8);
                Assert.InRange(p.Pm.Length, 1, 8);
            }
            else
            {
                Assert.Equal("", p.Am);
                Assert.Equal("", p.Pm);
            }
        }
    }

}
