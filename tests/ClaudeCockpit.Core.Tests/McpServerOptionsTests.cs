// McpServerOptionsTests.cs – Argumente von cockpit-mcp.exe: --folder und --tasks-data (McpServerOptions)
// Stand: 2026-12-05
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpServerOptionsTests
{
    // Temp-Ordner mit Roaming und Lokal darunter: so prüft jeder Fall die Regel, um die es geht.
    private const string Temp = @"C:\T";
    private const string AppData = @"C:\T\Roaming";
    private const string LocalAppData = @"C:\T\Local";
    private const string Folder = @"C:\Projekte\Beispiel";

    private static McpServerOptions Parse(params string[] args) => McpServerOptions.Parse(args, Temp, AppData, LocalAppData);

    private static McpOptionsException Rejected(params string[] args) =>
        Assert.Throws<McpOptionsException>(() => Parse(args));

    [Fact]
    public void Folder_ist_Pflicht()
    {
        var ok = Parse("--folder", Folder);
        Assert.Equal(Folder, ok.Folder);
        Assert.Null(ok.TasksData);

        Rejected();
        Rejected("--tasks-data", @"C:\T\Daten");
        Rejected("--folder");                                    // ohne Wert
        Rejected("--folder", "");
        Rejected("--folder", "   ");
        Rejected("--folder", "Beispiel");                        // relativ
        Rejected("--folder", @"C:Beispiel");                     // relativ zum Laufwerk
        Rejected("--folder", @"\Projekte\Beispiel");             // ohne Laufwerk
        Rejected("--folder", Folder, "--folder", @"C:\Anders");  // doppelt
        Rejected("--folder", Folder, "--folder", Folder);

        // Der Wert bleibt, wie das Cockpit ihn schreibt (der Ordner neuer Aufgaben); ob es ihn gibt, prüft create_task.
        Assert.Equal(@"C:\Projekte\Beispiel\", Parse("--folder", @"C:\Projekte\Beispiel\").Folder);
        Assert.Equal(@"\\server\freigabe\Projekt", Parse("--folder", @"\\server\freigabe\Projekt").Folder);
    }

    [Fact]
    public void TasksData_nur_absolut_und_unter_Temp()
    {
        var ok = Parse("--folder", Folder, "--tasks-data", @"C:\T\Prüfung\daten");
        Assert.Equal(@"C:\T\Prüfung\daten", ok.TasksData);
        Assert.Equal(@"C:\T\b", Parse("--folder", Folder, "--tasks-data", @"C:\T\a\..\b").TasksData);   // normalisiert
        Assert.Equal(@"C:\T\b\", Parse("--folder", Folder, "--tasks-data", @"C:\T\b\").TasksData);
        Assert.Equal(@"C:\T\Local\ClaudeCockpitX\y",
                     Parse("--folder", Folder, "--tasks-data", @"C:\T\Local\ClaudeCockpitX\y").TasksData);  // nur gleicher Anfang

        Rejected("--folder", Folder, "--tasks-data");                              // ohne Wert
        Rejected("--folder", Folder, "--tasks-data", "");
        Rejected("--folder", Folder, "--tasks-data", @"Prüfung\daten");            // relativ
        Rejected("--folder", Folder, "--tasks-data", @"C:Prüfung");                // relativ zum Laufwerk
        Rejected("--folder", Folder, "--tasks-data", @"C:\T");                     // der Temp-Ordner selbst
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\");
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\a\..");                // wird zum Temp-Ordner
        Rejected("--folder", Folder, "--tasks-data", @"C:\");                      // Vorfahr
        Rejected("--folder", Folder, "--tasks-data", @"C:\Anders\daten");          // nicht unter Temp
        Rejected("--folder", Folder, "--tasks-data", @"C:\Temporary\daten");       // nur gleicher Anfang wie Temp
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Roaming\ClaudeCockpit\x");
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Local\ClaudeCockpit\x");
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Local\ClaudeCockpit");
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Roaming\claudecockpit\X");     // Groß-/Kleinschreibung egal
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Local\ClaudeCockpit\logs\..\x");
        Rejected("--folder", Folder, "--tasks-data", @"C:\T\Prüfung", "--tasks-data", @"C:\T\Prüfung");   // doppelt
    }

    [Fact]
    public void Unbekanntes_Argument_abgelehnt()
    {
        Rejected("--folder", Folder, "--Folder", Folder);
        Rejected("--folder", Folder, "--cockpit-tasks-data", @"C:\T\daten");
        Rejected("--folder", Folder, "--aot-probe");
        Rejected("--folder", Folder, "-p");
        Rejected("--folder", Folder, "frei");
        Rejected("frei", "--folder", Folder);
        Rejected("--folder", Folder, "--tasks-data=" + @"C:\T\daten");
        Rejected("--folder=" + Folder);
    }

    [Fact]
    public void Meldungen_nennen_keine_Werte()
    {
        var secret = @"C:\Geheim\Ordner äöü";
        foreach (var args in new[]
                 {
                     new[] { "--folder", Folder, "--tasks-data", secret },
                     new[] { "--folder", Folder, secret },
                     new[] { "--folder", "Geheim äöü" },
                 })
        {
            var e = Assert.Throws<McpOptionsException>(() => Parse(args));
            Assert.False(string.IsNullOrWhiteSpace(e.Message));
            Assert.DoesNotContain("Geheim", e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Pfade_mit_Leerzeichen_und_Umlauten()
    {
        const string folder = @"C:\Projekte\Mein Ordner äöü ß";
        const string data = @"C:\T\Cockpit Prüfung\Daten ä ö";
        var o = Parse("--tasks-data", data, "--folder", folder);   // Reihenfolge egal

        Assert.Equal(folder, o.Folder);
        Assert.Equal(data, o.TasksData);
        Assert.Equal(AutoTaskPaths.ForTesting(data), o.Paths(AppData, LocalAppData));
        Assert.Equal(@"C:\T\Cockpit Prüfung\Daten ä ö\tasks.json", o.Paths(AppData, LocalAppData).TasksFile);
        Assert.Equal(@"C:\T\Cockpit Prüfung\Daten ä ö\logs", o.LogFolder(LocalAppData));

        var standard = Parse("--folder", folder);
        Assert.Equal(AutoTaskPaths.Default(AppData, LocalAppData), standard.Paths(AppData, LocalAppData));
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\logs", standard.LogFolder(LocalAppData));
    }

    [Fact]
    public void Ohne_Benutzerordner_nur_mit_Pruef_Datenordner()
    {
        // Leere Werte von Environment.GetFolderPath: tasks.json und Protokoll lägen sonst relativ zum Arbeitsordner.
        Assert.Throws<McpOptionsException>(() => McpServerOptions.Parse(["--folder", Folder], Temp, "", LocalAppData));
        Assert.Throws<McpOptionsException>(() => McpServerOptions.Parse(["--folder", Folder], Temp, AppData, ""));
        Assert.Throws<McpOptionsException>(() => McpServerOptions.Parse(["--folder", Folder], Temp, "Roaming", LocalAppData));
        var data = McpServerOptions.Parse(["--folder", Folder, "--tasks-data", @"C:\T\daten"], Temp, "", "");
        Assert.Equal(@"C:\T\daten", data.TasksData);
        Assert.Null(McpServerOptions.ErrorLogFolder([], ""));
    }

    [Fact]
    public void Fehler_ins_Standardprotokoll_nur_ohne_tasks_data()
    {
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\logs", McpServerOptions.ErrorLogFolder([], LocalAppData));
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\logs", McpServerOptions.ErrorLogFolder(["--folder", "relativ"], LocalAppData));
        Assert.Null(McpServerOptions.ErrorLogFolder(["--folder", Folder, "--tasks-data", "relativ"], LocalAppData));
        Assert.Null(McpServerOptions.ErrorLogFolder(["--tasks-data"], LocalAppData));
        Assert.Null(McpServerOptions.ErrorLogFolder(["--folder", "relativ", "--tasks-data", @"C:\T\gut"], LocalAppData));
    }

    // ---- Zweiter Server „statistik“ ----

    private const string Mutex = @"Local\ClaudeCockpit.Central.0123456789abcdef";

    [Fact]
    public void Aufgaben_Server_bleibt_wie_bisher()
    {
        var o = Parse("--folder", Folder);
        Assert.Null(o.Server);
        Assert.Null(o.StatsData);
        Assert.Null(o.CentralMutex);
        var e = Rejected("--folder", Folder, "--unbekannt");
        Assert.Equal("Unbekanntes Argument an Stelle 3 (erlaubt: „--folder“, „--tasks-data“, „--language“).", e.Message);
    }

    [Fact]
    public void Statistik_Server_mit_Standardorten()
    {
        var o = Parse("--server", "statistik", "--folder", Folder);
        Assert.Equal("statistik", o.Server);
        Assert.Equal(McpServerOptions.StatsServerName, o.Server);
        Assert.Null(o.StatsData);
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\stats\stats.db", o.StatsDatabase(LocalAppData));
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\logs", o.LogFolder(LocalAppData));
        Assert.Equal("--server", McpServerOptions.ServerOption);
        Assert.Equal("--stats-data", McpServerOptions.StatsDataOption);
        Assert.Equal("--central-mutex", McpServerOptions.CentralMutexOption);
    }

    [Fact]
    public void Statistik_Server_mit_Pruef_Datenordner()
    {
        var o = Parse("--folder", Folder, "--server", "statistik", "--stats-data", @"C:\T\Prüfung\Daten ä", "--central-mutex", Mutex);
        Assert.Equal(@"C:\T\Prüfung\Daten ä", o.StatsData);
        Assert.Equal(Mutex, o.CentralMutex);
        Assert.Equal(@"C:\T\Prüfung\Daten ä\stats.db", o.StatsDatabase(LocalAppData));
        Assert.Equal(@"C:\T\Prüfung\Daten ä\logs", o.LogFolder(LocalAppData));
        Assert.Equal(@"C:\T\b", Parse("--folder", Folder, "--server", "statistik", "--stats-data", @"C:\T\a\..\b").StatsData);
    }

    [Fact]
    public void Statistik_Regeln_werden_abgelehnt()
    {
        string[] s = ["--folder", Folder, "--server", "statistik"];
        Rejected([.. s, "--server", "statistik"]);                               // mehrfach
        Rejected("--folder", Folder, "--server");                                // Wert fehlt
        Rejected("--folder", Folder, "--server", "aufgaben");                    // unbekannter Server
        Rejected("--folder", Folder, "--server", "Statistik");                   // ordinal
        Rejected([.. s, "--stats-data"]);                                        // Wert fehlt
        Rejected([.. s, "--stats-data", @"C:\T\a", "--stats-data", @"C:\T\b"]);  // mehrfach
        Rejected([.. s, "--stats-data", @"C:\Woanders\x"]);                      // außerhalb Temp
        Rejected([.. s, "--stats-data", "relativ"]);
        Rejected([.. s, "--stats-data", @"C:\T"]);                               // der Temp-Ordner selbst
        Rejected([.. s, "--stats-data", @"C:\T\Local\ClaudeCockpit\stats"]);     // Ordner des Cockpits
        Rejected([.. s, "--stats-data", @"C:\T\Roaming\ClaudeCockpit"]);
        Rejected([.. s, "--tasks-data", @"C:\T\a"]);                             // nie mit --tasks-data
        Rejected([.. s, "--stats-data", @"C:\T\a", "--tasks-data", @"C:\T\a"]);
        Rejected("--folder", Folder, "--stats-data", @"C:\T\a");                 // ohne --server statistik
        Rejected("--folder", Folder, "--central-mutex", Mutex);
        Rejected([.. s, "--central-mutex", Mutex]);                              // ohne --stats-data
        Rejected([.. s, "--stats-data", @"C:\T\a", "--central-mutex"]);          // Wert fehlt
        Rejected([.. s, "--stats-data", @"C:\T\a", "--central-mutex", @"Local\Anderer.Name"]);
        Rejected([.. s, "--stats-data", @"C:\T\a", "--central-mutex", Mutex, "--central-mutex", Mutex]);
        Rejected([.. s, "frei"]);
    }

    [Fact]
    public void Statistik_Mutex_nur_in_der_Form_des_Cockpits()
    {
        // genau die Form von CockpitStatusPaths.CentralMutexName(ordner) – Präfix und 16 kleine Hex-Zeichen.
        string[] s = ["--folder", Folder, "--server", "statistik", "--stats-data", @"C:\T\a", "--central-mutex"];
        var name = CockpitStatusPaths.CentralMutexName(@"C:\T\Prüfung\cockpits");
        Assert.Equal(name, Parse([.. s, name]).CentralMutex);
        foreach (var bad in new[]
                 {
                     @"Local\ClaudeCockpit.Central.",                    // leere Endung
                     @"Local\ClaudeCockpit.Central",                     // der echte Mutex der Zentrale
                     @"Local\ClaudeCockpit.Central.0123456789abcde",     // 15 Zeichen
                     @"Local\ClaudeCockpit.Central.0123456789abcdef0",   // 17 Zeichen
                     @"Local\ClaudeCockpit.Central.0123456789ABCDEF",    // groß
                     @"Local\ClaudeCockpit.Central.0123456789abcdeg",    // kein Hex
                     @"Local\ClaudeCockpit.Central.01234567\9abcdef",    // Trennzeichen
                     "Local\\ClaudeCockpit.Central.0123456789abcde\n",   // Steuerzeichen
                 })
            Rejected([.. s, bad]);
    }

    [Fact]
    public void Statistik_Meldungen_nennen_keine_Werte()
    {
        var secret = @"C:\Geheim\Ordner äöü";
        var e = Rejected("--folder", Folder, "--server", "statistik", "--stats-data", secret);
        Assert.DoesNotContain("Geheim", e.Message, StringComparison.Ordinal);
        e = Rejected("--folder", Folder, "--server", "Geheim");
        Assert.DoesNotContain("Geheim", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Statistik_ohne_Benutzerordner_nur_mit_Pruef_Datenordner()
    {
        Assert.Throws<McpOptionsException>(() => McpServerOptions.Parse(["--folder", Folder, "--server", "statistik"], Temp, AppData, ""));
        var o = McpServerOptions.Parse(["--folder", Folder, "--server", "statistik", "--stats-data", @"C:\T\daten"], Temp, "", "");
        Assert.Equal(@"C:\T\daten", o.StatsData);
    }

    [Fact]
    public void Fehler_ins_Standardprotokoll_nie_mit_stats_data()
    {
        Assert.Null(McpServerOptions.ErrorLogFolder(["--folder", Folder, "--server", "statistik", "--stats-data", @"C:\T\x"], LocalAppData));
        Assert.Null(McpServerOptions.ErrorLogFolder(["--stats-data"], LocalAppData));
        Assert.Equal(@"C:\T\Local\ClaudeCockpit\logs",
                     McpServerOptions.ErrorLogFolder(["--folder", Folder, "--server", "statistik"], LocalAppData));
    }

    [Fact]
    public void Parse_language_en()
    {
        var tasks = Parse("--folder", Folder, "--language", "en");
        Assert.Equal(UiLanguage.En, tasks.Language);
        Assert.Null(tasks.Server);
        var stats = Parse("--server", "statistik", "--folder", Folder, "--language", "en");
        Assert.Equal(UiLanguage.En, stats.Language);
        Assert.Equal("statistik", stats.Server);
        Assert.Equal(UiLanguage.De, Parse("--folder", Folder, "--language", "de").Language);
        Assert.Equal(UiLanguage.En, Parse("--language", "en", "--folder", Folder).Language);
    }

    [Fact]
    public void Parse_ohne_language_De()
    {
        Assert.Equal(UiLanguage.De, Parse("--folder", Folder).Language);
        Assert.Equal(UiLanguage.De, Parse("--server", "statistik", "--folder", Folder).Language);
        Assert.Equal(UiLanguage.De, Parse("--folder", Folder, "--tasks-data", @"C:\T\Daten").Language);
    }

    [Fact]
    public void Parse_language_fr_wirft()
    {
        Rejected("--folder", Folder, "--language", "fr");
        Rejected("--folder", Folder, "--language", "EN");
        Rejected("--folder", Folder, "--language", "auto");
        Rejected("--folder", Folder, "--language", "");
        Rejected("--server", "statistik", "--folder", Folder, "--language", "fr");
    }

    [Fact]
    public void Parse_language_doppelt_wirft()
    {
        Rejected("--folder", Folder, "--language", "en", "--language", "en");
        Rejected("--folder", Folder, "--language", "de", "--language", "en");
    }

    [Fact]
    public void Parse_language_ohne_Wert_wirft()
    {
        Rejected("--folder", Folder, "--language");
    }

    [Fact]
    public void Unbekanntes_Argument_nennt_language_in_beiden_Fassungen()
    {
        Assert.Contains("„--language“", Rejected("--folder", Folder, "--unbekannt").Message);
        Assert.Contains("„--language“", Rejected("--server", "statistik", "--folder", Folder, "--unbekannt").Message);
    }
}