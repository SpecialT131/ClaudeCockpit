// UpdateManifestTests.cs – Tests zu UpdateManifest: fünf Zeilen mit „\n“, UTF-8 ohne
//                          BOM, Hex klein, Größe unabhängig von der Kultur.
// Stand: 2026-12-15
using System.Globalization;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateManifestTests
{
    private static UpdateManifest Sample() =>
        new(new UpdateVersion(1, 5, 1), "ClaudeCockpit-Setup-1.5.1.exe", 55603427, "7FA3" + new string('0', 60));

    [Fact]
    public void ToText_genau_fuenf_Zeilen()
    {
        Assert.Equal(
            "ClaudeCockpit-Update 1\nversion=1.5.1\nfile=ClaudeCockpit-Setup-1.5.1.exe\nsize=55603427\nsha256=7fa3"
            + new string('0', 60) + "\n",
            Sample().ToText());
    }

    [Fact]
    public void ToBytes_ohne_BOM_mit_LF()
    {
        var bytes = Sample().ToBytes();
        Assert.Equal(0x43, bytes[0]);
        Assert.Equal(0x0A, bytes[^1]);
        Assert.DoesNotContain((byte)0x0D, bytes);
        Assert.Equal(5, bytes.Count(b => b == 0x0A));
    }

    [Fact]
    public void ToText_unabhaengig_von_der_Kultur()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Contains("size=55603427\n", Sample().ToText());
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void ExpectedFileName_aus_der_Version()
    {
        Assert.Equal("ClaudeCockpit-Setup-1.5.1.exe", UpdateManifest.ExpectedFileName(new UpdateVersion(1, 5, 1)));
    }
}
