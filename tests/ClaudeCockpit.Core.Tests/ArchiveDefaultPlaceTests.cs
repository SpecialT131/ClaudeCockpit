// ArchiveDefaultPlaceTests.cs – Standardort des Archivs und ob er automatisch eingerichtet werden darf
// Zweck: ArchiveDefaultPlace.Folder (ohne Prüf-Option %LOCALAPPDATA%\ClaudeCockpit\archiv, sonst der Ordner von
//        --cockpit-archive-default) und ArchiveDefaultPlace.AutoAllowed.
//        Estimate, Room (Grenze: nach der Schätzung ≥ 10 GiB frei;
//        NeededBytes = Schätzung + 10 GiB), ProjectsBytes und DriveOf.
// Stand: 2026-12-04
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Launch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveDefaultPlaceTests
{
    private static string InTemp(params string[] parts) => Path.Combine([Path.GetTempPath(), .. parts]);

    private static readonly string Std = InTemp("Cockpit Prüfung", "std");

    private static LaunchOptions Parse(params string[] args) => LaunchOptions.Parse(args, @"C:\w");

    [Fact]
    public void Folder_ohne_Pruefoption()
    {
        Assert.Equal(@"C:\U\AppData\Local\ClaudeCockpit\archiv", ArchiveDefaultPlace.Folder(@"C:\U\AppData\Local", null));
        Assert.Equal(ArchiveSchedule.SuggestedFolder(@"C:\U\AppData\Local"), ArchiveDefaultPlace.Folder(@"C:\U\AppData\Local", null));
    }

    [Fact]
    public void Folder_mit_Pruefoption()
    {
        Assert.Equal(Std, ArchiveDefaultPlace.Folder(@"C:\U\AppData\Local", Std));
        Assert.Equal(Std, ArchiveDefaultPlace.Folder(@"C:\U\AppData\Local", Parse("--cockpit-archive-default", Std).ArchiveDefault));
        Assert.Equal(@"C:\U\AppData\Local\ClaudeCockpit\archiv", ArchiveDefaultPlace.Folder(@"C:\U\AppData\Local", Parse().ArchiveDefault));
    }

    [Theory]
    [InlineData("ungültig", false)]   // LaunchOptions null: ungültige Cockpit-Option
    [InlineData("ohne", true)]
    [InlineData("cockpits", false)]
    [InlineData("standard", true)]
    [InlineData("beide", true)]
    public void AutoAllowed(string form, bool expected)
    {
        var cockpits = InTemp("Cockpit Prüfung", "cockpits");
        LaunchOptions? options = form switch
        {
            "ungültig" => null,
            "ohne" => Parse("--continue"),
            "cockpits" => Parse("--cockpit-cockpits-dir", cockpits),
            "standard" => Parse("--cockpit-archive-default", Std),
            "beide" => Parse("--cockpit-cockpits-dir", cockpits, "--cockpit-archive-default", Std),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };
        Assert.Equal(expected, ArchiveDefaultPlace.AutoAllowed(options));
    }

    [Fact]   // Prüflauf mit echter config.json (Archiv an, ohne Quelle) – nie eine Kopie am echten Standardort
    public void AutoAllowed_mit_Pruefoption_ohne_Standardort_false()
    {
        var dir = InTemp("Cockpit Prüfung", "x");
        var probe = InTemp("Cockpit Prüfung", "probe", "claude-task-probe.exe");
        string[][] withTestOption =
        [
            ["--cockpit-archive-source", dir], ["--cockpit-recent-folders", dir], ["--cockpit-artifact-view-data", dir],
            ["--cockpit-tasks-data", dir], ["--cockpit-tasks-data", dir, "--cockpit-task-claude", probe], ["--cockpit-artifact-catalog", dir],
            ["--cockpit-cockpits-dir", dir], ["--cockpit-agents-probe", probe], ["--cockpit-stats-data", dir], ["--cockpit-guide-data", dir],
            ["--cockpit-start", "--cockpit-stats-data", dir], ["--cockpit-cwd", @"C:\p", "--cockpit-archive-source", dir, "--continue"],
        ];
        foreach (var args in withTestOption)
        {
            var options = Parse(args);
            Assert.True(options.HasTestOptions, string.Join(" ", args));
            Assert.False(ArchiveDefaultPlace.AutoAllowed(options), string.Join(" ", args));
        }
        // Ohne Prüf-Option: Zentrale, Ordner, Rahmen und Merker ändern nichts.
        foreach (var args in new string[][] { [], ["--cockpit-start"], ["--cockpit-cwd", @"C:\p", "--cockpit-frame=0,0,10,10", "--cockpit-from-start"] })
            Assert.True(ArchiveDefaultPlace.AutoAllowed(Parse(args)), string.Join(" ", args));
        // Mit eigenem Standardort und freiem Platz: erlaubt (dort, nie am echten Ort).
        Assert.True(ArchiveDefaultPlace.AutoAllowed(Parse("--cockpit-stats-data", dir, "--cockpit-archive-default", Std,
                                                          "--cockpit-archive-default-free", "5")));
    }

    // ── Schätzung, Platz, Größe von projects, Laufwerk ─────────────────────────────

    private const long GiB = 1L << 30;

    [Fact]
    public void Estimate_rundet_auf()
    {
        Assert.Equal(1.7, ArchiveDefaultPlace.EstimateFactor);
        Assert.Equal(0, ArchiveDefaultPlace.Estimate(0));
        Assert.Equal(17, ArchiveDefaultPlace.Estimate(10));
        Assert.Equal(2, ArchiveDefaultPlace.Estimate(1));                                  // 1,7 → 2
        Assert.Equal((long)Math.Ceiling(1.7 * GiB), ArchiveDefaultPlace.Estimate(GiB));
        Assert.Equal(0, ArchiveDefaultPlace.Estimate(-5));
    }

    [Theory]
    [InlineData("genug")]          // free = Schätzung + 10 GiB: reicht genau
    [InlineData("eins weniger")]   // ein Byte zu wenig
    [InlineData("nichts frei")]
    public void Room_Grenze(string form)
    {
        var estimate = ArchiveDefaultPlace.Estimate(GiB);
        var free = form switch
        {
            "genug" => estimate + ArchiveSpace.LowBytes,
            "eins weniger" => estimate + ArchiveSpace.LowBytes - 1,
            "nichts frei" => 0L,
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };

        var room = ArchiveDefaultPlace.Room(GiB, free, "C:");

        if (form == "genug") Assert.Null(room);
        else Assert.Equal(new ArchiveRoom("C:", free, estimate), room);
    }

    [Fact]
    public void Room_NeededBytes_ist_Schaetzung_plus_10_GiB()
    {
        Assert.Equal(17 * GiB, new ArchiveRoom("C:", 0, 7 * GiB).NeededBytes);
        var room = ArchiveDefaultPlace.Room(4 * GiB, 5 * GiB, "D:");
        Assert.NotNull(room);
        Assert.Equal(ArchiveDefaultPlace.Estimate(4 * GiB) + ArchiveSpace.LowBytes, room.NeededBytes);
        Assert.Equal(("D:", 5 * GiB), (room.Drive, room.FreeBytes));
    }

    [Fact]
    public void ProjectsBytes_summiert_rekursiv()
    {
        using var tmp = new TempDir();
        void Put(string rel, int bytes)
        {
            var path = tmp.Combine("projects", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[bytes]);
        }
        Put(@"C--Projekt-a\s1.jsonl", 10);
        Put(@"C--Projekt-a\s1\subagents\agent-x.jsonl", 20);
        Put(@"C--Projekt-b\s2.jsonl", 30);

        Assert.Equal(60, ArchiveDefaultPlace.ProjectsBytes(tmp.Combine("projects"), CancellationToken.None));
    }

    [Fact]
    public void ProjectsBytes_fehlender_Ordner_0()
    {
        using var tmp = new TempDir();
        Assert.Equal(0, ArchiveDefaultPlace.ProjectsBytes(tmp.Combine("fehlt"), CancellationToken.None));
        Assert.Equal(0, ArchiveDefaultPlace.ProjectsBytes(tmp.Root, CancellationToken.None));   // leer
    }

    [Fact]
    public void ProjectsBytes_null_0() => Assert.Equal(0, ArchiveDefaultPlace.ProjectsBytes(null, CancellationToken.None));

    [Fact]
    public void ProjectsBytes_abgebrochen_wirft()
    {
        using var tmp = new TempDir();
        File.WriteAllBytes(tmp.Combine("s.jsonl"), new byte[5]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveDefaultPlace.ProjectsBytes(tmp.Root, cts.Token));
    }

    [Fact]
    public void DriveOf()
    {
        Assert.Equal("C:", ArchiveDefaultPlace.DriveOf(@"C:\a\b"));
        Assert.Equal("C:", ArchiveDefaultPlace.DriveOf(@"C:\"));
        Assert.Equal("F:", ArchiveDefaultPlace.DriveOf(@"F:\Archiv"));
        Assert.Equal("relativ", ArchiveDefaultPlace.DriveOf("relativ"));   // ohne Wurzel: der Ordner selbst
    }
}
