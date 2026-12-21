// StatusLineSetupTests.cs – Entscheidung beim Start über die Weiterleitung der Statuszeile: wirksame Statuszeile des Nutzers aus --settings und den
//                           Einstellungsdateien, Gründe und Hinweise, Protokollzeilen (nur Kennungen und Gründe, nie der
//                           Befehl) und die Reihenfolge der Befehlsformen.
//                           EffectiveMode (auto wie on bei Übergabe-Routine).
// Stand: 2026-12-21
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatusLineSetupTests
{
    private const string Wd = @"C:\work\projekt";
    private const string Home = @"C:\Users\nutzer\.claude";
    private const string Managed = @"C:\Program Files\ClaudeCode\managed-settings.json";
    private const string SafeExe = @"C:\cockpit\cockpit-statusline.exe";
    private const string SafeConfig = @"C:\sessions\0f\statusline.json";
    private const string SpacedExe = @"C:\Program Files\Claude Cockpit\cockpit-statusline.exe";
    private const string SpacedConfig = @"C:\Users\Zoë Ü\AppData\Local\ClaudeCockpit\sessions\0f\statusline.json";

    private static string Line(string command) => $$"""{ "statusLine": { "type": "command", "command": "{{command}}" } }""";

    // ---- wirksame Statuszeile des Nutzers

    [Fact]
    public void Nutzer_Statuszeile_aus_der_hoechsten_Ebene()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine(Home, "settings.json")] = Line("nutzer.sh"),
            [Path.Combine(Wd, ".claude", "settings.json")] = Line("projekt.sh"),
        };
        var asked = new List<string>();
        SettingsFileRead Read(string path)
        {
            asked.Add(path);
            return files.TryGetValue(path, out var text) ? new SettingsFileRead(text, null) : new SettingsFileRead(null, "fehlt");
        }

        Assert.Equal(new UserStatusLine("projekt.sh", StatusLineSource.Project),
            StatusLineSetup.FindUser(["--continue"], Wd, Home, Managed, Read));
        // Eine --settings-Angabe des Nutzers (JSON-Text) geht vor (Rangfolge der Doku, StatusLineSources).
        Assert.Equal(new UserStatusLine("flag.sh", StatusLineSource.Flag),
            StatusLineSetup.FindUser(["--settings", Line("flag.sh")], Wd, Home, Managed, Read));
        Assert.Contains(Managed, asked);
    }

    [Fact]
    public void Ohne_Claudes_Ordner_nur_Pfade_mit_Laufwerk()
    {
        var asked = new List<string>();
        var user = StatusLineSetup.FindUser([], Wd, claudeHome: null, managedSettingsPath: "", path =>
        {
            asked.Add(path);
            return new SettingsFileRead(null, "fehlt");
        });
        Assert.Null(user);
        // Unbekannter Ordner bzw. Pfad: nie relativ lesen (sonst landete das Lesen im aktuellen Ordner).
        Assert.All(asked, p => Assert.True(Path.IsPathFullyQualified(p), p));
        Assert.Equal(2, asked.Count);   // nur settings.local.json und settings.json des Projekts
    }

    // ---- Entscheidung, Gründe und Hinweise

    [Fact]
    public void Entscheidung_mit_Gruenden()
    {
        var user = new UserStatusLine("x.sh", StatusLineSource.User);
        var forward = StatusLineSetup.Decide("auto", user, forwarderExists: true);
        Assert.True(forward.Forward);
        Assert.Null(forward.Note);
        Assert.Equal("Statuszeile: Weiterleitung an (Nutzer).", forward.LogLine);

        Assert.Equal("Statuszeile: Weiterleitung an (--settings).", StatusLineSetup.Decide("on", user with { Source = StatusLineSource.Flag }, true).LogLine);
        Assert.Equal("Statuszeile: Weiterleitung an (lokal).", StatusLineSetup.Decide("auto", user with { Source = StatusLineSource.Local }, true).LogLine);
        Assert.Equal("Statuszeile: Weiterleitung an (Projekt).", StatusLineSetup.Decide("auto", user with { Source = StatusLineSource.Project }, true).LogLine);
        Assert.Equal("Statuszeile: Weiterleitung an (ohne Befehl des Nutzers).", StatusLineSetup.Decide("on", null, true).LogLine);

        var off = StatusLineSetup.Decide("off", user, true);
        Assert.False(off.Forward);
        Assert.Equal("Statuszeile: keine Weiterleitung (usage.statusLine off).", off.LogLine);
        Assert.Contains("usage.statusLine", off.Note);

        var none = StatusLineSetup.Decide("auto", null, true);
        Assert.Equal("Statuszeile: keine Weiterleitung (keine eigene Statuszeile).", none.LogLine);
        Assert.Contains("„on“", none.Note);   // wie man sie einschaltet

        Assert.Equal("Statuszeile: keine Weiterleitung (managed settings gehen vor).",
            StatusLineSetup.Decide("on", user with { Source = StatusLineSource.Managed }, true).LogLine);
        Assert.Equal("Statuszeile: keine Weiterleitung (cockpit-statusline.exe fehlt).", StatusLineSetup.Decide("auto", user, false).LogLine);
        // Ohne Weiterleitung prüft die Entscheidung den Weiterleiter gar nicht erst.
        Assert.Equal("Statuszeile: keine Weiterleitung (usage.statusLine off).", StatusLineSetup.Decide("off", null, false).LogLine);

        Assert.Equal("Statuszeile: keine Weiterleitung (Pfad braucht Anführungszeichen, keine Git Bash).", StatusLineSetup.NeedsQuotes.LogLine);
        Assert.Equal("Statuszeile: keine Weiterleitung (Cockpit-Hooks aus).", StatusLineSetup.HooksOff.LogLine);
        Assert.Equal("Statuszeile: keine Weiterleitung (statusline.json nicht geschrieben, IOException).",
            StatusLineSetup.NotWritten("IOException").LogLine);
        Assert.Equal("Statuszeile: keine Weiterleitung (Fehler, InvalidOperationException).",
            StatusLineSetup.Failed("InvalidOperationException").LogLine);
        foreach (var d in new[] { off, none, StatusLineSetup.NeedsQuotes, StatusLineSetup.HooksOff, StatusLineSetup.NotWritten("IOException"),
                     StatusLineSetup.Failed("InvalidOperationException") })
        {
            Assert.False(d.Forward);
            Assert.False(string.IsNullOrWhiteSpace(d.Note));
        }
    }

    [Fact]
    public void Protokollzeile_nennt_nie_den_Befehl()
    {
        var user = new UserStatusLine(@"bash ~/geheim/zeile.sh --token abc", StatusLineSource.User);
        foreach (var mode in new[] { "auto", "on", "off" })
        foreach (var exists in new[] { true, false })
        {
            var d = StatusLineSetup.Decide(mode, user, exists);
            Assert.DoesNotContain("geheim", d.LogLine, StringComparison.Ordinal);
            Assert.DoesNotContain("geheim", d.Note ?? "", StringComparison.Ordinal);
        }
    }

    // ---- Befehlsform

    [Fact]
    public void Befehl_zuerst_lange_Pfade_ohne_Anfuehrungszeichen()
    {
        var command = StatusLineSetup.ChooseCommand(SafeExe, SafeConfig,
            () => throw new InvalidOperationException("Kurzpfade unnötig"), () => throw new InvalidOperationException("Git Bash unnötig"));
        Assert.Equal("C:/cockpit/cockpit-statusline.exe C:/sessions/0f/statusline.json", command);
    }

    [Fact]
    public void Befehl_dann_Kurzpfade_ohne_Anfuehrungszeichen()
    {
        var calls = new List<string>();
        var command = StatusLineSetup.ChooseCommand(SpacedExe, SpacedConfig,
            () => { calls.Add("kurz"); return (@"C:\PROGRA~1\CLAUDE~1\cockpit-statusline.exe", @"C:\Users\ZO~1\AppData\Local\CLAUDE~1\sessions\0f\STATUS~1.JSO"); },
            () => { calls.Add("bash"); return true; });
        Assert.Equal("C:/PROGRA~1/CLAUDE~1/cockpit-statusline.exe C:/Users/ZO~1/AppData/Local/CLAUDE~1/sessions/0f/STATUS~1.JSO", command);
        Assert.Equal(["kurz"], calls);
    }

    [Theory]
    [InlineData(true)]    // Kurzpfade ohne 8.3-Namen = die langen Pfade (GetShortPathNameW, Doku: „return the long-name path“)
    [InlineData(false)]   // Kurzpfade nicht ermittelbar
    public void Befehl_zuletzt_mit_Git_Bash(bool shortIsLong)
    {
        var calls = new List<string>();
        var command = StatusLineSetup.ChooseCommand(SpacedExe, SpacedConfig,
            () => { calls.Add("kurz"); return shortIsLong ? (SpacedExe, SpacedConfig) : null; },
            () => { calls.Add("bash"); return true; });
        Assert.Equal("'C:/Program Files/Claude Cockpit/cockpit-statusline.exe' 'C:/Users/Zoë Ü/AppData/Local/ClaudeCockpit/sessions/0f/statusline.json'", command);
        Assert.Equal(["kurz", "bash"], calls);
    }

    [Fact]
    public void Ohne_Kurzpfade_und_ohne_Git_Bash_kein_Befehl()
    {
        Assert.Null(StatusLineSetup.ChooseCommand(SpacedExe, SpacedConfig, () => (SpacedExe, SpacedConfig), () => false));
        // Nur einer der beiden Pfade kurz genug: zählt nicht.
        Assert.Null(StatusLineSetup.ChooseCommand(SpacedExe, SpacedConfig, () => (@"C:\PROGRA~1\x.exe", SpacedConfig), () => false));
    }

    // ---- Statuszeile auto wie on bei Übergabe-Routine

    [Fact]
    public void EffectiveMode_auto_mit_Routine_ist_on()
    {
        Assert.Equal(StatusLineMode.On, StatusLineSetup.EffectiveMode(StatusLineMode.Auto, true));
    }

    [Fact]
    public void EffectiveMode_off_bleibt_off()
    {
        Assert.Equal(StatusLineMode.Off, StatusLineSetup.EffectiveMode(StatusLineMode.Off, true));
        Assert.Equal(StatusLineMode.Off, StatusLineSetup.EffectiveMode(StatusLineMode.Off, false));
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("on")]
    [InlineData("off")]
    public void EffectiveMode_ohne_Routine_unverändert(string mode)
    {
        Assert.Equal(mode, StatusLineSetup.EffectiveMode(mode, false));
    }

    [Fact]
    public void EffectiveMode_on_mit_Routine_bleibt_on()
    {
        Assert.Equal(StatusLineMode.On, StatusLineSetup.EffectiveMode(StatusLineMode.On, true));
    }}
