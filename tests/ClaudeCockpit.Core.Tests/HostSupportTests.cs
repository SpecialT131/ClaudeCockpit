// HostSupportTests.cs
// Stand: 2026-12-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitOriginTests
{
    [Fact]   // Seite des Vorschaufensters, Kennung als Fragment
    public void Vorschauseite_traegt_die_Kennung_im_Fragment()
    {
        Assert.Equal("https://cockpit.example/preview.html#p3", CockpitOrigin.PreviewPage("p3"));
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.PreviewPage("p3")));
        Assert.Equal("https://cockpit.example/preview.html#" + new string('a', 40), CockpitOrigin.PreviewPage(new string('a', 40)));
        foreach (var bad in new[] { "a b", "", "p3\n", new string('a', 41), "ä", "a#b" })
            Assert.Throws<ArgumentException>(() => CockpitOrigin.PreviewPage(bad));
        Assert.Throws<ArgumentException>(() => CockpitOrigin.PreviewPage(null!));
    }

    [Theory]
    [InlineData("https://cockpit.example/", true)]
    [InlineData("https://cockpit.example/index.html", true)]
    [InlineData("https://cockpit.example/vendor/xterm/xterm.js?v=1#x", true)]
    [InlineData("https://COCKPIT.EXAMPLE/index.html", true)]
    [InlineData("https://cockpit.example:443/index.html", true)]
    [InlineData("http://cockpit.example/index.html", false)]
    [InlineData("https://cockpit.example:8443/index.html", false)]
    [InlineData("https://user@cockpit.example/index.html", false)]
    [InlineData("https://cockpit.example.evil.example/", false)]
    [InlineData("https://evil.example/cockpit.example/", false)]
    [InlineData("https://cockpit.example./", false)]
    [InlineData("https://xcockpit.example/", false)]
    [InlineData("about:blank", false)]
    [InlineData("data:text/html,<p>x</p>", false)]
    [InlineData("blob:https://cockpit.example/0f8c", false)]
    [InlineData("file:///C:/x/index.html", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/index.html", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Nur_Seiten_von_cockpit_example_sind_intern(string? uri, bool expected)
    {
        Assert.Equal(expected, CockpitOrigin.IsInternal(uri));
    }

    // Rahmen der Markdown-Vorschau (iframe srcdoc) – nur genau about:srcdoc dazu.
    [Theory]
    [InlineData("about:srcdoc", true)]
    [InlineData("https://cockpit.example/index.html", true)]
    [InlineData("ABOUT:SRCDOC", false)]
    [InlineData("about:srcdoc#t", false)]
    [InlineData("about:srcdoc ", false)]
    [InlineData("about:blank", false)]
    [InlineData("https://example.invalid/", false)]
    [InlineData("blob:https://cockpit.example/1", false)]
    [InlineData("data:text/html,x", false)]
    [InlineData(null, false)]
    public void Frames_dürfen_nur_eigene_Seiten_und_srcdoc_laden(string? uri, bool expected) =>
        Assert.Equal(expected, CockpitOrigin.IsAllowedFrame(uri));

    [Fact]
    public void Die_Seite_selbst_nie_als_srcdoc() => Assert.False(CockpitOrigin.IsInternal("about:srcdoc"));

    [Fact]
    public void Agentenseite_liegt_auf_cockpit_example()   // eine Seite, ohne Fragment
    {
        Assert.Equal("https://cockpit.example/agents.html", CockpitOrigin.AgentsPage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.AgentsPage));
        Assert.Null(typeof(CockpitOrigin).GetMethod("WorkflowPage"));
    }

    [Fact]
    public void Startseite_liegt_auf_cockpit_example()
    {
        Assert.Equal("cockpit.example", CockpitOrigin.HostName);
        Assert.Equal("https://cockpit.example/index.html", CockpitOrigin.StartPage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.StartPage));
    }
}

public sealed class LogFilesTests
{
    private static readonly DateOnly Today = new(2026, 10, 20);

    [Fact]
    public void Protokolldatei_heißt_nach_dem_Tag()
    {
        Assert.Equal("cockpit-2026-10-20.log", LogFiles.FileName(Today));
        Assert.Equal("cockpit-2026-01-05.log", LogFiles.FileName(new DateOnly(2026, 1, 5)));
        Assert.Equal(14, LogFiles.RetentionDays);
    }

    [Fact]
    public void UpdateFileName_passt_zum_Suchmuster()
    {
        var name = LogFiles.UpdateFileName(Today);
        Assert.Equal("cockpit-update-2026-10-20.log", name);
        Assert.True(System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(LogFiles.SearchPattern, name, true));
        Assert.True(LogFiles.IsExpired(LogFiles.UpdateFileName(new DateOnly(2026, 10, 5)), Today));
        Assert.False(LogFiles.IsExpired(LogFiles.UpdateFileName(new DateOnly(2026, 10, 6)), Today));
    }

    [Theory]
    [InlineData("cockpit-2026-10-05.log", true)]   // 15 Tage alt
    [InlineData("cockpit-2025-12-31.log", true)]
    [InlineData("COCKPIT-2026-10-01.LOG", true)]   // Windows: Groß-/Kleinschreibung egal
    [InlineData("cockpit-2026-10-06.log", false)]  // genau 14 Tage alt: bleibt
    [InlineData("cockpit-2026-10-20.log", false)]  // heute
    [InlineData("cockpit-2026-10-21.log", false)]  // Zukunft (Uhr verstellt): bleibt
    public void Protokolle_älter_als_14_Tage_sind_abgelaufen(string fileName, bool expected)
    {
        Assert.Equal(expected, LogFiles.IsExpired(fileName, Today));
    }

    [Theory]
    [InlineData("cockpit-2026-13-01.log")]
    [InlineData("cockpit-2026-02-30.log")]
    [InlineData("cockpit-2020-1-01.log")]
    [InlineData("cockpit-2020-01-01.log.bak")]
    [InlineData("cockpit-2020-01-01.txt")]
    [InlineData("cockpit-2020-01-01-x.log")]
    [InlineData("xcockpit-2020-01-01.log")]
    [InlineData("anderes-2020-01-01.log")]
    [InlineData("cockpit-２０２０-01-01.log")] // Ziffern in voller Breite gelten nicht als Datum
    [InlineData("")]
    [InlineData(null)]
    public void Fremde_Dateien_gelten_nie_als_abgelaufen(string? fileName)
    {
        Assert.False(LogFiles.IsExpired(fileName, Today));
    }

    [Fact]   // Protokoll von cockpit-mcp.exe, vom Cockpit beim Start mit aufgeräumt
    public void Protokoll_des_Servers_hat_eigenen_Namen_und_wird_aufgeraeumt()
    {
        var day = new DateOnly(2026, 11, 18);
        var name = LogFiles.McpFileName(day);
        Assert.Equal("cockpit-mcp-2026-11-18.log", name);
        Assert.Equal("cockpit-mcp-2026-01-05.log", LogFiles.McpFileName(new DateOnly(2026, 1, 5)));
        // FileLog.Open sucht mit SearchPattern – der Name muss darunter fallen.
        Assert.True(System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(LogFiles.SearchPattern, name));

        Assert.False(LogFiles.IsExpired(name, day));
        Assert.False(LogFiles.IsExpired(name, day.AddDays(14)));   // genau 14 Tage alt: bleibt
        Assert.True(LogFiles.IsExpired(name, day.AddDays(15)));
        Assert.True(LogFiles.IsExpired("COCKPIT-MCP-2026-11-18.LOG", day.AddDays(15)));
        Assert.False(LogFiles.IsExpired("cockpit-mcp-2026-11-19.log", day));   // Zukunft: bleibt

        foreach (var foreign in new[]
                 {
                     "cockpit-mcp-2020-01-01-x.log", "cockpit-mcpx-2020-01-01.log", "cockpit-mcp-mcp-2020-01-01.log",
                     "cockpit-xyz-2020-01-01.log", "cockpit-mcp-2020-13-01.log", "cockpit-mcp2020-01-01.log",
                     "cockpit--2020-01-01.log", "mcp-2020-01-01.log",
                 })
            Assert.False(LogFiles.IsExpired(foreign, day.AddDays(3650)), foreign);
    }

    [Fact]
    public void Protokoll_des_Uebergabe_Programms_wird_aufgeraeumt()
    {
        var day = new DateOnly(2026, 12, 21);
        var name = LogFiles.HandoverFileName(day);
        Assert.Equal("cockpit-handover-2026-12-21.log", name);
        Assert.Equal("cockpit-handover-2026-01-05.log", LogFiles.HandoverFileName(new DateOnly(2026, 1, 5)));
        Assert.True(System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(LogFiles.SearchPattern, name, true));

        Assert.False(LogFiles.IsExpired(name, day));
        Assert.False(LogFiles.IsExpired(name, day.AddDays(14)));   // genau 14 Tage alt: bleibt
        Assert.True(LogFiles.IsExpired(name, day.AddDays(15)));
        Assert.True(LogFiles.IsExpired("COCKPIT-HANDOVER-2026-12-21.LOG", day.AddDays(15)));
        Assert.False(LogFiles.IsExpired("cockpit-handover-2026-12-22.log", day));   // Zukunft: bleibt

        foreach (var foreign in new[]
                 {
                     "cockpit-handover-2020-01-01-x.log", "cockpit-handoverx-2020-01-01.log", "cockpit-handover-mcp-2020-01-01.log",
                     "cockpit-handover2020-01-01.log", "cockpit-handover-2020-13-01.log", "handover-2020-01-01.log",
                 })
            Assert.False(LogFiles.IsExpired(foreign, day.AddDays(3650)), foreign);
    }
}

public sealed class SessionFoldersTests
{
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
    private const string Id = "0c0c0c0c-1111-2222-3333-444444444444";

    [Fact]
    public void Sitzungsdatei_liegt_unter_LocalAppData()
    {
        var g = new Guid(Id);

        Assert.Equal(@"C:\L\ClaudeCockpit\sessions\0c0c0c0c-1111-2222-3333-444444444444\hooks.json", SessionFolders.SettingsPath(@"C:\L", g));
        Assert.Equal(@"C:\L\ClaudeCockpit\sessions", SessionFolders.Root(@"C:\L"));
        Assert.Equal(2, SessionFolders.RetentionDays);
    }

    [Theory]
    [InlineData(Id, 3.0, true)]
    [InlineData(Id, 2.0 + 1.0 / 86400, true)]                       // eine Sekunde über zwei Tage
    [InlineData(Id, 1.0, false)]
    [InlineData(Id, 2.0, false)]                                     // genau zwei Tage: bleibt
    [InlineData("0C0C0C0C-1111-2222-3333-44444444444A", 3.0, true)]  // Großbuchstaben wie unter Windows möglich
    [InlineData("{" + Id + "}", 3.0, false)]
    [InlineData("0c0c0c0c111122223333444444444444", 3.0, false)]     // ohne Bindestriche
    [InlineData(" " + Id, 3.0, false)]
    [InlineData("nicht-loeschen", 10.0, false)]
    [InlineData(null, 10.0, false)]
    [InlineData("", 10.0, false)]
    [InlineData(Id, -1.0, false)]                                    // Zukunft (Uhr verstellt): bleibt
    public void Nur_GUID_Ordner_älter_als_zwei_Tage_sind_abgelaufen(string? folderName, double ageDays, bool expected)
    {
        Assert.Equal(expected, SessionFolders.IsExpired(folderName, Now.AddDays(-ageDays), Now));
    }

    [Fact]   // die neuen Dateien gehen beim Aufräumen weg, die Sitzungsdateien bleiben
    public void Routine_und_Zustand_werden_aufgeräumt()
    {
        var plan = SessionFolders.PlanCleanup(Guid.NewGuid().ToString("D"), Now.AddDays(-3), Now,
            ["hooks.json", "statusline.json", "mcp.json", "routine.json", "handover-state.json"], false);
        Assert.Equal(["routine.json", "handover-state.json"], plan.DeleteEntries);
    }

    [Fact]
    public void PlanCleanup_Faelle()
    {
        var old = Now.AddDays(-3);
        string[] full = ["hooks.json", "x.tmp", "alt"];

        // Kein GUID-Name bzw. jünger als 2 Tage: nichts, auch nicht mit Einträgen.
        Assert.Equal(new SessionFolderCleanup(false, [], false, false), Normalize(SessionFolders.PlanCleanup("nicht-loeschen", old, Now, full, false)));
        Assert.Equal(new SessionFolderCleanup(false, [], false, false), Normalize(SessionFolders.PlanCleanup(Id, Now.AddDays(-1), Now, full, false)));
        Assert.Equal(new SessionFolderCleanup(false, [], false, false), Normalize(SessionFolders.PlanCleanup(null, old, Now, [], false)));

        // Abgelaufen mit Sitzungsdatei: alles außer hooks.json löschen, die Datei prüfen, der Ordner bleibt.
        var withSettings = SessionFolders.PlanCleanup(Id, old, Now, full, false);
        Assert.True(withSettings.Expired);
        Assert.Equal(["x.tmp", "alt"], withSettings.DeleteEntries);
        Assert.True(withSettings.CheckSettings);
        Assert.False(withSettings.DeleteFolder);

        // Groß-/Kleinschreibung wie unter Windows: HOOKS.JSON ist die Sitzungsdatei.
        var upper = SessionFolders.PlanCleanup(Id, old, Now, ["HOOKS.JSON", "hooks.json.4711.tmp"], false);
        Assert.Equal(["hooks.json.4711.tmp"], upper.DeleteEntries);
        Assert.True(upper.CheckSettings);
        Assert.False(upper.DeleteFolder);

        // Abgelaufen ohne Einträge bzw. nur mit Resten: Reste löschen, dann den leeren Ordner.
        Assert.Equal(new SessionFolderCleanup(true, [], false, true), Normalize(SessionFolders.PlanCleanup(Id, old, Now, [], false)));
        var onlyTemp = SessionFolders.PlanCleanup(Id, old, Now, ["x.tmp"], false);
        Assert.True(onlyTemp.Expired);
        Assert.Equal(["x.tmp"], onlyTemp.DeleteEntries);
        Assert.False(onlyTemp.CheckSettings);
        Assert.True(onlyTemp.DeleteFolder);
    }

    [Theory]
    [InlineData("hooks.json.")]
    [InlineData("hooks.json ")]
    [InlineData("hooks.json. .")]
    [InlineData("HOOKS.JSON.")]
    [InlineData("Hooks.Json  ")]
    public void PlanCleanup_löscht_nie_eine_Schreibweise_von_hooks_json(string variant)
    {
        var plan = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, [variant, "x.tmp"], false);
        Assert.True(plan.Expired);
        Assert.Equal(["x.tmp"], plan.DeleteEntries);
        Assert.False(plan.CheckSettings);
        Assert.False(plan.DeleteFolder);   // der Ordner ist nicht leer, der Eintrag bleibt
    }

    [Theory]   // statusline.json bleibt wie hooks.json
    [InlineData("statusline.json")]
    [InlineData("STATUSLINE.JSON")]
    [InlineData("statusline.json.")]
    [InlineData("statusline.json ")]
    public void PlanCleanup_behaelt_statusline_json(string name)
    {
        Assert.Equal(StatusLineFileName, SessionFolders.StatusLineFileName);
        var withSettings = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, ["hooks.json", name, "x.tmp"], false);
        Assert.True(withSettings.Expired);
        Assert.Equal(["x.tmp"], withSettings.DeleteEntries);
        Assert.True(withSettings.CheckSettings);
        Assert.False(withSettings.DeleteFolder);

        // Auch ohne Sitzungsdatei: Die Datei bleibt, der Ordner ist dann nicht leer.
        var alone = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, [name, "y.tmp"], false);
        Assert.Equal(["y.tmp"], alone.DeleteEntries);
        Assert.False(alone.CheckSettings);
        Assert.False(alone.DeleteFolder);
    }

    private const string StatusLineFileName = "statusline.json";

    [Theory]   // mcp.json bleibt wie statusline.json – Hintergrund-Sitzungen lesen sie beim Neustart
    [InlineData("mcp.json")]
    [InlineData("MCP.JSON")]
    [InlineData("mcp.json.")]
    [InlineData("mcp.json ")]
    [InlineData("Mcp.Json. .")]
    public void mcp_json_wird_beim_Aufraeumen_nie_geloescht(string name)
    {
        Assert.Equal("mcp.json", SessionFolders.McpConfigFileName);
        var withSettings = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, ["hooks.json", "statusline.json", name, "x.tmp"], false);
        Assert.True(withSettings.Expired);
        Assert.Equal(["x.tmp"], withSettings.DeleteEntries);
        Assert.True(withSettings.CheckSettings);
        Assert.False(withSettings.DeleteFolder);

        // Auch ohne Sitzungsdatei: Die Datei bleibt, der Ordner ist dann nicht leer.
        var alone = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, [name, "mcp.json.4711.tmp"], false);
        Assert.Equal(["mcp.json.4711.tmp"], alone.DeleteEntries);
        Assert.False(alone.CheckSettings);
        Assert.False(alone.DeleteFolder);
    }

    [Fact]   // ‹Sitzungsordner›\mcp.json neben hooks.json (Global Constraints „Orte“)
    public void McpConfigPath_liegt_neben_der_Sitzungsdatei()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        Assert.Equal(@"C:\L\ClaudeCockpit\sessions\0f8fad5b-d9cb-469f-a165-70867728950e\mcp.json",
            SessionFolders.McpConfigPath(@"C:\L", id));
        Assert.Equal(Path.GetDirectoryName(SessionFolders.SettingsPath(@"C:\L", id)), Path.GetDirectoryName(SessionFolders.McpConfigPath(@"C:\L", id)));
    }

    [Fact]
    public void StatusLinePath_liegt_neben_der_Sitzungsdatei()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        Assert.Equal(@"C:\L\ClaudeCockpit\sessions\0f8fad5b-d9cb-469f-a165-70867728950e\statusline.json",
            SessionFolders.StatusLinePath(@"C:\L", id));
        Assert.Equal(Path.GetDirectoryName(SessionFolders.SettingsPath(@"C:\L", id)), Path.GetDirectoryName(SessionFolders.StatusLinePath(@"C:\L", id)));
    }

    [Fact]
    public void PlanCleanup_Verweis_Ordner_tut_nichts()
    {
        var plan = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, ["hooks.json", "x.tmp"], folderIsLink: true);
        Assert.Equal(new SessionFolderCleanup(false, [], false, false), Normalize(plan));
        var empty = SessionFolders.PlanCleanup(Id, Now.AddDays(-3), Now, [], folderIsLink: true);
        Assert.Equal(new SessionFolderCleanup(false, [], false, false), Normalize(empty));
    }

    /// <summary>Records vergleichen Listen nach Referenz; für Equal eine gemeinsame leere Liste einsetzen.</summary>
    private static SessionFolderCleanup Normalize(SessionFolderCleanup c) =>
        c.DeleteEntries.Count == 0 ? c with { DeleteEntries = Empty } : c;

    private static readonly IReadOnlyList<string> Empty = [];
}

public sealed class HookSetupTests
{
    private const string Wd = @"C:\x";
    private const string SessionFile = @"D:\s\hooks.json";
    private static readonly string[] Args = ["--continue", "--model", "opus"];

    private static SettingsFileRead NeverRead(string path) => throw new InvalidOperationException("darf nicht lesen: " + path);
    private static SettingsPlan PlanWithHooks() => SettingsMerge.Plan(Args, T.CockpitSettings(), Wd, NeverRead);

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]    // Server läuft, aber kein Plan: wie gescheitert
    public void Server_gescheitert_startet_Claude_unverändert_ohne_Hooks(bool serverStarted, bool withPlan)
    {
        var r = HookSetup.Decide(Args, serverStarted, withPlan ? PlanWithHooks() : null, SessionFile);

        Assert.Equal(Args, r.ClaudeArgs);
        Assert.False(r.HooksActive);
        Assert.Equal([HostTexts.HookServerFailed], r.Warnings);
    }

    [Fact]
    public void Nicht_zusammenführbare_Einstellungen_starten_Claude_unverändert_mit_dem_Hinweis_des_Plans()
    {
        string[] args = ["--continue", "--settings"];
        var plan = SettingsMerge.Plan(args, T.CockpitSettings(), Wd, NeverRead);
        Assert.Null(plan.SettingsJson);

        var r = HookSetup.Decide(args, serverStarted: true, plan, writtenSettingsPath: null);

        Assert.Equal(args, r.ClaudeArgs);
        Assert.False(r.HooksActive);
        Assert.Equal([plan.Warning!], r.Warnings);
    }

    [Fact]
    public void Nicht_geschriebene_Sitzungsdatei_startet_Claude_unverändert_mit_Hinweis()
    {
        var r = HookSetup.Decide(Args, serverStarted: true, PlanWithHooks(), writtenSettingsPath: null);

        Assert.Equal(Args, r.ClaudeArgs);
        Assert.False(r.HooksActive);
        Assert.Equal([HostTexts.SessionFileFailed], r.Warnings);
    }

    [Fact]
    public void Geschriebene_Sitzungsdatei_kommt_als_settings_vor_die_Nutzer_Argumente()
    {
        var plan = PlanWithHooks();

        var r = HookSetup.Decide(Args, serverStarted: true, plan, SessionFile);

        Assert.Equal(["--settings", SessionFile, .. Args], r.ClaudeArgs);
        Assert.Equal(plan.ArgsWith(SessionFile), r.ClaudeArgs);
        Assert.True(r.HooksActive);
        Assert.Empty(r.Warnings);
        Assert.False(r.McpAttached);
    }

    private const string McpFile = @"D:\s\mcp.json";

    [Fact]   // --mcp-config nur zusammen mit der Sitzungsdatei des Cockpits
    public void HookSetup_meldet_McpAttached()
    {
        var plan = PlanWithHooks();

        var attached = HookSetup.Decide(Args, serverStarted: true, plan, SessionFile, McpFile);
        Assert.True(attached.McpAttached);
        Assert.True(attached.HooksActive);
        Assert.Empty(attached.Warnings);
        Assert.Equal(["--mcp-config", McpFile, "--settings", SessionFile, .. Args], attached.ClaudeArgs);
        Assert.Equal(plan.ArgsWith(SessionFile, McpFile), attached.ClaudeArgs);

        // Ohne geschriebene mcp.json: wie bisher, nicht angehängt.
        foreach (var none in new[] { null, "" })
        {
            var r = HookSetup.Decide(Args, serverStarted: true, plan, SessionFile, none);
            Assert.False(r.McpAttached);
            Assert.True(r.HooksActive);
            Assert.Equal(plan.ArgsWith(SessionFile), r.ClaudeArgs);
        }

        // Jeder Fehlerweg ohne Sitzungsdatei: Argumente unverändert, kein --mcp-config, nicht angehängt.
        string[] noValue = ["--continue", "--settings"];
        var unmergeable = SettingsMerge.Plan(noValue, T.CockpitSettings(), Wd, NeverRead);
        var failures = new[]
        {
            (Args, HookSetup.Decide(Args, serverStarted: false, plan, SessionFile, McpFile)),
            (Args, HookSetup.Decide(Args, serverStarted: true, null, SessionFile, McpFile)),
            (Args, HookSetup.Decide(Args, serverStarted: true, plan, null, McpFile)),
            (noValue, HookSetup.Decide(noValue, serverStarted: true, unmergeable, SessionFile, McpFile)),
        };
        foreach (var (args, r) in failures)
        {
            Assert.False(r.McpAttached);
            Assert.False(r.HooksActive);
            Assert.Equal(args, r.ClaudeArgs);
            Assert.DoesNotContain("--mcp-config", r.ClaudeArgs);
        }
    }
}

public sealed class HookTokenTests
{
    [Fact]
    public void Token_ist_32_Byte_hex()
    {
        var a = HookToken.Create();
        var b = HookToken.Create();

        Assert.Equal(64, a.Length);
        Assert.Matches(@"^[0-9a-f]{64}\z", a);
        Assert.NotEqual(a, b);
    }
}
