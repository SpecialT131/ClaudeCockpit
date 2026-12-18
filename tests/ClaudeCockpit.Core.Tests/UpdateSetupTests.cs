// UpdateSetupTests.cs – Tests von UpdateSetup.Decide (ob und wogegen ein Prozess nach Updates sucht)
// Zweck: Prüf-Option ohne Feed = nie; ohne passende Installation = nie;
//        sonst GitHub mit eingebauten Schlüsseln und dem echten Ordner, mit Feed der Prüfserver, Prüf-Ordner, ggf. Prüfschlüssel.
// Stand: 2026-12-17
using System.Security.Cryptography;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Update;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateSetupTests
{
    private const string Exe = @"C:\Users\a\AppData\Local\Programs\Claude Cockpit\ClaudeCockpit.exe";
    private const string Place = @"C:\Users\a\AppData\Local\Programs\Claude Cockpit\";
    private const string Local = @"C:\Users\a\AppData\Local";
    private const string Feed = "http://127.0.0.1:5123/";

    private static readonly string Data = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "upd");

    private static LaunchOptions Options(params string[] args) => LaunchOptions.Parse(args, @"C:\w");

    private static Func<string, string?> Installed(string? app, string? test = null) =>
        id => id == UpdateInstallation.AppId ? app : id == UpdateInstallation.TestAppId ? test : null;

    [Fact]
    public void Ohne_Pruef_Option_und_installiert_gilt_GitHub()
    {
        var s = UpdateSetup.Decide(Options(), Exe, Installed(Place), Local);
        Assert.True(s.Enabled);
        Assert.Equal(UpdateDisabledReason.None, s.Disabled);
        Assert.Same(UpdateUrlPolicy.GitHub, s.Policy);
        Assert.Same(UpdateKeys.BuiltIn, s.Keys);
        Assert.Equal(UpdatePaths.Default(Local).Folder, s.Paths!.Folder);
    }

    [Fact]
    public void Pruef_Option_ohne_Feed_prueft_nie_auch_wenn_installiert()
    {
        var s = UpdateSetup.Decide(Options("--cockpit-tasks-data", Data), Exe, Installed(Place), Local);
        Assert.False(s.Enabled);
        Assert.Equal(UpdateDisabledReason.TestOptions, s.Disabled);
        Assert.Null(s.Policy);
        Assert.Null(s.Paths);
        Assert.Empty(s.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"D:\anderswo\")]
    public void Nicht_installiert_prueft_nie(string? location)
    {
        var s = UpdateSetup.Decide(Options(), Exe, Installed(location), Local);
        Assert.False(s.Enabled);
        Assert.Equal(UpdateDisabledReason.NotInstalled, s.Disabled);
        Assert.Null(s.Policy);
        Assert.Null(s.Paths);
        Assert.Empty(s.Keys);
    }

    [Fact]
    public void Ohne_Feed_zaehlt_die_Pruefinstallation_nicht()
    {
        var s = UpdateSetup.Decide(Options(), Exe, Installed(null, Place), Local);
        Assert.Equal(UpdateDisabledReason.NotInstalled, s.Disabled);
    }

    [Fact]
    public void Feed_mit_Pruefinstallation_nutzt_Prueffeed_und_Pruefordner()
    {
        var s = UpdateSetup.Decide(Options("--cockpit-update-feed", Feed, "--cockpit-update-data", Data), Exe, Installed(null, Place), Local);
        Assert.True(s.Enabled);
        Assert.True(s.Policy!.IsTestFeed);
        Assert.Same(UpdateKeys.BuiltIn, s.Keys);
        Assert.Equal(UpdatePaths.ForTestData(Data).StateMutexName, s.Paths!.StateMutexName);
        Assert.Equal(Data, s.Paths.Folder);
    }

    [Fact]
    public void Feed_mit_nur_dem_Ort_der_echten_Installation_ist_aktiv()
    {
        var s = UpdateSetup.Decide(Options("--cockpit-update-feed", Feed, "--cockpit-update-data", Data), Exe, Installed(Place), Local);
        Assert.True(s.Enabled);
        Assert.True(s.Policy!.IsTestFeed);
    }

    [Fact]
    public void Feed_ohne_passende_Installation_prueft_nie()
    {
        var s = UpdateSetup.Decide(Options("--cockpit-update-feed", Feed, "--cockpit-update-data", Data), Exe, Installed(null, null), Local);
        Assert.Equal(UpdateDisabledReason.NotInstalled, s.Disabled);
    }

    [Fact]
    public void Feed_mit_Key_nutzt_genau_den_Pruefschluessel()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = k.ExportSubjectPublicKeyInfo();
        var s = UpdateSetup.Decide(
            Options("--cockpit-update-feed", Feed, "--cockpit-update-data", Data, "--cockpit-update-key", Convert.ToBase64String(spki)),
            Exe, Installed(null, Place), Local);
        var key = Assert.Single(s.Keys);
        Assert.Equal("test", key.Name);
        Assert.Equal(spki, key.SubjectPublicKeyInfo.ToArray());
    }
}
