// StartModeRulesTests.cs – Tests der Regel „Zentrale oder Sitzung“
// Stand: 2026-12-08
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class StartModeRulesTests
{
    private const string Program = @"C:\Users\u\AppData\Local\Programs\Claude Cockpit";
    private const string System = @"C:\WINDOWS\system32";

    private static StartMode Decide(LaunchOptions o) => StartModeRules.Decide(o, Program, System);

    [Fact]
    public void Es_gibt_genau_Sitzung_und_Zentrale()
        => Assert.Equal(["Session", "Central"], Enum.GetNames<StartMode>());

    [Fact]   // im Code heißt es eindeutig „Zentrale“, nicht mehr „Startseite“
    public void Schalter_heisst_Central()
    {
        Assert.NotNull(typeof(LaunchOptions).GetProperty("Central"));
        Assert.Null(typeof(LaunchOptions).GetProperty("StartPage"));
    }

    [Fact]
    public void Verknuepfung_zeigt_Zentrale()
        => Assert.Equal(StartMode.Central, Decide(new LaunchOptions(@"D:\p", []) { Central = true }));

    [Fact]
    public void cockpit_start_zeigt_Zentrale_ohne_Ordnerwahl()
    {
        var o = LaunchOptions.Parse(["--cockpit-start"], @"D:\p");
        Assert.Equal(StartMode.Central, Decide(o));
        Assert.False(o.PickFolder);
    }

    [Fact]
    public void cockpit_pick_folder_zeigt_Zentrale_mit_Ordnerwahl()
    {
        var o = LaunchOptions.Parse(["--cockpit-pick-folder"], @"D:\p");
        Assert.Equal(StartMode.Central, Decide(o));
        Assert.True(o.PickFolder);
    }

    [Fact]
    public void Systemordner_ohne_Argumente_zeigt_Zentrale()
        => Assert.Equal(StartMode.Central, Decide(new LaunchOptions(@"c:\windows\System32\", [])));

    [Fact]
    public void Programmordner_ohne_Argumente_zeigt_Zentrale()
        => Assert.Equal(StartMode.Central, Decide(new LaunchOptions(Program + @"\", [])));

    [Fact]
    public void Ordner_bin_des_Programmordners_ohne_Argumente_zeigt_Zentrale()
        => Assert.Equal(StartMode.Central, Decide(new LaunchOptions(Program + @"\bin\", [])));

    [Fact]
    public void Ordner_bin_des_Programmordners_mit_cockpit_cwd_startet_Sitzung()
        => Assert.Equal(StartMode.Session, Decide(new LaunchOptions(Program + @"\bin", []) { CwdGiven = true }));

    [Fact]
    public void Systemordner_mit_Claude_Argumenten_startet_Sitzung()
        => Assert.Equal(StartMode.Session, Decide(new LaunchOptions(System, ["--continue"])));

    [Fact]
    public void cockpit_cwd_auf_Systemordner_startet_Sitzung()
        => Assert.Equal(StartMode.Session, Decide(new LaunchOptions(System, []) { CwdGiven = true }));

    [Fact]
    public void Anderer_Ordner_startet_Sitzung()
        => Assert.Equal(StartMode.Session, Decide(new LaunchOptions(@"D:\Mein Projekt", [])));

    [Fact]   // die Prüf-Optionen der Zentrale ändern den Modus nicht
    public void Pruef_Optionen_der_Zentrale_aendern_den_Modus_nicht()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "cockpits");
        var probe = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "probe", "claude-task-probe.exe");
        Assert.Equal(StartMode.Central, Decide(LaunchOptions.Parse(["--cockpit-cockpits-dir", dir, "--cockpit-agents-probe", probe], Program)));
        Assert.Equal(StartMode.Session, Decide(LaunchOptions.Parse(["--cockpit-cockpits-dir", dir, "--cockpit-agents-probe", probe], @"D:\p")));
    }
}
