// LaunchOptionsTests.cs – Prüf-Optionen der automatischen Aufgaben: --cockpit-tasks-data und --cockpit-task-claude
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;
using Xunit;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class LaunchOptionsTests
{
    private const string DataOption = "--cockpit-tasks-data";
    private const string ClaudeOption = "--cockpit-task-claude";

    private static readonly string TempRoot = Path.GetTempPath();

    private static string InTemp(params string[] parts) => Path.Combine([TempRoot, .. parts]);

    private static readonly string Data = InTemp("Cockpit Prüfung", "aufgaben");
    private static readonly string Probe = InTemp("Cockpit Prüfung", "probe", "claude-task-probe.exe");

    private static LaunchOptions Parse(params string[] args) => LaunchOptions.Parse(args, @"C:\w");

    [Fact]
    public void Pruef_Optionen_der_Aufgaben_werden_gelesen_und_nicht_an_claude_gereicht()
    {
        var o = Parse("--continue", DataOption, Data, ClaudeOption, Probe, "-p", "y");
        Assert.Equal(Data, o.TasksData);
        Assert.Equal(Probe, o.TaskClaude);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);

        // Form mit „=“, normalisiert, letzte Angabe gilt.
        Assert.Equal(Data, Parse($"{DataOption}={Data}").TasksData);
        Assert.Equal(InTemp("a"), Parse(DataOption, InTemp("a", "b", "..", ".")).TasksData);
        Assert.Equal(InTemp("b"), Parse($"{DataOption}={InTemp("a")}", DataOption, InTemp("b")).TasksData);
        Assert.Equal(Probe, Parse(DataOption, Data, $"{ClaudeOption}={Probe}").TaskClaude);

        // Ohne Optionen: nichts.
        var none = Parse();
        Assert.Null(none.TasksData);
        Assert.Null(none.TaskClaude);

        // Die Orte der Prüf-Option liegen alle unter dem Ordner.
        var paths = AutoTaskPaths.ForTesting(o.TasksData!);
        Assert.True(paths.Testing);
        Assert.StartsWith(Data + Path.DirectorySeparatorChar, paths.TasksFile, StringComparison.Ordinal);
        Assert.StartsWith(Data + Path.DirectorySeparatorChar, paths.RunsRoot, StringComparison.Ordinal);
        Assert.NotEqual(AutoTaskPaths.DefaultRunnerMutexName, paths.RunnerMutexName);
    }

    [Fact]
    public void Pruef_Optionen_der_Aufgaben_nur_unter_Temp()
    {
        // Nicht vollständig: nie gegen den Arbeitsordner auflösen.
        string[] relative = ["aufgaben", @".\aufgaben", @"\aufgaben", "C:aufgaben", "C:"];
        // Vollständig, aber nicht echt unter dem Temp-Ordner.
        string[] outside =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeCockpit"),
            @"C:\x",
            @"\\server\freigabe\daten",
            TempRoot,                                                   // der Temp-Ordner selbst
            TempRoot.TrimEnd(Path.DirectorySeparatorChar),
            InTemp("."),
            InTemp("..", "x"),                                          // …\Temp\..\x
            TempRoot.TrimEnd(Path.DirectorySeparatorChar) + "orary",    // nur gleicher Anfang des Namens
        ];

        foreach (var value in relative)
        {
            var data = Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, value));
            Assert.Contains(DataOption, data.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", data.Message, StringComparison.Ordinal);
            Assert.Throws<LaunchOptionsException>(() => Parse($"{DataOption}={value}"));
            var claude = Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, ClaudeOption, value));
            Assert.Contains(ClaudeOption, claude.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", claude.Message, StringComparison.Ordinal);
        }
        foreach (var value in outside)
        {
            var data = Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, value));
            Assert.Contains(DataOption, data.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", data.Message, StringComparison.Ordinal);
            var claude = Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, ClaudeOption, value));
            Assert.Contains(ClaudeOption, claude.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", claude.Message, StringComparison.Ordinal);
        }
        // Ein echtes Programm außerhalb gilt ebenso nicht.
        Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, ClaudeOption, @"C:\Users\u\.local\bin\claude.exe"));
    }

    [Theory]
    [InlineData(DataOption)]
    [InlineData(DataOption + "=")]
    [InlineData(DataOption + "= ")]
    [InlineData(ClaudeOption)]
    [InlineData(ClaudeOption + "=")]
    [InlineData(ClaudeOption + "= ")]
    public void Pruef_Optionen_der_Aufgaben_ohne_Wert_sind_ein_Fehler(string arg)
    {
        var name = arg.Split('=')[0];
        var e = Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, arg));
        Assert.Contains(name, e.Message, StringComparison.Ordinal);
        // Das nächste Argument mit „--“ ist kein Wert; ein Null-Zeichen macht den Pfad ungültig.
        Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, name, "--continue"));
        Assert.Throws<LaunchOptionsException>(() => Parse(DataOption, Data, name, "C:\\a\0b"));
    }

    [Fact]
    public void Ersatz_fuer_claude_nur_mit_eigenem_Aufgabenordner()
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse(ClaudeOption, Probe));
        Assert.Contains(ClaudeOption, e.Message, StringComparison.Ordinal);
        Assert.Contains(DataOption, e.Message, StringComparison.Ordinal);
        // Die Reihenfolge der beiden zählt nicht.
        Assert.Equal(Probe, Parse(ClaudeOption, Probe, DataOption, Data).TaskClaude);
        // --cockpit-tasks-data allein ist erlaubt (Läufe mit dem echten claude.exe in einem Prüf-Ordner).
        Assert.Null(Parse(DataOption, Data).TaskClaude);
    }

    [Fact]
    public void Unbekannte_Option_nennt_die_Pruef_Optionen_der_Aufgaben()
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-tasks"));
        Assert.Contains(DataOption, e.Message, StringComparison.Ordinal);
        Assert.Contains(ClaudeOption, e.Message, StringComparison.Ordinal);
        Assert.Contains(CatalogOption + " <Ordner>", e.Message, StringComparison.Ordinal);
        // jede Angabe der Aufzählung mit „, “ getrennt.
        Assert.Contains("„--cockpit-frame=<links,oben,breite,höhe>“, „--cockpit-start“", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("“,„", e.Message, StringComparison.Ordinal);
    }

    // ---- Ordner des Artefakt-Verzeichnisses für Rauchtests

    private const string CatalogOption = "--cockpit-artifact-catalog";
    private static readonly string Catalog = InTemp("Cockpit Prüfung", "artifact-catalog");

    [Fact]
    public void Artifact_catalog_nur_absolut_unter_Temp()
    {
        // Gültig: gelesen, normalisiert, letzte Angabe gilt, nie an Claude.
        var o = Parse("--continue", CatalogOption, Catalog, "-p", "y");
        Assert.Equal(Catalog, o.ArtifactCatalog);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);
        Assert.Equal(Catalog, Parse($"{CatalogOption}={Catalog}").ArtifactCatalog);
        Assert.Equal(InTemp("a"), Parse(CatalogOption, InTemp("a", "b", "..", ".")).ArtifactCatalog);
        Assert.Equal(InTemp("b"), Parse($"{CatalogOption}={InTemp("a")}", CatalogOption, InTemp("b")).ArtifactCatalog);
        Assert.Null(Parse().ArtifactCatalog);
        Assert.Null(Parse(DataOption, Data).ArtifactCatalog);   // unabhängig von den Optionen der Aufgaben

        // Nicht vollständig: nie gegen den Arbeitsordner auflösen.
        foreach (var value in new[] { "katalog", @".\katalog", @"\katalog", "C:katalog", "C:" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(CatalogOption, value));
            Assert.Contains(CatalogOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
            Assert.Throws<LaunchOptionsException>(() => Parse($"{CatalogOption}={value}"));
        }
        // Vollständig, aber nicht echt unter dem Temp-Ordner – vor allem nie der echte Ort des Verzeichnisses.
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] outside =
        [
            Path.Combine(local, "ClaudeCockpit", "artifacts"),
            Path.Combine(local, "ClaudeCockpit"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeCockpit"),
            @"C:\x",
            @"\\server\freigabe\katalog",
            TempRoot,
            TempRoot.TrimEnd(Path.DirectorySeparatorChar),
            InTemp("..", "x"),
            TempRoot.TrimEnd(Path.DirectorySeparatorChar) + "orary",
        ];
        foreach (var value in outside)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(CatalogOption, value));
            Assert.Contains(CatalogOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        // Ohne Wert, mit „--“ als nächstem Argument oder mit Null-Zeichen: ein Fehler, der die Option nennt.
        string[][] broken = [[CatalogOption], [CatalogOption + "="], [CatalogOption + "= "], [CatalogOption, "--continue"], [CatalogOption, "C:\\a\0b"]];
        foreach (var args in broken)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(args));
            Assert.Contains(CatalogOption, e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]   // ausdrücklich nie in den Ordnern des Cockpits, auch wenn der Temp-Ordner dort liegt
    public void Artifact_catalog_nie_in_den_Ordnern_des_Cockpits()
    {
        const string Local = @"C:\U\AppData\Local";
        const string Roaming = @"C:\U\AppData\Roaming";
        string[] cockpit = [Local + @"\ClaudeCockpit", Roaming + @"\ClaudeCockpit"];
        // TEMP = %LOCALAPPDATA% bzw. %APPDATA%\..: dann läge das echte Verzeichnis „unter dem Temp-Ordner“.
        foreach (var (temp, value) in new[]
                 {
                     (Local + @"\", Local + @"\ClaudeCockpit\artifacts"),
                     (Local + @"\", Local + @"\ClaudeCockpit"),
                     (Local + @"\", Local + @"\ClaudeCockpit\artifacts\..\artifacts\"),
                     (Local, Local + @"\claudecockpit\ARTIFACTS"),   // ohne Rücksicht auf Groß/klein
                     (@"C:\U\AppData\", Roaming + @"\ClaudeCockpit\x"),
                 })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.CatalogFolder(value, temp, cockpit));
            Assert.Contains(CatalogOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Ordner des Cockpits", e.Message, StringComparison.Ordinal);
        }
        // Daneben gilt weiter nur „echt unter dem Temp-Ordner“: ein ähnlicher Name ist kein Ordner des Cockpits.
        Assert.Equal(Local + @"\ClaudeCockpitX\k", LaunchOptions.CatalogFolder(Local + @"\ClaudeCockpitX\k", Local + @"\", cockpit));
        Assert.Equal(Local + @"\Cockpit Prüfung\k", LaunchOptions.CatalogFolder(Local + @"\Cockpit Prüfung\k", Local + @"\", cockpit));
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.CatalogFolder(@"D:\k", Local + @"\", cockpit));   // außerhalb
        Assert.Equal(Catalog, LaunchOptions.CatalogFolder(Catalog, TempRoot, cockpit));
        // Parse nimmt die echten Ordner des Cockpits dieses Rechners.
        var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "artifacts");
        Assert.Throws<LaunchOptionsException>(() => Parse(CatalogOption, real));
    }

    // ---- Ordner der Statusdateien und Prüfprogramm für „claude agents --json“

    private const string CockpitsOption = "--cockpit-cockpits-dir";
    private const string AgentsProbeOption = "--cockpit-agents-probe";
    private static readonly string Cockpits = InTemp("Cockpit Prüfung", "cockpits");
    private static readonly string AgentsProbe = InTemp("Cockpit Prüfung", "probe", "claude-task-probe.exe");

    [Fact]
    public void Cockpits_dir_nur_absolut_unter_Temp()
    {
        // Gültig: gelesen, normalisiert, letzte Angabe gilt, nie an Claude.
        var o = Parse("--continue", CockpitsOption, Cockpits, "-p", "y");
        Assert.Equal(Cockpits, o.CockpitsDir);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);
        Assert.Equal(Cockpits, Parse($"{CockpitsOption}={Cockpits}").CockpitsDir);
        Assert.Equal(InTemp("a"), Parse(CockpitsOption, InTemp("a", "b", "..", ".")).CockpitsDir);
        Assert.Equal(InTemp("b"), Parse($"{CockpitsOption}={InTemp("a")}", CockpitsOption, InTemp("b")).CockpitsDir);
        Assert.Null(Parse().CockpitsDir);
        Assert.Null(Parse(CatalogOption, Catalog).CockpitsDir);   // unabhängig von den übrigen Prüf-Optionen

        // Nicht vollständig: nie gegen den Arbeitsordner auflösen.
        foreach (var value in new[] { "cockpits", @".\cockpits", @"\cockpits", "C:cockpits", "C:" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(CockpitsOption, value));
            Assert.Contains(CockpitsOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
            Assert.Throws<LaunchOptionsException>(() => Parse($"{CockpitsOption}={value}"));
        }
        // Vollständig, aber nicht echt unter dem Temp-Ordner – vor allem nie der echte Ordner der Statusdateien.
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] outside =
        [
            Path.Combine(local, "ClaudeCockpit", "cockpits"),
            Path.Combine(local, "ClaudeCockpit"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeCockpit"),
            @"C:\x",
            @"\\server\freigabe\cockpits",
            TempRoot,
            TempRoot.TrimEnd(Path.DirectorySeparatorChar),
            InTemp("..", "x"),
            TempRoot.TrimEnd(Path.DirectorySeparatorChar) + "orary",
        ];
        foreach (var value in outside)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(CockpitsOption, value));
            Assert.Contains(CockpitsOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        // Ohne Wert, mit „--“ als nächstem Argument oder mit Null-Zeichen: ein Fehler, der die Option nennt.
        string[][] broken = [[CockpitsOption], [CockpitsOption + "="], [CockpitsOption + "= "], [CockpitsOption, "--continue"], [CockpitsOption, "C:\\a\0b"]];
        foreach (var args in broken)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(args));
            Assert.Contains(CockpitsOption, e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]   // Muster --cockpit-artifact-catalog: nie in den Ordnern des Cockpits, auch wenn der Temp-Ordner dort liegt
    public void Cockpits_dir_nie_in_den_Ordnern_des_Cockpits()
    {
        const string Local = @"C:\U\AppData\Local";
        const string Roaming = @"C:\U\AppData\Roaming";
        string[] cockpit = [Local + @"\ClaudeCockpit", Roaming + @"\ClaudeCockpit"];
        foreach (var (temp, value) in new[]
                 {
                     (Local + @"\", Local + @"\ClaudeCockpit\cockpits"),
                     (Local + @"\", Local + @"\ClaudeCockpit"),
                     (Local + @"\", Local + @"\ClaudeCockpit\cockpits\..\cockpits\"),
                     (Local, Local + @"\claudecockpit\COCKPITS"),   // ohne Rücksicht auf Groß/klein
                     (@"C:\U\AppData\", Roaming + @"\ClaudeCockpit\x"),
                 })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.CockpitsFolder(value, temp, cockpit));
            Assert.Contains(CockpitsOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Ordner des Cockpits", e.Message, StringComparison.Ordinal);
            Assert.Contains("Statusdateien", e.Message, StringComparison.Ordinal);
        }
        Assert.Equal(Local + @"\ClaudeCockpitX\c", LaunchOptions.CockpitsFolder(Local + @"\ClaudeCockpitX\c", Local + @"\", cockpit));
        Assert.Equal(Local + @"\Cockpit Prüfung\c", LaunchOptions.CockpitsFolder(Local + @"\Cockpit Prüfung\c", Local + @"\", cockpit));
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.CockpitsFolder(@"D:\c", Local + @"\", cockpit));   // außerhalb
        Assert.Equal(Cockpits, LaunchOptions.CockpitsFolder(Cockpits, TempRoot, cockpit));
        // Der Ordner des Artefakt-Verzeichnisses meldet weiter seinen eigenen Text.
        var catalog = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.CatalogFolder(Local + @"\ClaudeCockpit\artifacts", Local + @"\", cockpit));
        Assert.Contains(CatalogOption, catalog.Message, StringComparison.Ordinal);
        Assert.Contains("Artefakt-Verzeichnis", catalog.Message, StringComparison.Ordinal);
    }

    // ---- Ordner der Statistik für Rauchtests

    private const string StatsOption = "--cockpit-stats-data";
    private static readonly string StatsDir = InTemp("Cockpit Prüfung", "stats");

    [Fact]
    public void StatsData_nur_absolut_unter_Temp_nie_in_Cockpit_Ordnern()
    {
        var o = Parse("--continue", StatsOption, StatsDir, "-p", "y");
        Assert.Equal(StatsDir, o.StatsData);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);   // nie an Claude
        Assert.Equal(StatsDir, Parse($"{StatsOption}={StatsDir}").StatsData);
        Assert.Equal(InTemp("a"), Parse(StatsOption, InTemp("a", "b", "..", ".")).StatsData);
        Assert.Equal(InTemp("b"), Parse($"{StatsOption}={InTemp("a")}", StatsOption, InTemp("b")).StatsData);
        Assert.Null(Parse().StatsData);
        Assert.Null(Parse("--cockpit-artifact-catalog", Catalog).StatsData);   // unabhängig vom Artefakt-Verzeichnis

        foreach (var value in new[] { "stats", @".\stats", @"\stats", "C:stats" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(StatsOption, value));
            Assert.Contains(StatsOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
        }
        foreach (var value in new[] { @"C:\Statistik", Path.Combine(Path.GetDirectoryName(TempRoot.TrimEnd('\\'))!, "x") })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(StatsOption, value));
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        string[][] broken = [[StatsOption], [StatsOption + "="], [StatsOption + "= "], [StatsOption, "--continue"], [StatsOption, "C:\\a\0b"]];
        foreach (var args in broken)
            Assert.Contains(StatsOption, Assert.Throws<LaunchOptionsException>(() => Parse(args)).Message, StringComparison.Ordinal);

        // nie in den Ordnern des Cockpits, auch wenn der Temp-Ordner dort läge
        const string Local = @"C:\U\AppData\Local";
        string[] cockpit = [Local + @"\ClaudeCockpit", @"C:\U\AppData\Roaming\ClaudeCockpit"];
        foreach (var value in new[] { Local + @"\ClaudeCockpit", Local + @"\ClaudeCockpit\stats", Local + @"\claudecockpit\STATS\..\x",
                                      @"C:\U\AppData\Roaming\ClaudeCockpit\x" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.StatsFolder(value, @"C:\U\AppData\", cockpit));
            Assert.Contains(StatsOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Ordner des Cockpits", e.Message, StringComparison.Ordinal);
            Assert.Contains("Statistik", e.Message, StringComparison.Ordinal);
        }
        Assert.Equal(Local + @"\ClaudeCockpitX\s", LaunchOptions.StatsFolder(Local + @"\ClaudeCockpitX\s", Local + @"\", cockpit));
        Assert.Equal(StatsDir, LaunchOptions.StatsFolder(StatsDir, TempRoot, cockpit));
        // die Meldung zu einer unbekannten Option nennt sie
        Assert.Contains(StatsOption + " <Ordner>", Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-stat")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Agents_probe_nur_als_exe_unter_Temp()
    {
        // Gültig: gelesen, normalisiert, letzte Angabe gilt, nie an Claude; unabhängig von --cockpit-tasks-data.
        var o = Parse("--continue", AgentsProbeOption, AgentsProbe, "-p", "y");
        Assert.Equal(AgentsProbe, o.AgentsProbe);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);
        Assert.Null(o.TasksData);
        Assert.Null(o.TaskClaude);
        Assert.Equal(AgentsProbe, Parse($"{AgentsProbeOption}={AgentsProbe}").AgentsProbe);
        Assert.Equal(InTemp("p.exe"), Parse(AgentsProbeOption, InTemp("a", "..", "p.exe")).AgentsProbe);
        Assert.Equal(InTemp("b.exe"), Parse($"{AgentsProbeOption}={InTemp("a.exe")}", AgentsProbeOption, InTemp("b.exe")).AgentsProbe);
        Assert.Equal(InTemp("P.EXE"), Parse(AgentsProbeOption, InTemp("P.EXE")).AgentsProbe);   // Endung ohne Rücksicht auf Groß/klein
        Assert.Null(Parse().AgentsProbe);
        Assert.Null(Parse(DataOption, Data, ClaudeOption, Probe).AgentsProbe);   // --cockpit-task-claude setzt sie nicht

        // Keine .exe: nie über cmd.exe oder eine Dateizuordnung.
        foreach (var value in new[] { InTemp("probe.cmd"), InTemp("probe.bat"), InTemp("probe"), InTemp("probe.exe.txt"), InTemp("probe.ps1") })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(AgentsProbeOption, value));
            Assert.Contains(AgentsProbeOption, e.Message, StringComparison.Ordinal);
            Assert.Contains(".exe", e.Message, StringComparison.Ordinal);
        }
        // Nicht vollständig: nie gegen den Arbeitsordner auflösen.
        foreach (var value in new[] { "probe.exe", @".\probe.exe", @"\probe.exe", "C:probe.exe" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(AgentsProbeOption, value));
            Assert.Contains(AgentsProbeOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
        }
        // Vollständig, aber nicht echt unter dem Temp-Ordner – vor allem nie das echte Claude.
        foreach (var value in new[] { @"C:\Users\u\.local\bin\claude.exe", @"\\server\freigabe\claude.exe", InTemp("..", "claude.exe") })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(AgentsProbeOption, value));
            Assert.Contains(AgentsProbeOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        // Ohne Wert, mit „--“ als nächstem Argument oder mit Null-Zeichen: ein Fehler, der die Option nennt.
        string[][] broken = [[AgentsProbeOption], [AgentsProbeOption + "="], [AgentsProbeOption + "= "], [AgentsProbeOption, "--continue"], [AgentsProbeOption, "C:\\a\0b.exe"]];
        foreach (var args in broken)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(args));
            Assert.Contains(AgentsProbeOption, e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Unbekannte_Option_nennt_die_Pruef_Optionen_der_Zentrale()
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-central"));
        Assert.Contains(CockpitsOption + " <Ordner>", e.Message, StringComparison.Ordinal);
        Assert.Contains(AgentsProbeOption + " <Programm>", e.Message, StringComparison.Ordinal);
    }

    [Fact]   // links, oben, Breite, Höhe; negativ erlaubt (Bildschirm links vom Hauptbildschirm)
    public void Frame_mit_Gleichheitszeichen_wird_gelesen()
    {
        var o = Parse("--cockpit-cwd", @"D:\p", "--cockpit-frame=-1910,8,1500,1300", "--continue");
        Assert.Equal(new PixelRect(-1910, 8, -410, 1308), o.Frame);
        Assert.Equal(["--continue"], o.ClaudeArgs);   // nie an Claude
        Assert.Null(Parse("--continue").Frame);
        Assert.Equal(new PixelRect(5, 6, 8, 10), Parse("--cockpit-frame=1,2,3,4", "--cockpit-frame=5,6,3,4").Frame);   // die letzte gilt
        Assert.Equal(new PixelRect(0, 0, 32767, 32767), Parse("--cockpit-frame=0,0,32767,32767").Frame);
        Assert.Equal(new PixelRect(-32767, -32767, -32766, -32766), Parse("--cockpit-frame=-32767,-32767,1,1").Frame);
    }

    [Theory]
    [InlineData("--cockpit-frame")]                  // ohne „=“
    [InlineData("--cockpit-frame=")]
    [InlineData("--cockpit-frame=1,2,3")]            // drei Zahlen
    [InlineData("--cockpit-frame=1,2,3,4,5")]
    [InlineData("--cockpit-frame=1,2,x,4")]
    [InlineData("--cockpit-frame=1,2,3.5,4")]
    [InlineData("--cockpit-frame=1,,3,4")]
    [InlineData("--cockpit-frame=1,2,3,-4")]         // Höhe <= 0
    [InlineData("--cockpit-frame=32768,0,10,10")]    // außerhalb ±32 767
    [InlineData("--cockpit-frame=0,-32768,10,10")]
    [InlineData("--cockpit-frame=0,0,32768,10")]
    [InlineData("--cockpit-frame=99999999999,0,10,10")]
    public void Frame_ohne_Gleichheitszeichen_oder_mit_drei_Zahlen_ist_ungueltig(string arg)
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse(arg));
        Assert.Contains("--cockpit-frame", e.Message, StringComparison.Ordinal);
        // Der Wert im nächsten Argument zählt nicht.
        if (!arg.Contains('=')) Assert.Throws<LaunchOptionsException>(() => Parse(arg, "1,2,3,4"));
    }

    [Fact]
    public void Frame_Breite_0_ist_ungueltig()
    {
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-frame=0,0,0,10"));
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-frame=0,0,10,0"));
    }

    [Fact]   // die Zentrale hat keinen Rahmen: wie „--cockpit-cwd“ ein Widerspruch
    public void Frame_mit_cockpit_start_ist_ungueltig()
    {
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-start", "--cockpit-frame=0,0,10,10"));
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-pick-folder", "--cockpit-frame=0,0,10,10"));
    }

    // ---- Ordner von guide.json für Rauchtests

    private const string GuideOption = "--cockpit-guide-data";
    private static readonly string GuideDir = InTemp("Cockpit Prüfung", "guide");

    [Fact]
    public void GuideData_nur_absolut_unter_Temp_nie_in_Cockpit_Ordnern()
    {
        var o = Parse("--continue", GuideOption, GuideDir, "-p", "y");
        Assert.Equal(GuideDir, o.GuideData);
        Assert.True(o.HasTestOptions);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);   // nie an Claude
        Assert.Equal(GuideDir, Parse($"{GuideOption}={GuideDir}").GuideData);
        Assert.Equal(InTemp("b"), Parse($"{GuideOption}={InTemp("a")}", GuideOption, InTemp("b")).GuideData);
        Assert.Null(Parse().GuideData);
        Assert.Null(Parse(StatsOption, StatsDir).GuideData);   // unabhängig von den übrigen Prüf-Optionen

        foreach (var value in new[] { "guide", @".\guide", @"\guide", "C:guide" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(GuideOption, value));
            Assert.Contains(GuideOption, e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
        }
        foreach (var value in new[] { @"C:\Anleitung", Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(TempRoot))!, "x") })
            Assert.Contains("Temp-Ordner", Assert.Throws<LaunchOptionsException>(() => Parse(GuideOption, value)).Message, StringComparison.Ordinal);
        foreach (var args in new string[][] { [GuideOption], [GuideOption + "="], [GuideOption, "--continue"] })
            Assert.Contains(GuideOption, Assert.Throws<LaunchOptionsException>(() => Parse(args)).Message, StringComparison.Ordinal);
    }

    [Fact]   // nie in den Ordnern des Cockpits, auch wenn der Temp-Ordner dort läge (dort liegt die echte guide.json)
    public void GuideFolder_im_Cockpit_Ordner_abgelehnt()
    {
        const string Parent = @"C:\U\AppData\Local";
        string[] cockpit = [Parent + @"\ClaudeCockpit"];
        foreach (var value in new[] { Parent + @"\ClaudeCockpit", Parent + @"\ClaudeCockpit\g", Parent + @"\claudecockpit\X\..\y" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.GuideFolder(value, Parent + @"\", cockpit));
            Assert.Contains("Ordner des Cockpits", e.Message, StringComparison.Ordinal);
            Assert.Contains("dort liegt der echte Stand der Anleitung", e.Message, StringComparison.Ordinal);
        }
        Assert.Equal(Parent + @"\Cockpit Prüfung\g", LaunchOptions.GuideFolder(Parent + @"\Cockpit Prüfung\g", Parent + @"\", cockpit));
    }

    // ---- Standardort und freier Platz für Rauchtests

    private const string ArchiveDefaultOption = "--cockpit-archive-default";
    private const string ArchiveDefaultFreeOption = "--cockpit-archive-default-free";
    private static readonly string ArchiveDefaultDir = InTemp("Cockpit Prüfung", "std");

    private const string FreeValueText =
        "Bei der Option „--cockpit-archive-default-free“ muss eine ganze Zahl von 0 bis 1000000 (GB) stehen (nur für Rauchtests).";

    [Fact]   // Muster --cockpit-stats-data: sonst legte ein Rauchtest das echte Archiv am Standardort an
    public void ArchiveDefault_unter_Temp_angenommen()
    {
        var o = Parse("--continue", ArchiveDefaultOption, ArchiveDefaultDir, "-p", "y");
        Assert.Equal(ArchiveDefaultDir, o.ArchiveDefault);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);   // nie an Claude
        Assert.Null(o.ArchiveDefaultFreeGb);
        Assert.Equal(ArchiveDefaultDir, Parse($"{ArchiveDefaultOption}={ArchiveDefaultDir}").ArchiveDefault);
        Assert.Equal(InTemp("a"), Parse(ArchiveDefaultOption, InTemp("a", "b", "..", ".")).ArchiveDefault);   // normalisiert
        Assert.Equal(InTemp("b"), Parse($"{ArchiveDefaultOption}={InTemp("a")}", ArchiveDefaultOption, InTemp("b")).ArchiveDefault);   // die letzte gilt
        Assert.Null(Parse().ArchiveDefault);
        Assert.Null(Parse().ArchiveDefaultFreeGb);
        Assert.Null(Parse(StatsOption, StatsDir).ArchiveDefault);   // unabhängig von den übrigen Prüf-Optionen
        Assert.Null(Parse("--cockpit-archive-source", ArchiveDefaultDir).ArchiveDefault);   // die Quelle setzt ihn nicht
    }

    [Fact]
    public void ArchiveDefault_ausserhalb_Temp_abgelehnt()
    {
        foreach (var value in new[] { @"C:\x", Path.Combine(Path.GetDirectoryName(TempRoot.TrimEnd('\\'))!, "x"), TempRoot })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(ArchiveDefaultOption, value));
            Assert.Contains("„" + ArchiveDefaultOption + "“", e.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        // Nicht vollständig: nie gegen den Arbeitsordner auflösen.
        foreach (var value in new[] { "std", @".\std", @"\std", "C:std" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => Parse(ArchiveDefaultOption, value));
            Assert.Contains("„" + ArchiveDefaultOption + "“", e.Message, StringComparison.Ordinal);
            Assert.Contains("vollständiger Pfad", e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]   // nie in den Ordnern des Cockpits, auch wenn der Temp-Ordner dort läge (dort liegt das echte Archiv)
    public void ArchiveDefaultFolder_im_Cockpit_Ordner_abgelehnt()
    {
        const string Parent = @"C:\U\AppData\Local";
        string[] cockpit = [Parent + @"\ClaudeCockpit"];
        foreach (var value in new[] { Parent + @"\ClaudeCockpit", Parent + @"\ClaudeCockpit\archiv", Parent + @"\claudecockpit\ARCHIV\..\x" })
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.ArchiveDefaultFolder(value, Parent + @"\", cockpit));
            Assert.Contains("„" + ArchiveDefaultOption + "“", e.Message, StringComparison.Ordinal);
            Assert.Contains("Ordner des Cockpits", e.Message, StringComparison.Ordinal);
            Assert.Contains("dort liegt das echte Archiv", e.Message, StringComparison.Ordinal);
        }
        Assert.Equal(Parent + @"\ClaudeCockpitX\a", LaunchOptions.ArchiveDefaultFolder(Parent + @"\ClaudeCockpitX\a", Parent + @"\", cockpit));
        Assert.Equal(Parent + @"\Cockpit Prüfung\std", LaunchOptions.ArchiveDefaultFolder(Parent + @"\Cockpit Prüfung\std", Parent + @"\", cockpit));
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.ArchiveDefaultFolder(@"D:\a", Parent + @"\", cockpit));   // außerhalb
        Assert.Equal(ArchiveDefaultDir, LaunchOptions.ArchiveDefaultFolder(ArchiveDefaultDir, TempRoot, cockpit));
    }

    [Fact]
    public void ArchiveDefault_ohne_Wert_abgelehnt()
    {
        string[][] broken =
        [
            [ArchiveDefaultOption], [ArchiveDefaultOption + "="], [ArchiveDefaultOption + "= "], [ArchiveDefaultOption, "--continue"],
            [ArchiveDefaultOption, "C:\\a\0b"],
        ];
        foreach (var args in broken)
            Assert.Contains("„" + ArchiveDefaultOption + "“", Assert.Throws<LaunchOptionsException>(() => Parse(args)).Message, StringComparison.Ordinal);
        // Auch der freie Platz braucht einen Wert; das nächste Argument mit „--“ ist nie sein Wert.
        foreach (var args in new string[][] { [ArchiveDefaultOption, ArchiveDefaultDir, ArchiveDefaultFreeOption],
                                              [ArchiveDefaultOption, ArchiveDefaultDir, ArchiveDefaultFreeOption, "--continue"] })
            Assert.Equal(FreeValueText, Assert.Throws<LaunchOptionsException>(() => Parse(args)).Message);
    }

    [Fact]   // nur für die Prüfung „zu wenig Platz“ am Standardort; ohne eigenen Standardort gälte sie dem echten
    public void ArchiveDefaultFree_nur_mit_ArchiveDefault()
    {
        const string Alone = "„--cockpit-archive-default-free“ gilt nur zusammen mit „--cockpit-archive-default“ (nur für Rauchtests).";
        Assert.Equal(Alone, Assert.Throws<LaunchOptionsException>(() => Parse(ArchiveDefaultFreeOption, "5")).Message);
        Assert.Equal(Alone, Assert.Throws<LaunchOptionsException>(() => Parse(ArchiveDefaultFreeOption, "5", StatsOption, StatsDir)).Message);
        var o = Parse(ArchiveDefaultFreeOption, "5", ArchiveDefaultOption, ArchiveDefaultDir);   // Reihenfolge gleich
        Assert.Equal(5, o.ArchiveDefaultFreeGb);
        Assert.Equal(ArchiveDefaultDir, o.ArchiveDefault);
        Assert.Empty(o.ClaudeArgs);   // nie an Claude
        Assert.Equal(7, Parse(ArchiveDefaultOption, ArchiveDefaultDir, $"{ArchiveDefaultFreeOption}=5", ArchiveDefaultFreeOption, "7").ArchiveDefaultFreeGb);
    }

    [Theory]
    [InlineData("0", 0L)]
    [InlineData("5", 5L)]
    [InlineData("1000000", 1000000L)]
    [InlineData("-1", null)]
    [InlineData("abc", null)]
    [InlineData("1.5", null)]
    [InlineData("1000001", null)]
    [InlineData("", null)]
    public void ArchiveDefaultFree_Werte(string value, long? expected)
    {
        string[][] forms = [[ArchiveDefaultOption, ArchiveDefaultDir, ArchiveDefaultFreeOption, value],
                            [ArchiveDefaultOption, ArchiveDefaultDir, $"{ArchiveDefaultFreeOption}={value}"]];
        foreach (var args in forms)
        {
            if (expected is { } gb)
            {
                var o = Parse(args);
                Assert.Equal(gb, o.ArchiveDefaultFreeGb);
                Assert.Empty(o.ClaudeArgs);
            }
            else
            {
                Assert.Equal(FreeValueText, Assert.Throws<LaunchOptionsException>(() => Parse(args)).Message);
            }
        }
    }

    /// <summary>Optionen mit genau der Prüf-Option <paramref name="option"/> (Eigenschaft gesetzt, ohne Partner-Regeln des Parsers).</summary>
    private static LaunchOptions WithTestOption(string option)
    {
        var o = new LaunchOptions(@"C:\w", []);
        var path = InTemp("Cockpit Prüfung", "x");
        return option switch
        {
            "--cockpit-archive-source" => o with { ArchiveSource = path },
            "--cockpit-recent-folders" => o with { RecentFoldersFile = path },
            "--cockpit-artifact-view-data" => o with { ArtifactViewData = path },
            "--cockpit-tasks-data" => o with { TasksData = path },
            "--cockpit-task-claude" => o with { TaskClaude = path },
            "--cockpit-artifact-catalog" => o with { ArtifactCatalog = path },
            "--cockpit-cockpits-dir" => o with { CockpitsDir = path },
            "--cockpit-agents-probe" => o with { AgentsProbe = path },
            "--cockpit-stats-data" => o with { StatsData = path },
            "--cockpit-guide-data" => o with { GuideData = path },
            "--cockpit-archive-default" => o with { ArchiveDefault = path },
            "--cockpit-archive-default-free" => o with { ArchiveDefaultFreeGb = 5 },
            "--cockpit-language" => o with { Language = UiLanguage.En },
            _ => throw new ArgumentOutOfRangeException(nameof(option), option, null),
        };
    }

    [Theory]   // jede Prüf-Option, die HandoffArguments.AddTestOptions weiterreicht
    [InlineData("--cockpit-archive-source")]
    [InlineData("--cockpit-recent-folders")]
    [InlineData("--cockpit-artifact-view-data")]
    [InlineData("--cockpit-tasks-data")]
    [InlineData("--cockpit-task-claude")]
    [InlineData("--cockpit-artifact-catalog")]
    [InlineData("--cockpit-cockpits-dir")]
    [InlineData("--cockpit-agents-probe")]
    [InlineData("--cockpit-stats-data")]
    [InlineData("--cockpit-guide-data")]
    [InlineData("--cockpit-archive-default")]
    [InlineData("--cockpit-archive-default-free")]
    [InlineData("--cockpit-language")]
    public void HasTestOptions_je_Option(string option)
    {
        var o = WithTestOption(option);
        Assert.True(o.HasTestOptions);
        Assert.Contains(option, HandoffArguments.BuildCentral(o, pickFolder: false));   // dieselbe Liste wie AddTestOptions
    }

    [Theory]   // keine Prüf-Option: Ordner, Rahmen, Merker, Zentrale, Abmelden der Benachrichtigungen
    [InlineData("")]
    [InlineData(@"--cockpit-cwd|C:\p")]
    [InlineData("--cockpit-frame=0,0,10,10")]
    [InlineData("--cockpit-from-start")]
    [InlineData(@"--cockpit-cwd|C:\p|--cockpit-frame=0,0,10,10|--cockpit-from-start|--continue")]
    [InlineData("--cockpit-start")]
    [InlineData("--cockpit-pick-folder")]
    [InlineData("--cockpit-unregister-notifications")]
    public void HasTestOptions_ohne_Pruef_Option(string args)
    {
        var o = Parse(args.Length == 0 ? [] : args.Split('|'));
        Assert.False(o.HasTestOptions);
        Assert.Equal([LaunchOptions.StartOption], HandoffArguments.BuildCentral(o, pickFolder: false));
    }

    [Fact]   // Wächter gegen eine neue Option, die nur an einer der beiden Stellen nachgetragen wird
    public void HasTestOptions_gleich_den_Optionen_der_Uebergabe()
    {
        foreach (var property in typeof(LaunchOptions).GetProperties())
        {
            if (!property.CanWrite || property.Name is nameof(LaunchOptions.WorkingDirectory) or nameof(LaunchOptions.ClaudeArgs)) continue;
            var o = new LaunchOptions(@"C:\w", []);
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            object value = type == typeof(string) ? InTemp("Cockpit Prüfung", "x")
                : type == typeof(bool) ? true
                : type == typeof(long) ? 5L
                : type == typeof(UiLanguage) ? UiLanguage.En
                : type == typeof(PixelRect) ? new PixelRect(0, 0, 10, 10)
                : type == typeof(WindowPlacement) ? new WindowPlacement(0, 0, 10, 10, false)
                : throw new InvalidOperationException($"Typ der Eigenschaft {property.Name} unbekannt: {type}");
            property.SetValue(o, value);
            var handedOn = HandoffArguments.BuildCentral(o, pickFolder: false).Count > 1;
            Assert.True(handedOn == o.HasTestOptions, $"{property.Name}: weitergereicht {handedOn}, HasTestOptions {o.HasTestOptions}");
        }
    }

    [Fact]
    public void Language_de_und_en_in_beiden_Schreibweisen()
    {
        Assert.Equal(UiLanguage.En, Parse("--cockpit-language", "en").Language);
        Assert.Equal(UiLanguage.De, Parse("--cockpit-language=de").Language);
        Assert.Null(Parse().Language);
    }

    [Theory]
    [InlineData("--cockpit-language", "fr")]
    [InlineData("--cockpit-language", "auto")]
    [InlineData("--cockpit-language", "EN")]
    [InlineData("--cockpit-language")]
    [InlineData("--cockpit-language", "--continue")]
    [InlineData("--cockpit-language=")]
    public void Language_ungueltig_wirft(params string[] args) =>
        Assert.Throws<LaunchOptionsException>(() => Parse(args));

    [Fact]
    public void Language_doppelt_wirft() =>
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-language", "de", "--cockpit-language", "en"));

    [Fact]
    public void Unbekannte_Option_nennt_neue_Optionen()
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-archive"));
        Assert.Contains(ArchiveDefaultOption + " <Ordner>", e.Message, StringComparison.Ordinal);
        Assert.Contains(ArchiveDefaultFreeOption + " <GB>", e.Message, StringComparison.Ordinal);
        Assert.Contains("--cockpit-language <de|en>", e.Message, StringComparison.Ordinal);
        Assert.Contains("--cockpit-update-feed <Adresse>", e.Message, StringComparison.Ordinal);
        Assert.Contains("--cockpit-update-data <Ordner>", e.Message, StringComparison.Ordinal);
        Assert.Contains("--cockpit-update-key <Base64>", e.Message, StringComparison.Ordinal);
    }

    // Prüf-Feed, Prüf-Ordner und Prüf-Schlüssel
    private const string UpdFeed = "http://127.0.0.1:5123/";

    private static string UpdKey(System.Security.Cryptography.ECCurve curve)
    {
        using var k = System.Security.Cryptography.ECDsa.Create(curve);
        return Convert.ToBase64String(k.ExportSubjectPublicKeyInfo());
    }

    [Fact]
    public void Update_Dreiklang_wird_gelesen()
    {
        var data = InTemp("Cockpit Prüfung", "upd");
        var key = UpdKey(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var o = Parse("--cockpit-update-feed", UpdFeed, "--cockpit-update-data", data, "--cockpit-update-key", key);
        Assert.Equal(UpdFeed, o.UpdateFeed);
        Assert.Equal(data, o.UpdateData);
        Assert.Equal(key, o.UpdateKey);
        Assert.True(o.HasTestOptions);
        Assert.True(Parse("--cockpit-update-feed", UpdFeed, "--cockpit-update-data", data).HasTestOptions);
        Assert.Empty(o.ClaudeArgs);
    }

    [Theory]
    [InlineData("http://localhost:5123/", "--cockpit-update-feed erwartet http://127.0.0.1:‹Port›/.")]
    [InlineData("https://127.0.0.1:5123/", "--cockpit-update-feed erwartet http://127.0.0.1:‹Port›/.")]
    [InlineData("http://127.0.0.1/", "--cockpit-update-feed erwartet http://127.0.0.1:‹Port›/.")]
    public void Update_Feed_ungueltig_wirft(string feed, string message)
    {
        var data = InTemp("Cockpit Prüfung", "upd");
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-update-feed", feed, "--cockpit-update-data", data));
        Assert.Equal(message, e.Message);
    }

    [Fact]
    public void Update_Feed_ohne_Data_wirft()
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-update-feed", UpdFeed));
        Assert.Equal("--cockpit-update-feed braucht --cockpit-update-data.", e.Message);
    }

    [Fact]
    public void Update_Key_ohne_Feed_wirft()
    {
        var key = UpdKey(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var e = Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-update-key", key));
        Assert.Equal("--cockpit-update-key gilt nur zusammen mit --cockpit-update-feed.", e.Message);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("P384")]
    public void Update_Key_ungueltig_wirft(string kind)
    {
        var data = InTemp("Cockpit Prüfung", "upd");
        var key = kind == "P384" ? UpdKey(System.Security.Cryptography.ECCurve.NamedCurves.nistP384) : kind;
        var e = Assert.Throws<LaunchOptionsException>(() =>
            Parse("--cockpit-update-feed", UpdFeed, "--cockpit-update-data", data, "--cockpit-update-key", key));
        Assert.Equal("--cockpit-update-key erwartet einen öffentlichen P-256-Schlüssel (Base64).", e.Message);
    }

    [Fact]
    public void Update_Data_ausserhalb_von_Temp_wirft()
    {
        var e = Assert.Throws<LaunchOptionsException>(() =>
            Parse("--cockpit-update-feed", UpdFeed, "--cockpit-update-data", @"C:\Windows\upd"));
        Assert.Contains("--cockpit-update-data", e.Message, StringComparison.Ordinal);
        Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
    }

    // --cockpit-window=links,oben,breite,höhe[,max] (einmalige Lage beim Wiederöffnen).
    [Fact]
    public void Window_vier_Werte()
    {
        var o = Parse("--cockpit-window=-1910,8,1500,1300");
        Assert.Equal(new WindowPlacement(-1910, 8, 1500, 1300, false), o.Window);
        Assert.Empty(o.ClaudeArgs);
        Assert.Null(Parse("--continue").Window);
        Assert.Equal(new WindowPlacement(1, 2, 3, 4, false), Parse("--cockpit-window=0,0,9,9", "--cockpit-window=1,2,3,4").Window);   // die letzte gilt
        Assert.Equal(new WindowPlacement(-32767, 32767, 32767, 1, false), Parse("--cockpit-window=-32767,32767,32767,1").Window);
    }

    [Fact]
    public void Window_mit_max_ist_maximiert()
        => Assert.Equal(new WindowPlacement(10, 20, 800, 600, true), Parse("--cockpit-window=10,20,800,600,max").Window);

    [Theory]
    [InlineData("--cockpit-window=1,2,3")]
    [InlineData("--cockpit-window=1,2,0,4")]
    [InlineData("--cockpit-window=1,2,3,0")]
    [InlineData("--cockpit-window=1,2,-3,4")]
    [InlineData("--cockpit-window=40000,2,3,4")]
    [InlineData("--cockpit-window=1,2,3,40000")]
    [InlineData("--cockpit-window=1,2,3,4,min")]
    [InlineData("--cockpit-window=1,2,3,4,max,x")]
    [InlineData("--cockpit-window=a,2,3,4")]
    [InlineData("--cockpit-window=")]
    [InlineData("--cockpit-window")]
    public void Window_ungueltig(string arg)
    {
        var e = Assert.Throws<LaunchOptionsException>(() => Parse(arg));
        Assert.Contains("--cockpit-window", e.Message);
    }

    [Fact]
    public void Window_ohne_Gleichheitszeichen_nimmt_nie_das_naechste_Argument()
        => Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-window", "1,2,3,4"));

    [Fact]
    public void Window_nicht_mit_start_oder_frame()
    {
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-start", "--cockpit-window=1,2,3,4"));
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-pick-folder", "--cockpit-window=1,2,3,4"));
        Assert.Throws<LaunchOptionsException>(() => Parse("--cockpit-frame=1,2,3,4", "--cockpit-window=1,2,3,4"));
    }

    [Fact]
    public void Window_ist_keine_Pruefoption()
    {
        Assert.False(Parse("--cockpit-window=1,2,3,4").HasTestOptions);
        Assert.Equal([], HandoffArguments.TestArguments(Parse("--cockpit-window=1,2,3,4")));
    }
}
