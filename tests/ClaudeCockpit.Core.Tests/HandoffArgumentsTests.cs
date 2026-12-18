// HandoffArgumentsTests.cs – Tests der Argumente für die Übergabe an einen neuen Cockpit-Prozess
// Stand: 2026-12-17
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class HandoffArgumentsTests
{
    private const string SystemDir = @"C:\WINDOWS\system32";
    private const string Source = @"C:\Users\u\AppData\Local\Temp\Cockpit Prüfung\quelle";
    private const string Recent = @"C:\Users\u\AppData\Local\Temp\Cockpit Prüfung\recent-folders.json";
    private static readonly string ViewData = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "anzeige-claude");
    // ebenso nur echt unter dem Temp-Ordner.
    private static readonly string TasksData = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "aufgaben");
    private static readonly string TaskClaude = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "probe", "claude-task-probe.exe");

    /// <summary>Optionen eines Starts der Zentrale.</summary>
    private static readonly LaunchOptions CentralOptions = new(SystemDir, []) { Central = true };

    [Fact]
    public void Uebergabe_fortsetzen()
        => Assert.Equal(["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start"], HandoffArguments.Build(@"C:\p", true, CentralOptions));

    [Fact]
    public void Uebergabe_neu_ohne_continue()
        => Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt"], HandoffArguments.Build(@"D:\Mein Projekt", false, CentralOptions));

    [Fact]
    public void Uebergabe_reicht_Pruef_Optionen_weiter()
    {
        var current = CentralOptions with { ArchiveSource = Source, RecentFoldersFile = Recent };
        Assert.Equal(
            ["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start", "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent],
            HandoffArguments.Build(@"C:\p", true, current));
        Assert.Equal(
            ["--cockpit-cwd", @"C:\p", "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent],
            HandoffArguments.Build(@"C:\p", false, current));
    }

    [Fact]
    public void Uebergabe_reicht_den_Datenordner_der_Anzeige_weiter()
    {
        var current = CentralOptions with { ArchiveSource = Source, RecentFoldersFile = Recent, ArtifactViewData = ViewData };
        Assert.Equal(
            ["--cockpit-cwd", @"C:\p", "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent, "--cockpit-artifact-view-data", ViewData],
            HandoffArguments.Build(@"C:\p", false, current));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-artifact-view-data", ViewData],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { ArtifactViewData = ViewData }));
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, current), SystemDir);
        Assert.Equal(ViewData, parsed.ArtifactViewData);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);   // nie an Claude
    }

    [Fact]
    public void Pruef_Optionen_der_Aufgaben_werden_weitergereicht()
    {
        var current = CentralOptions with { TasksData = TasksData, TaskClaude = TaskClaude };
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-tasks-data", TasksData, "--cockpit-task-claude", TaskClaude],
            HandoffArguments.Build(@"C:\p", false, current));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-tasks-data", TasksData],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { TasksData = TasksData }));
        // Alle Prüf-Optionen zusammen, in fester Reihenfolge.
        var all = current with { ArchiveSource = Source, RecentFoldersFile = Recent, ArtifactViewData = ViewData };
        Assert.Equal(
            ["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start", "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent,
             "--cockpit-artifact-view-data", ViewData, "--cockpit-tasks-data", TasksData, "--cockpit-task-claude", TaskClaude],
            HandoffArguments.Build(@"C:\p", true, all));
        // Der neue Prozess liest dieselben Werte, nichts davon geht an Claude.
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, all), SystemDir);
        Assert.Equal(TasksData, parsed.TasksData);
        Assert.Equal(TaskClaude, parsed.TaskClaude);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);
    }

    [Fact]
    public void Reicht_artifact_catalog_weiter()
    {
        var catalog = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "artifact-catalog");
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-artifact-catalog", catalog],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { ArtifactCatalog = catalog }));
        // Mit allen übrigen Prüf-Optionen am Ende, in fester Reihenfolge.
        var all = CentralOptions with
        {
            ArchiveSource = Source, RecentFoldersFile = Recent, ArtifactViewData = ViewData, TasksData = TasksData, TaskClaude = TaskClaude,
            ArtifactCatalog = catalog,
        };
        Assert.Equal(
            ["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start", "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent,
             "--cockpit-artifact-view-data", ViewData, "--cockpit-tasks-data", TasksData, "--cockpit-task-claude", TaskClaude,
             "--cockpit-artifact-catalog", catalog],
            HandoffArguments.Build(@"C:\p", true, all));
        // Der neue Prozess liest denselben Ordner; nichts davon geht an Claude.
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, all), SystemDir);
        Assert.Equal(catalog, parsed.ArtifactCatalog);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);
        // Ohne Option nichts.
        Assert.DoesNotContain("--cockpit-artifact-catalog", HandoffArguments.Build(@"C:\p", false, CentralOptions));
    }


    private static readonly string Cockpits = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "cockpits");
    private static readonly string AgentsProbe = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "probe", "claude-task-probe.exe");
    private static readonly string Catalog = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "artifact-catalog");

    /// <summary>Alle Prüf-Optionen gesetzt, dazu eigene Claude-Argumente und ein eigener Ordner des laufenden Cockpits.</summary>
    private static readonly LaunchOptions AllTestOptions = new(@"E:\alt", ["--model", "opus", "--continue"])
    {
        CwdGiven = true, FromStart = true,
        ArchiveSource = Source, RecentFoldersFile = Recent, ArtifactViewData = ViewData, TasksData = TasksData, TaskClaude = TaskClaude,
        ArtifactCatalog = Catalog, CockpitsDir = Cockpits, AgentsProbe = AgentsProbe,
    };

    /// <summary>Die Prüf-Optionen von <see cref="AllTestOptions"/> in der festen Reihenfolge der Übergabe.</summary>
    private static readonly string[] AllTestArgs =
    [
        "--cockpit-archive-source", Source, "--cockpit-recent-folders", Recent, "--cockpit-artifact-view-data", ViewData,
        "--cockpit-tasks-data", TasksData, "--cockpit-task-claude", TaskClaude, "--cockpit-artifact-catalog", Catalog,
        "--cockpit-cockpits-dir", Cockpits, "--cockpit-agents-probe", AgentsProbe,
    ];

    [Fact]   // die letzte Prüf-Option der Übergabe, nach allen anderen
    public void Reicht_language_als_letzte_Pruef_Option_weiter()
    {
        var withLanguage = AllTestOptions with { Language = ClaudeCockpit.Core.Texts.UiLanguage.En };
        Assert.Equal(["--cockpit-start", .. AllTestArgs, "--cockpit-language", "en"], HandoffArguments.BuildCentral(withLanguage, pickFolder: false));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-language", "en"],
            HandoffArguments.Build(@"C:\p", false, new LaunchOptions(@"E:\alt", []) { Language = ClaudeCockpit.Core.Texts.UiLanguage.En }));
        Assert.Equal(ClaudeCockpit.Core.Texts.UiLanguage.En,
            LaunchOptions.Parse(HandoffArguments.BuildCentral(withLanguage, false), SystemDir).Language);
        Assert.DoesNotContain("--cockpit-language", HandoffArguments.BuildCentral(AllTestOptions, false));
    }

    [Fact]   // sonst fragte ein neues Cockpit der Prüfung GitHub oder läse den echten Ordner
    public void Reicht_update_optionen_in_fester_Reihenfolge_weiter()
    {
        var data = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "upd");
        using var k = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var key = Convert.ToBase64String(k.ExportSubjectPublicKeyInfo());
        var withUpdate = AllTestOptions with { GuideData = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "g"), UpdateFeed = "http://127.0.0.1:5123/", UpdateData = data, UpdateKey = key,
            Language = ClaudeCockpit.Core.Texts.UiLanguage.En };
        var args = HandoffArguments.Build(@"C:\p", false, withUpdate);
        var tail = args.SkipWhile(a => a != "--cockpit-guide-data").ToArray();
        Assert.Equal(["--cockpit-guide-data", withUpdate.GuideData!, "--cockpit-update-feed", "http://127.0.0.1:5123/",
            "--cockpit-update-data", data, "--cockpit-update-key", key, "--cockpit-language", "en"], tail);
        var parsed = LaunchOptions.Parse(args, SystemDir);
        Assert.Equal(withUpdate.UpdateFeed, parsed.UpdateFeed);
        Assert.Equal(data, parsed.UpdateData);
        Assert.Equal(key, parsed.UpdateKey);
        Assert.DoesNotContain("--cockpit-update-feed", HandoffArguments.Build(@"C:\p", false, AllTestOptions));
    }

    [Fact]   // sonst schriebe ein neues Prüf-Cockpit in die echten Statusdateien bzw. riefe das echte claude agents auf
    public void Reicht_cockpits_dir_und_agents_probe_weiter()
    {
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-cockpits-dir", Cockpits],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { CockpitsDir = Cockpits }));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-agents-probe", AgentsProbe],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { AgentsProbe = AgentsProbe }));
        // Mit allen übrigen Prüf-Optionen am Ende, in fester Reihenfolge; die Claude-Argumente des alten Starts nie.
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start", .. AllTestArgs],
            HandoffArguments.Build(@"C:\p", true, AllTestOptions));
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, AllTestOptions), SystemDir);
        Assert.Equal(Cockpits, parsed.CockpitsDir);
        Assert.Equal(AgentsProbe, parsed.AgentsProbe);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);
        // Ohne Optionen nichts.
        var none = HandoffArguments.Build(@"C:\p", false, CentralOptions);
        Assert.DoesNotContain("--cockpit-cockpits-dir", none);
        Assert.DoesNotContain("--cockpit-agents-probe", none);
    }

    [Fact]   // sonst zählte ein von der Zentrale gestartetes Prüf-Cockpit bzw. eine neue Zentrale in die echte stats.db
    public void Handoff_reicht_stats_data_weiter()
    {
        var stats = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "stats");
        var withStats = AllTestOptions with { StatsData = stats };
        // hinter allen übrigen Prüf-Optionen, nie ohne Wert
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-stats-data", stats],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { StatsData = stats }));
        Assert.Equal(["--cockpit-start", .. AllTestArgs, "--cockpit-stats-data", stats], HandoffArguments.BuildCentral(withStats, pickFolder: false));
        Assert.Equal(stats, LaunchOptions.Parse(HandoffArguments.BuildCentral(withStats, false), SystemDir).StatsData);
        Assert.Equal(stats, LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, withStats), SystemDir).StatsData);
        Assert.DoesNotContain("--cockpit-stats-data", HandoffArguments.Build(@"C:\p", false, AllTestOptions));
        Assert.DoesNotContain("--cockpit-stats-data", HandoffArguments.BuildCentral(CentralOptions, false));
    }

    [Fact]
    public void Handoff_reicht_guide_data_weiter()
    {
        var guide = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "guide");
        var withGuide = AllTestOptions with { GuideData = guide };
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-guide-data", guide],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { GuideData = guide }));
        Assert.Equal(["--cockpit-start", .. AllTestArgs, "--cockpit-guide-data", guide], HandoffArguments.BuildCentral(withGuide, pickFolder: false));
        Assert.Equal(guide, LaunchOptions.Parse(HandoffArguments.BuildCentral(withGuide, false), SystemDir).GuideData);
        Assert.Equal(guide, LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, withGuide), SystemDir).GuideData);
        Assert.Equal(guide, LaunchOptions.Parse(HandoffArguments.BuildAttach(withGuide, @"D:\Mein Projekt", "a1b2c3d4"), SystemDir).GuideData);
        Assert.DoesNotContain("--cockpit-guide-data", HandoffArguments.Build(@"C:\p", false, AllTestOptions));
        Assert.DoesNotContain("--cockpit-guide-data", HandoffArguments.BuildCentral(CentralOptions, false));
    }

    [Fact]   // „Zentrale“ startet eine Zentrale mit den Prüf-Optionen des Cockpits
    public void Zentrale_mit_allen_Pruef_Optionen()
    {
        Assert.Equal(["--cockpit-start"], HandoffArguments.BuildCentral(CentralOptions, pickFolder: false));
        Assert.Equal(["--cockpit-start", "--cockpit-pick-folder"], HandoffArguments.BuildCentral(CentralOptions, pickFolder: true));
        // Nie Ordner, Claude-Argumente oder der Merker des alten Starts, aber jede Prüf-Option.
        Assert.Equal(["--cockpit-start", .. AllTestArgs], HandoffArguments.BuildCentral(AllTestOptions, pickFolder: false));
        Assert.Equal(["--cockpit-start", "--cockpit-pick-folder", .. AllTestArgs], HandoffArguments.BuildCentral(AllTestOptions, pickFolder: true));

        // Der neue Prozess ist eine Zentrale mit denselben Prüf-Optionen (auch aus System32 gestartet).
        foreach (var pick in new[] { false, true })
        {
            var parsed = LaunchOptions.Parse(HandoffArguments.BuildCentral(AllTestOptions, pick), SystemDir);
            Assert.Equal(StartMode.Central, StartModeRules.Decide(parsed, @"C:\Programme\Claude Cockpit", SystemDir));
            Assert.Equal(pick, parsed.PickFolder);
            Assert.Empty(parsed.ClaudeArgs);
            Assert.False(parsed.CwdGiven);
            Assert.False(parsed.FromStart);
            Assert.Equal(Source, parsed.ArchiveSource);
            Assert.Equal(Recent, parsed.RecentFoldersFile);
            Assert.Equal(ViewData, parsed.ArtifactViewData);
            Assert.Equal(TasksData, parsed.TasksData);
            Assert.Equal(TaskClaude, parsed.TaskClaude);
            Assert.Equal(Catalog, parsed.ArtifactCatalog);
            Assert.Equal(Cockpits, parsed.CockpitsDir);
            Assert.Equal(AgentsProbe, parsed.AgentsProbe);
        }
        Assert.Throws<ArgumentNullException>(() => HandoffArguments.BuildCentral(null!, false));
    }

    [Fact]   // „⇢ Anhängen“ an eine laufende Hintergrund-Sitzung
    public void Anhaengen_endet_auf_attach_mit_Kurzkennung()
    {
        Assert.Equal(["--cockpit-cwd", @"C:\p", "attach", "a1b2c3d4"], HandoffArguments.BuildAttach(CentralOptions, @"C:\p", "a1b2c3d4"));
        // Die Prüf-Optionen stehen davor, die Claude-Argumente des alten Starts nie.
        var all = HandoffArguments.BuildAttach(AllTestOptions, @"D:\Mein Projekt", "a1b2c3d4");
        Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt", .. AllTestArgs, "attach", "a1b2c3d4"], all);
        Assert.Equal(["attach", "a1b2c3d4"], all.TakeLast(2));
        var parsed = LaunchOptions.Parse(all, SystemDir);
        Assert.Equal(["attach", "a1b2c3d4"], parsed.ClaudeArgs);
        Assert.Equal(@"D:\Mein Projekt", parsed.WorkingDirectory);
        Assert.False(parsed.FromStart);
        Assert.Equal(StartMode.Session, StartModeRules.Decide(parsed, @"C:\Programme\Claude Cockpit", SystemDir));
        Assert.Equal(Cockpits, parsed.CockpitsDir);
        Assert.Equal(AgentsProbe, parsed.AgentsProbe);

        // Nur eine Kurzkennung nach HookOrigin.IsValidJobId: nie eine Option, nie ein Shell-Zeichen.
        foreach (var bad in new[] { "x;rm", "", " ", "-a1b2", "--settings", "a b", "a1b2c3d4\n", "a/b", "ä1", new string('a', 65) })
            Assert.Throws<ArgumentException>(() => HandoffArguments.BuildAttach(CentralOptions, @"C:\p", bad));
        Assert.Throws<ArgumentException>(() => HandoffArguments.BuildAttach(CentralOptions, @"C:\p", null!));
        // Der Ordner wie bei Build nur vollständig.
        Assert.Throws<ArgumentException>(() => HandoffArguments.BuildAttach(CentralOptions, "projekt", "a1b2c3d4"));
        Assert.Throws<ArgumentException>(() => HandoffArguments.BuildAttach(CentralOptions, "C:", "a1b2c3d4"));
        Assert.Throws<ArgumentNullException>(() => HandoffArguments.BuildAttach(null!, @"C:\p", "a1b2c3d4"));
        // Erlaubte Formen der Kurzkennung (Regel ^[0-9A-Za-z][0-9A-Za-z_-]{0,63}).
        Assert.Equal(["attach", "A_b-9"], HandoffArguments.BuildAttach(CentralOptions, @"C:\p", "A_b-9").TakeLast(2));
    }

    [Fact]   // das angehängte Cockpit kennt die Kurzkennung aus seinen Claude-Argumenten
    public void Angehaengtes_Cockpit_erkennt_seine_Kurzkennung()
    {
        // Hin und zurück: was BuildAttach baut, liest das neue Cockpit nach LaunchOptions.Parse als Ziel wieder.
        var parsed = LaunchOptions.Parse(HandoffArguments.BuildAttach(AllTestOptions, @"D:\Mein Projekt", "a1b2c3d4"), SystemDir);
        Assert.Equal("a1b2c3d4", HandoffArguments.AttachTarget(parsed.ClaudeArgs));
        Assert.Equal("A_b-9", HandoffArguments.AttachTarget(["attach", "A_b-9"]));
        Assert.Equal("a1b2c3d4", HandoffArguments.AttachTarget(["attach", "a1b2c3d4", "--verbose"]));   // weitere Argumente danach

        // Kein Anhängen: ohne Kurzkennung, ungültige Kurzkennung, anderer Unterbefehl, „attach“ nicht vorn, andere Schreibung.
        foreach (var args in new string[][]
                 {
                     [], ["attach"], ["attach", ""], ["attach", "-rf"], ["attach", "--settings"], ["attach", "a b"],
                     ["attach", "a1b2c3d4\n"], ["--continue"], ["--resume", "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e"],
                     ["--model", "opus", "attach", "a1b2c3d4"], ["Attach", "a1b2c3d4"], ["attach ", "a1b2c3d4"],
                 })
            Assert.Null(HandoffArguments.AttachTarget(args));
        Assert.Null(HandoffArguments.AttachTarget(null));
        // Fortsetzen und Neu von der Startseite bzw. Zentrale sind nie angehängt.
        Assert.Null(HandoffArguments.AttachTarget(LaunchOptions.Parse(HandoffArguments.Build(@"C:\p", true, CentralOptions), SystemDir).ClaudeArgs));
        Assert.Null(HandoffArguments.AttachTarget(LaunchOptions.Parse(HandoffArguments.Build(@"C:\p", false, CentralOptions), SystemDir).ClaudeArgs));
    }

    [Fact]
    public void Uebergabe_ohne_Startseiten_Optionen()
    {
        // Startseite mit Ordnerdialog und ein Sitzungsfenster nach dem Ende (eigene Claude-Argumente, eigener Ordner):
        // Weder --cockpit-start/--cockpit-pick-folder noch die Argumente des alten Starts gehen mit.
        var pick = new LaunchOptions(SystemDir, []) { Central = true, PickFolder = true };
        var session = new LaunchOptions(@"E:\alt", ["--model", "opus", "--continue"]) { CwdGiven = true };
        Assert.Equal(["--cockpit-cwd", @"C:\p"], HandoffArguments.Build(@"C:\p", false, pick));
        Assert.Equal(["--cockpit-cwd", @"C:\p"], HandoffArguments.Build(@"C:\p", false, session));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start"], HandoffArguments.Build(@"C:\p", true, session));
    }

    [Fact]
    public void Laufwerkswurzel_bleibt_ein_Argument()
    {
        Assert.Equal(["x.exe", "--cockpit-cwd", @"C:\"],
            WindowsCommandLine.Split(WindowsCommandLine.Build("x.exe", HandoffArguments.Build(@"C:\", false, CentralOptions))));
        // Mit Leerzeichen und Schlusstrenner: Das abschließende \ vor dem " bleibt (verdoppelt beim Setzen).
        var current = CentralOptions with { RecentFoldersFile = Recent };
        Assert.Equal(["x.exe", "--cockpit-cwd", @"D:\Mein Projekt\", "--continue", "--cockpit-from-start", "--cockpit-recent-folders", Recent],
            WindowsCommandLine.Split(WindowsCommandLine.Build("x.exe", HandoffArguments.Build(@"D:\Mein Projekt\", true, current))));
    }

    [Fact]
    public void Neuer_Prozess_liest_dieselben_Optionen()
    {
        var current = CentralOptions with { ArchiveSource = Source, RecentFoldersFile = Recent };
        foreach (var folder in new[] { @"C:\", @"D:\Mein Projekt", @"\\server\freigabe\projekt" })
        {
            var parsed = LaunchOptions.Parse(HandoffArguments.Build(folder, true, current), SystemDir);
            Assert.Equal(folder, parsed.WorkingDirectory);
            Assert.Equal(["--continue"], parsed.ClaudeArgs);
            Assert.True(parsed.FromStart);
            Assert.True(parsed.CwdGiven);
            Assert.False(parsed.Central);
            Assert.False(parsed.PickFolder);
            Assert.Equal(Source, parsed.ArchiveSource);
            Assert.Equal(Recent, parsed.RecentFoldersFile);
            Assert.Equal(StartMode.Session, StartModeRules.Decide(parsed, @"C:\Programme\Claude Cockpit", SystemDir));
        }
    }

    [Fact]
    public void Ordner_muss_ein_vollstaendiger_Pfad_sein()
    {
        Assert.Throws<ArgumentException>(() => HandoffArguments.Build("projekt", false, CentralOptions));
        Assert.Throws<ArgumentException>(() => HandoffArguments.Build("C:", false, CentralOptions));
        Assert.Throws<ArgumentException>(() => HandoffArguments.Build("", false, CentralOptions));
    }

    [Fact]
    public void Zielordner_nur_vollstaendig_und_vorhanden()
    {
        static bool Exists(string p) => p is @"C:\q" or @"D:\Mein Projekt" or @"C:\";
        Assert.Equal(@"C:\q", HandoffArguments.TargetFolder(@"C:\p\..\q", Exists));      // normalisiert
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.TargetFolder(@"D:\Mein Projekt", Exists));
        Assert.Equal(@"C:\", HandoffArguments.TargetFolder(@"C:\", Exists));
        Assert.Null(HandoffArguments.TargetFolder(@"C:\fehlt", Exists));
        Assert.Null(HandoffArguments.TargetFolder("q", Exists));                         // relativ: nie gegen den eigenen Ordner
        Assert.Null(HandoffArguments.TargetFolder("C:", Exists));                        // laufwerksrelativ
        Assert.Null(HandoffArguments.TargetFolder("", Exists));
        Assert.Null(HandoffArguments.TargetFolder(null, Exists));
    }

    [Fact]   // „Im Gespräch fortsetzen“ eines Laufs mit --resume ‹session_id›
    public void Resume_statt_Continue()
    {
        const string session = "0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e";
        // Das Fenster „Aufgaben“ gehört einem laufenden Cockpit mit eigenen Claude-Argumenten: die gehen nie mit.
        var current = new LaunchOptions(@"C:\w", ["--continue", "--model", "opus"]) { TasksData = TasksData, ArchiveSource = Source };
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--resume", session, "--cockpit-archive-source", Source, "--cockpit-tasks-data", TasksData],
            HandoffArguments.Build(@"C:\p", false, current, session));
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", false, current, session), SystemDir);
        Assert.Equal(["--resume", session], parsed.ClaudeArgs);
        Assert.Equal(@"D:\Mein Projekt", parsed.WorkingDirectory);
        Assert.False(parsed.FromStart);   // kein Merker der Startseite: der Hinweis „Kein Gespräch“ gilt nur für --continue
        Assert.Equal(TasksData, parsed.TasksData);

        // Nur die Form einer Sitzungskennung (GUID) – sie kommt aus Claudes Ausgabe und geht an Claude.
        Assert.True(HandoffArguments.IsSessionId(session));
        Assert.True(HandoffArguments.IsSessionId(session.ToUpperInvariant()));
        foreach (var bad in new[] { "", " ", "--settings", "0b1c2d3e", session + "\n", " " + session, "{" + session + "}",
                     session.Replace('-', '_'), "0b1c2d3e4f5a4b6c8d7e9f0a1b2c3d4e", "x y" })
        {
            Assert.False(HandoffArguments.IsSessionId(bad), bad);
            Assert.Throws<ArgumentException>(() => HandoffArguments.Build(@"C:\p", false, current, bad));
        }
        Assert.False(HandoffArguments.IsSessionId(null));
        // Fortsetzen (--continue) und eine Sitzung zugleich widersprechen sich.
        Assert.Throws<ArgumentException>(() => HandoffArguments.Build(@"C:\p", true, current, session));
        // Ohne Sitzung wie bisher.
        Assert.Equal(HandoffArguments.Build(@"C:\p", false, current), HandoffArguments.Build(@"C:\p", false, current, null));
        Assert.Equal(HandoffArguments.Build(@"C:\p", true, current), HandoffArguments.Build(@"C:\p", true, current, null));
    }

    [Fact]
    public void Gezogen_zaehlt_der_erste_Ordner()
    {
        static bool Exists(string p) => p is @"C:\ordner" or @"C:\zweiter";
        Assert.Equal(@"C:\ordner",
            HandoffArguments.FirstDroppedFolder([@"C:\datei.txt", "relativ", @"C:\ordner", @"C:\zweiter"], Exists));
        Assert.Null(HandoffArguments.FirstDroppedFolder([@"C:\datei.txt", @"C:\bild.png"], Exists));
        Assert.Null(HandoffArguments.FirstDroppedFolder([], Exists));
    }

    [Fact]
    public void Texte_der_Startseite_bei_der_Uebergabe()
    {
        Assert.Equal(@"Ordner nicht gefunden: D:\weg", HostTexts.StartFolderNotFound(@"D:\weg"));
        Assert.Equal("Bitte einen Ordner hierher ziehen.", HostTexts.StartDropNoFolder);
        Assert.Equal("Ordner wählen, in dem Claude arbeiten soll", HostTexts.StartPickTitle);
        Assert.Contains("Einzelheiten stehen im Protokoll", HostTexts.HandoffFailed, StringComparison.Ordinal);
    }

    // ---- Arbeitsverzeichnis des neuen Prozesses ----

    private const string Program = @"C:\Users\u\AppData\Local\Programs\Claude Cockpit";

    [Fact]
    public void Zentrale_startet_im_Programmordner()
    {
        // Nie das Verzeichnis des startenden Cockpits (sonst hielte die dauerhafte Zentrale dessen Projektordner offen und gäbe
        // ihn an jedes spätere Cockpit weiter), auch nicht mit Ordnerwahl und mit allen Prüf-Optionen.
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(HandoffArguments.BuildCentral(CentralOptions, pickFolder: false), Program));
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(HandoffArguments.BuildCentral(AllTestOptions, pickFolder: true), Program));
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(HandoffArguments.BuildCentral(AllTestOptions, pickFolder: false), Program));
    }

    [Fact]
    public void Cockpit_startet_in_seinem_Zielordner()
    {
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.ProcessDirectory(HandoffArguments.Build(@"D:\Mein Projekt", false, AllTestOptions), Program));
        Assert.Equal(@"C:\p", HandoffArguments.ProcessDirectory(HandoffArguments.Build(@"C:\p", true, CentralOptions), Program));
        Assert.Equal(@"C:\p", HandoffArguments.ProcessDirectory(
            HandoffArguments.Build(@"C:\p", false, CentralOptions, "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e"), Program));
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.ProcessDirectory(
            HandoffArguments.BuildAttach(AllTestOptions, @"D:\Mein Projekt", "a1b2c3d4"), Program));
        Assert.Equal(@"C:\", HandoffArguments.ProcessDirectory(HandoffArguments.Build(@"C:\", false, CentralOptions), Program));
    }

    [Fact]
    public void Anderes_startet_im_Programmordner()
    {
        Assert.Equal(Program, HandoffArguments.ProcessDirectory([], Program));
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--cockpit-cwd"], Program));               // ohne Wert
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--cockpit-cwd", "projekt"], Program));    // nicht vollständig
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--cockpit-cwd", "C:"], Program));
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--continue", "--cockpit-cwd", @"C:\p"], Program));   // nicht vorn
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--cockpit-archive-source", @"C:\quelle"], Program));   // anderer Wert
        Assert.Equal(Program, HandoffArguments.ProcessDirectory(["--Cockpit-Cwd", @"C:\p"], Program));   // Name genau (wie Parse)
        Assert.Throws<ArgumentNullException>(() => HandoffArguments.ProcessDirectory(null!, Program));
        Assert.Throws<ArgumentException>(() => HandoffArguments.ProcessDirectory([], ""));
        Assert.Throws<ArgumentException>(() => HandoffArguments.ProcessDirectory([], "relativ"));
    }

    // ---- --cockpit-frame=l,o,b,h direkt nach „--cockpit-cwd ‹ordner›“

    private static readonly PixelRect Frame = new(-1910, 8, -410, 1308);   // links, oben, Breite 1500, Höhe 1300

    [Fact]
    public void Build_mit_Frame_steht_nach_cockpit_cwd_und_ProcessDirectory_bleibt_Zielordner()
    {
        var args = HandoffArguments.Build(@"D:\Mein Projekt", true, AllTestOptions, frame: Frame);
        Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt", "--cockpit-frame=-1910,8,1500,1300", "--continue", "--cockpit-from-start", .. AllTestArgs], args);
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.ProcessDirectory(args, @"C:\Programm"));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-frame=0,0,10,20"],
            HandoffArguments.Build(@"C:\p", false, CentralOptions, frame: new PixelRect(0, 0, 10, 20)));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-frame=1,2,3,4", "--resume", "01234567-89ab-cdef-0123-456789abcdef"],
            HandoffArguments.Build(@"C:\p", false, CentralOptions, "01234567-89ab-cdef-0123-456789abcdef", new PixelRect(1, 2, 4, 6)));
        // Ohne Rahmen nichts; hin und zurück liest das neue Cockpit denselben Rahmen.
        Assert.DoesNotContain(HandoffArguments.Build(@"C:\p", false, CentralOptions), a => a.StartsWith("--cockpit-frame", StringComparison.Ordinal));
        Assert.Equal(Frame, LaunchOptions.Parse(args, SystemDir).Frame);
    }

    [Fact]
    public void BuildAttach_mit_Frame_attach_bleibt_zuletzt()
    {
        var args = HandoffArguments.BuildAttach(AllTestOptions, @"D:\Mein Projekt", "a1b2c3d4", Frame);
        Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt", "--cockpit-frame=-1910,8,1500,1300", .. AllTestArgs, "attach", "a1b2c3d4"], args);
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.ProcessDirectory(args, @"C:\Programm"));
        Assert.Equal(Frame, LaunchOptions.Parse(args, SystemDir).Frame);
        Assert.Equal("a1b2c3d4", HandoffArguments.AttachTarget(LaunchOptions.Parse(args, SystemDir).ClaudeArgs));
    }

    [Fact]   // eine Option des laufenden Cockpits wird nie weitergereicht: der Rahmen kommt nur über den Parameter
    public void Frame_des_laufenden_Cockpits_geht_nicht_mit()
    {
        var current = AllTestOptions with { Frame = Frame };
        Assert.DoesNotContain(HandoffArguments.Build(@"C:\p", false, current), a => a.StartsWith("--cockpit-frame", StringComparison.Ordinal));
        Assert.DoesNotContain(HandoffArguments.BuildCentral(current, false), a => a.StartsWith("--cockpit-frame", StringComparison.Ordinal));
    }

    // ---- sonst legte ein von der Zentrale gestartetes Prüf-Cockpit das echte Archiv an

    private static readonly string Stats = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "stats");
    private static readonly string ArchiveDefault = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "archiv-standard");

    /// <summary>Alle Prüf-Optionen samt Statistik, Standardort und freiem Platz.</summary>
    private static readonly LaunchOptions WithArchiveDefault =
        AllTestOptions with { StatsData = Stats, ArchiveDefault = ArchiveDefault, ArchiveDefaultFreeGb = 5 };

    /// <summary>Die letzten Prüf-Optionen von <see cref="WithArchiveDefault"/> in der festen Reihenfolge (nach AllTestArgs).</summary>
    private static readonly string[] ArchiveDefaultTail =
        ["--cockpit-stats-data", Stats, "--cockpit-archive-default", ArchiveDefault, "--cockpit-archive-default-free", "5"];

    [Fact]
    public void Build_reicht_ArchiveDefault_und_Free_weiter()
    {
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--continue", "--cockpit-from-start", .. AllTestArgs, .. ArchiveDefaultTail],
            HandoffArguments.Build(@"C:\p", true, WithArchiveDefault));
        Assert.Equal(["--cockpit-cwd", @"C:\p", "--cockpit-archive-default", ArchiveDefault],
            HandoffArguments.Build(@"C:\p", false, CentralOptions with { ArchiveDefault = ArchiveDefault }));
        // Der neue Prozess liest dieselben Werte; nichts davon geht an Claude.
        var parsed = LaunchOptions.Parse(HandoffArguments.Build(@"D:\Mein Projekt", true, WithArchiveDefault), SystemDir);
        Assert.Equal(ArchiveDefault, parsed.ArchiveDefault);
        Assert.Equal(5, parsed.ArchiveDefaultFreeGb);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);
        // Ohne Optionen keine der beiden.
        var none = HandoffArguments.Build(@"C:\p", false, AllTestOptions with { StatsData = Stats });
        Assert.DoesNotContain("--cockpit-archive-default", none);
        Assert.DoesNotContain("--cockpit-archive-default-free", none);
        // Der Wert ist unabhängig von der Kultur.
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal(["--cockpit-archive-default-free", "1000000"],
                HandoffArguments.Build(@"C:\p", false, CentralOptions with { ArchiveDefault = ArchiveDefault, ArchiveDefaultFreeGb = 1_000_000 }).TakeLast(2));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void BuildCentral_reicht_ArchiveDefault_und_Free_weiter()
    {
        Assert.Equal(["--cockpit-start", .. AllTestArgs, .. ArchiveDefaultTail], HandoffArguments.BuildCentral(WithArchiveDefault, pickFolder: false));
        var parsed = LaunchOptions.Parse(HandoffArguments.BuildCentral(WithArchiveDefault, true), SystemDir);
        Assert.Equal(ArchiveDefault, parsed.ArchiveDefault);
        Assert.Equal(5, parsed.ArchiveDefaultFreeGb);
        Assert.Empty(parsed.ClaudeArgs);
        var none = HandoffArguments.BuildCentral(CentralOptions, false);
        Assert.DoesNotContain("--cockpit-archive-default", none);
        Assert.DoesNotContain("--cockpit-archive-default-free", none);
    }

    [Fact]
    public void BuildAttach_reicht_ArchiveDefault_und_Free_weiter()
    {
        var all = HandoffArguments.BuildAttach(WithArchiveDefault, @"D:\Mein Projekt", "a1b2c3d4");
        Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt", .. AllTestArgs, .. ArchiveDefaultTail, "attach", "a1b2c3d4"], all);
        var parsed = LaunchOptions.Parse(all, SystemDir);
        Assert.Equal(ArchiveDefault, parsed.ArchiveDefault);
        Assert.Equal(5, parsed.ArchiveDefaultFreeGb);
        Assert.Equal(["attach", "a1b2c3d4"], parsed.ClaudeArgs);
        var none = HandoffArguments.BuildAttach(CentralOptions, @"C:\p", "a1b2c3d4");
        Assert.DoesNotContain("--cockpit-archive-default", none);
        Assert.DoesNotContain("--cockpit-archive-default-free", none);
    }


    // --cockpit-window, TestArguments, HasOwnClaudeArgs.
    private static readonly WindowPlacement WindowPlace = new(-1910, 8, 1500, 1300, false);

    [Fact]
    public void Build_mit_window()
    {
        var args = HandoffArguments.Build(@"D:\Mein Projekt", false, AllTestOptions, Guid0, window: WindowPlace);
        Assert.Equal(["--cockpit-cwd", @"D:\Mein Projekt", "--cockpit-window=-1910,8,1500,1300", "--resume", Guid0, .. AllTestArgs], args);
        Assert.Equal(WindowPlace, LaunchOptions.Parse(args, SystemDir).Window);
        Assert.Equal(@"D:\Mein Projekt", HandoffArguments.ProcessDirectory(args, SystemDir));
        Assert.Contains("--cockpit-window=1,2,3,4,max",
            HandoffArguments.Build(@"C:\p", false, CentralOptions, window: new WindowPlacement(1, 2, 3, 4, true)));
        // BuildAttach: attach bleibt zuletzt
        var attach = HandoffArguments.BuildAttach(AllTestOptions, @"D:\Mein Projekt", "a1b2c3d4", window: WindowPlace);
        Assert.Equal("--cockpit-window=-1910,8,1500,1300", attach[2]);
        Assert.Equal(["attach", "a1b2c3d4"], attach.TakeLast(2));
        // ohne window dieselben Argumente wie vorher
        Assert.Equal(["--cockpit-cwd", @"C:\p"], HandoffArguments.Build(@"C:\p", false, CentralOptions));
    }

    private const string Guid0 = "0b9a3c1e-5d2f-4a7b-9c10-1234567890ab";

    [Fact]
    public void Build_mit_frame_und_window_wirft()
    {
        Assert.Throws<ArgumentException>(() => HandoffArguments.Build(@"C:\p", false, CentralOptions, frame: Frame, window: WindowPlace));
        Assert.Throws<ArgumentException>(() => HandoffArguments.BuildAttach(CentralOptions, @"C:\p", "a1b2c3d4", Frame, WindowPlace));
    }

    [Fact]
    public void TestArguments_gleich_den_Pruefoptionen_aus_Build()
    {
        var test = HandoffArguments.TestArguments(AllTestOptions);
        Assert.Equal(AllTestArgs, test);
        Assert.Equal(test, HandoffArguments.Build(@"C:\p", false, AllTestOptions).Skip(2));
        Assert.Equal(["--cockpit-start", .. test], HandoffArguments.BuildCentral(AllTestOptions, false));
        Assert.Empty(HandoffArguments.TestArguments(CentralOptions));
        var withLanguage = AllTestOptions with { Language = ClaudeCockpit.Core.Texts.UiLanguage.En };
        Assert.Equal(["--cockpit-language", "en"], HandoffArguments.TestArguments(withLanguage).TakeLast(2));
    }

    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(false, new[] { "--resume", Guid0 })]
    [InlineData(false, new[] { "--continue" })]
    [InlineData(false, new[] { "attach", "x" })]
    [InlineData(true, new[] { "--model", "y" })]
    [InlineData(true, new[] { "--resume", Guid0, "--model", "y" })]
    [InlineData(true, new[] { "--resume", "keine-guid" })]
    [InlineData(true, new[] { "attach", "-x" })]
    [InlineData(true, new[] { "attach", "x", "mehr" })]
    public void HasOwnClaudeArgs_Tabelle(bool expected, string[] args)
        => Assert.Equal(expected, HandoffArguments.HasOwnClaudeArgs(args));
}
