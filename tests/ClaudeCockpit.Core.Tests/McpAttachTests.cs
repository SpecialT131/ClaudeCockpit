// McpAttachTests.cs – Entscheidung „Server cockpit-aufgaben an die Sitzung hängen?“ und die Protokollzeile (McpAttach)
// Stand: 2026-12-02
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpAttachTests
{
    private static readonly string[] NoArgs = [];

    [Fact]
    public void Schalter_aus()
    {
        Assert.Equal("Schalter aus", McpAttach.SwitchOff);
        Assert.Equal("Schalter aus", McpAttach.Check(enabled: false, hasTaskPaths: true, serverExeExists: true, NoArgs));
        Assert.Equal("Schalter aus", McpAttach.Check(false, true, true, ["--continue", "--model", "haiku"]));
    }

    public static TheoryData<string[]> StrictCases() => new()
    {
        new[] { "--strict-mcp-config" },
        new[] { "--continue", "--strict-mcp-config", "--mcp-config", "u.json" },
        new[] { "--strict-mcp-config=true" },
        new[] { "--strict-mcp-config=" },
        new[] { "--mcp-config", "u.json", "--strict-mcp-config", "--", "Auftrag" },
    };

    public static TheoryData<string[]> NotStrictCases() => new()
    {
        Array.Empty<string>(),
        new[] { "--", "--strict-mcp-config" },                  // nach „--“ ein Argument für Claude, keine Option
        new[] { "-p", "--", "--strict-mcp-config=true" },
        new[] { "--strict-mcp-configx" },                       // anderer Name
        new[] { "--strict-mcp-config-x" },
        new[] { "-strict-mcp-config" },
        new[] { "Erkläre --strict-mcp-config" },                // Auftrag, der den Schalter nur nennt
    };

    [Theory]
    [MemberData(nameof(StrictCases))]
    public void Strict_des_Nutzers(string[] args)
    {
        Assert.True(McpAttach.HasStrictMcpConfig(args));
        Assert.Equal("--strict-mcp-config des Nutzers", McpAttach.StrictMcpConfig);
        Assert.Equal("--strict-mcp-config des Nutzers", McpAttach.Check(true, true, true, args));
    }

    [Theory]
    [MemberData(nameof(NotStrictCases))]
    public void Strict_zaehlt_nur_als_Option_vor_dem_Doppelstrich(string[] args)
    {
        Assert.False(McpAttach.HasStrictMcpConfig(args));
        Assert.Null(McpAttach.Check(true, true, true, args));
    }

    [Fact]
    public void Keine_Orte()
    {
        Assert.Equal("keine Orte der Aufgaben", McpAttach.NoTaskPaths);
        Assert.Equal("keine Orte der Aufgaben", McpAttach.Check(true, hasTaskPaths: false, serverExeExists: true, NoArgs));
    }

    [Fact]
    public void Exe_fehlt()
    {
        Assert.Equal("cockpit-mcp.exe fehlt", McpAttach.ServerExeMissing);
        Assert.Equal("cockpit-mcp.exe fehlt", McpAttach.Check(true, true, serverExeExists: false, NoArgs));
        Assert.Contains(McpConfigFile.ServerExeName, McpAttach.ServerExeMissing, StringComparison.Ordinal);
    }

    [Fact]
    public void Alles_da_haengt_an()
    {
        Assert.Null(McpAttach.Check(true, true, true, NoArgs));
        // Ein eigenes --mcp-config des Nutzers hindert nicht (X1: beide Server laden).
        Assert.Null(McpAttach.Check(true, true, true, ["--continue", "--mcp-config", "u.json", "--settings", "s.json", "Auftrag"]));
    }

    [Fact]   // Reihenfolge des Plans – Schalter, Strict, Orte, Exe
    public void Mehrere_Gruende_zugleich_in_der_Reihenfolge_des_Plans()
    {
        string[] strict = ["--strict-mcp-config"];
        Assert.Equal(McpAttach.SwitchOff, McpAttach.Check(false, false, false, strict));
        Assert.Equal(McpAttach.StrictMcpConfig, McpAttach.Check(true, false, false, strict));
        Assert.Equal(McpAttach.NoTaskPaths, McpAttach.Check(true, false, false, NoArgs));
        Assert.Equal(McpAttach.ServerExeMissing, McpAttach.Check(true, true, false, NoArgs));
    }

    [Fact]
    public void Protokollzeilen()
    {
        Assert.Equal("Aufgaben für Claude: Server angehängt.", McpAttach.LogLine(attached: true, reason: null));
        Assert.Equal("Aufgaben für Claude: nicht angehängt (Schalter aus).", McpAttach.LogLine(false, McpAttach.SwitchOff));
        Assert.Equal("Aufgaben für Claude: nicht angehängt (--strict-mcp-config des Nutzers).",
                     McpAttach.LogLine(false, McpAttach.StrictMcpConfig));
        Assert.Equal("Aufgaben für Claude: nicht angehängt (keine Orte der Aufgaben).", McpAttach.LogLine(false, McpAttach.NoTaskPaths));
        Assert.Equal("Aufgaben für Claude: nicht angehängt (cockpit-mcp.exe fehlt).", McpAttach.LogLine(false, McpAttach.ServerExeMissing));

        // Check sagte ja, die Sitzungsdatei des Cockpits fehlt aber.
        Assert.Equal("ohne Sitzungsdatei des Cockpits", McpAttach.NoSessionFile);
        Assert.Equal("Aufgaben für Claude: nicht angehängt (ohne Sitzungsdatei des Cockpits).", McpAttach.LogLine(false, McpAttach.NoSessionFile));

        // mcp.json ließ sich nicht schreiben – nur der Typ des Fehlers, nie ein Pfad.
        Assert.Equal("mcp.json nicht geschrieben (IOException)", McpAttach.NotWritten("IOException"));
        Assert.Equal("Aufgaben für Claude: nicht angehängt (mcp.json nicht geschrieben (UnauthorizedAccessException)).",
                     McpAttach.LogLine(false, McpAttach.NotWritten(nameof(UnauthorizedAccessException))));
    }

    // ---- zweiter Server cockpit-statistik mit eigenem Schalter und Grund

    [Fact]
    public void Statistik_Schalter_Standard_aus()
    {
        Assert.False(ClaudeCockpit.Core.Config.CockpitConfig.Default.StatsMcp);
    }

    [Fact]
    public void Statistik_je_Grund()
    {
        Assert.Equal("kein Ort der Statistik", McpAttach.NoStatsPath);
        Assert.Equal("Schalter aus", McpAttach.CheckStats(enabled: false, hasStatsPath: true, serverExeExists: true, NoArgs));
        Assert.Equal("--strict-mcp-config des Nutzers", McpAttach.CheckStats(true, true, true, ["--continue", "--strict-mcp-config"]));
        Assert.Equal("kein Ort der Statistik", McpAttach.CheckStats(true, hasStatsPath: false, serverExeExists: true, NoArgs));
        Assert.Equal("cockpit-mcp.exe fehlt", McpAttach.CheckStats(true, true, serverExeExists: false, NoArgs));
        Assert.Null(McpAttach.CheckStats(true, true, true, NoArgs));
        // Ein eigenes --mcp-config des Nutzers hindert nicht; --strict-mcp-config nach „--“ ist Text für Claude.
        Assert.Null(McpAttach.CheckStats(true, true, true, ["--mcp-config", "u.json", "--", "--strict-mcp-config"]));
    }

    [Theory]
    [MemberData(nameof(StrictCases))]
    public void Statistik_Strict_des_Nutzers(string[] args) =>
        Assert.Equal(McpAttach.StrictMcpConfig, McpAttach.CheckStats(true, true, true, args));

    [Fact]   // Schalter, Strict, Ort, Exe
    public void Statistik_Gruende_in_fester_Reihenfolge()
    {
        string[] strict = ["--strict-mcp-config"];
        Assert.Equal(McpAttach.SwitchOff, McpAttach.CheckStats(false, false, false, strict));
        Assert.Equal(McpAttach.StrictMcpConfig, McpAttach.CheckStats(true, false, false, strict));
        Assert.Equal(McpAttach.NoStatsPath, McpAttach.CheckStats(true, false, false, NoArgs));
        Assert.Equal(McpAttach.ServerExeMissing, McpAttach.CheckStats(true, true, false, NoArgs));
    }

    [Fact]   // Ort bekannt = StatsPaths.Default(localAppData) bzw. der Prüf-Ordner als Pfad; Datei und Ordner müssen nicht da sein
    public void Ort_der_Statistik()
    {
        const string local = @"C:\Users\Max\AppData\Local";
        const string missing = @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\gibt-es-nicht-7f3c\stats";
        Assert.False(Directory.Exists(missing));
        Assert.True(McpAttach.HasStatsPath(statsData: null, localAppData: local));
        Assert.True(McpAttach.HasStatsPath(missing, local));
        Assert.True(McpAttach.HasStatsPath(missing, ""));                 // mit Prüf-Ordner zählt LOCALAPPDATA nicht
        Assert.False(McpAttach.HasStatsPath(null, ""));                   // ohne LOCALAPPDATA kein Standardort
        Assert.False(McpAttach.HasStatsPath(null, null));
        Assert.False(McpAttach.HasStatsPath(null, @"AppData\Local"));     // relativ: lägen Dateien im Arbeitsordner
        Assert.False(McpAttach.HasStatsPath("stats", local));             // ein relativer Prüf-Ordner fällt nie auf den Standard zurück
    }

    [Fact]
    public void Protokollzeilen_der_Statistik()
    {
        Assert.Equal("Statistik für Claude: Server angehängt.", McpAttach.LogLineStats(attached: true, reason: null));
        Assert.Equal("Statistik für Claude: nicht angehängt (Schalter aus).", McpAttach.LogLineStats(false, McpAttach.SwitchOff));
        Assert.Equal("Statistik für Claude: nicht angehängt (--strict-mcp-config des Nutzers).",
                     McpAttach.LogLineStats(false, McpAttach.StrictMcpConfig));
        Assert.Equal("Statistik für Claude: nicht angehängt (kein Ort der Statistik).", McpAttach.LogLineStats(false, McpAttach.NoStatsPath));
        Assert.Equal("Statistik für Claude: nicht angehängt (cockpit-mcp.exe fehlt).", McpAttach.LogLineStats(false, McpAttach.ServerExeMissing));
        Assert.Equal("Statistik für Claude: nicht angehängt (ohne Sitzungsdatei des Cockpits).",
                     McpAttach.LogLineStats(false, McpAttach.NoSessionFile));
        Assert.Equal("Statistik für Claude: nicht angehängt (mcp.json nicht geschrieben (IOException)).",
                     McpAttach.LogLineStats(false, McpAttach.NotWritten("IOException")));
        Assert.ThrowsAny<ArgumentException>(() => McpAttach.LogLineStats(false, null));
        Assert.Throws<ArgumentException>(() => McpAttach.LogLineStats(false, ""));
        Assert.Throws<ArgumentException>(() => McpAttach.LogLineStats(true, McpAttach.SwitchOff));
    }

    [Fact]
    public void Nur_Statistik_an_jede_Zeile_aus_dem_eigenen_Grund()
    {
        // tasks.mcp aus, stats.mcp an, mcp.json geschrieben und an Claude (HookSetupResult.McpAttached true).
        var tasks = McpAttach.Outcome(McpAttach.SwitchOff, mcpAttached: true, writeFailure: null);
        var stats = McpAttach.Outcome(checkReason: null, mcpAttached: true, writeFailure: null);

        Assert.False(tasks.Attached);
        Assert.True(stats.Attached);
        Assert.Equal("Aufgaben für Claude: nicht angehängt (Schalter aus).", McpAttach.LogLine(tasks.Attached, tasks.Reason));
        Assert.Equal("Statistik für Claude: Server angehängt.", McpAttach.LogLineStats(stats.Attached, stats.Reason));
        Assert.False(tasks.Warning);
        Assert.False(stats.Warning);

        // Umgekehrt: nur Aufgaben an.
        var onlyTasks = McpAttach.Outcome(null, true, null);
        var statsOff = McpAttach.Outcome(McpAttach.SwitchOff, true, null);
        Assert.Equal("Aufgaben für Claude: Server angehängt.", McpAttach.LogLine(onlyTasks.Attached, onlyTasks.Reason));
        Assert.Equal("Statistik für Claude: nicht angehängt (Schalter aus).", McpAttach.LogLineStats(statsOff.Attached, statsOff.Reason));
    }

    [Fact]
    public void Beide_an_Schreibfehler_oder_ohne_Sitzungsdatei_trifft_beide()
    {
        var failure = McpAttach.NotWritten("IOException");
        var tasks = McpAttach.Outcome(null, mcpAttached: false, failure);
        var stats = McpAttach.Outcome(null, mcpAttached: false, failure);
        Assert.Equal("Aufgaben für Claude: nicht angehängt (mcp.json nicht geschrieben (IOException)).", McpAttach.LogLine(tasks.Attached, tasks.Reason));
        Assert.Equal("Statistik für Claude: nicht angehängt (mcp.json nicht geschrieben (IOException)).", McpAttach.LogLineStats(stats.Attached, stats.Reason));
        Assert.True(tasks.Warning);
        Assert.True(stats.Warning);

        // Ein Server mit eigenem Grund nennt diesen, auch wenn das Schreiben scheiterte, und ist keine Warnung.
        var off = McpAttach.Outcome(McpAttach.SwitchOff, false, failure);
        Assert.Equal(McpAttach.SwitchOff, off.Reason);
        Assert.False(off.Warning);

        var noFile = McpAttach.Outcome(null, false, null);
        Assert.Equal(McpAttach.NoSessionFile, noFile.Reason);
        Assert.False(noFile.Warning);
    }

    [Fact]
    public void Nur_Aufgaben_Zeile_wie_bisher()
    {
        string?[] reasons = [null, McpAttach.SwitchOff, McpAttach.StrictMcpConfig, McpAttach.NoTaskPaths, McpAttach.ServerExeMissing];
        string?[] failures = [null, McpAttach.NotWritten("IOException")];
        foreach (var reason in reasons)
        foreach (var attached in (bool[])[true, false])
        foreach (var failure in failures)
        {
            if (attached && (reason is not null || failure is not null)) continue;   // nur Aufgaben: angehängt nur ohne Grund und Fehler
            // Bisher:
            var before = McpAttach.LogLine(attached, attached ? null : reason ?? failure ?? McpAttach.NoSessionFile);
            var beforeWarn = !attached && reason is null && failure is not null;

            var now = McpAttach.Outcome(reason, attached, failure);
            Assert.Equal(before, McpAttach.LogLine(now.Attached, now.Reason));
            Assert.Equal(beforeWarn, now.Warning);
        }
    }

    [Fact]
    public void Zeile_vor_dem_Neustart()
    {
        // Mit dem Aufgaben-Server wörtlich wie bisher.
        Assert.Equal("Aufgaben für Claude: mcp.json vor dem Neustart nicht geschrieben (IOException).",
                     McpAttach.NotWrittenBeforeRestart(tasksAttached: true, "IOException"));
        Assert.Equal("Statistik für Claude: mcp.json vor dem Neustart nicht geschrieben (IOException).",
                     McpAttach.NotWrittenBeforeRestart(tasksAttached: false, "IOException"));
        Assert.Throws<ArgumentException>(() => McpAttach.NotWrittenBeforeRestart(true, ""));
    }

    [Fact]
    public void Falsche_Aufrufe_werfen()
    {
        Assert.Throws<ArgumentNullException>(() => McpAttach.CheckStats(true, true, true, null!));
        Assert.Throws<ArgumentNullException>(() => McpAttach.Check(true, true, true, null!));
        Assert.Throws<ArgumentNullException>(() => McpAttach.HasStrictMcpConfig(null!));
        Assert.ThrowsAny<ArgumentException>(() => McpAttach.LogLine(false, null));       // nicht angehängt ohne Grund
        Assert.Throws<ArgumentException>(() => McpAttach.LogLine(false, ""));
        Assert.Throws<ArgumentException>(() => McpAttach.LogLine(true, McpAttach.SwitchOff));   // angehängt mit Grund
        Assert.Throws<ArgumentException>(() => McpAttach.NotWritten(""));
    }
}
