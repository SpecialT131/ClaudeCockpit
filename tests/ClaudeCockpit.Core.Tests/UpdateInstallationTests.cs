// UpdateInstallationTests.cs – Tests von UpdateInstallation (Erkennen der installierten Fassung)
// Zweck: InstallLocation mit Schrägstrich am Ende oder anderer
//        Groß-/Kleinschreibung muss die installierte Fassung trotzdem erkennen; Ordner mit gleichem Namensanfang nicht.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateInstallationTests
{
    private const string Exe = @"C:\Users\a\AppData\Local\Programs\Claude Cockpit\ClaudeCockpit.exe";

    [Theory]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Claude Cockpit\", true)]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Claude Cockpit", true)]
    [InlineData(@"c:\users\A\appdata\local\programs\claude cockpit", true)]
    [InlineData(@"c:\users\A\appdata\local\programs\claude cockpit\", true)]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Claude Cockpit2\", false)]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\", false)]
    [InlineData(@"C:\Users\a\AppData\Local\Programs\Claude Cockpit\bin\", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(":::", false)]
    public void Installierter_Ort_wird_erkannt(string? location, bool expected) =>
        Assert.Equal(expected, UpdateInstallation.IsInstalledCopy(Exe, [location]));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(":::")]
    [InlineData("ClaudeCockpit.exe")]
    public void Ohne_brauchbaren_Prozesspfad_nie_installiert(string? processPath) =>
        Assert.False(UpdateInstallation.IsInstalledCopy(processPath, [@"C:\Users\a\AppData\Local\Programs\Claude Cockpit\"]));

    [Fact]
    public void Der_zweite_Ort_darf_passen()
    {
        Assert.True(UpdateInstallation.IsInstalledCopy(Exe, [null, @"C:\Users\a\AppData\Local\Programs\Claude Cockpit\"]));
        Assert.True(UpdateInstallation.IsInstalledCopy(Exe, [@"D:\anders", @"c:\users\a\appdata\local\programs\claude cockpit"]));
        Assert.False(UpdateInstallation.IsInstalledCopy(Exe, [@"D:\anders", null]));
        Assert.False(UpdateInstallation.IsInstalledCopy(Exe, []));
    }

    [Fact]
    public void Uninstall_Schluessel_nach_Inno()
    {
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UpdateInstallation.AppId + "_is1",
            UpdateInstallation.UninstallKey(UpdateInstallation.AppId));
        Assert.NotEqual(UpdateInstallation.AppId, UpdateInstallation.TestAppId);
    }
}

public sealed class UpdateInstallationSourceTests
{
    [Fact]   // Das Setup (installer/ClaudeCockpit.iss) trägt dieselben Kennungen und denselben Schlüssel wie der Code
    public void Ids_stehen_in_der_iss()
    {
        var iss = File.ReadAllText(Path.Combine(FindRoot(), "installer", "ClaudeCockpit.iss"));
        Assert.Contains("#define AppGuid \"" + UpdateInstallation.AppId + "\"", iss, StringComparison.Ordinal);
        Assert.Contains("#define AppGuid \"" + UpdateInstallation.TestAppId + "\"", iss, StringComparison.Ordinal);
        Assert.Contains("UninstallKey = '" + UpdateInstallation.UninstallKey("{#AppGuid}") + "'", iss, StringComparison.Ordinal);
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ClaudeCockpit.slnx"))) return d.FullName;
        throw new InvalidOperationException("Projektwurzel nicht gefunden.");
    }
}
