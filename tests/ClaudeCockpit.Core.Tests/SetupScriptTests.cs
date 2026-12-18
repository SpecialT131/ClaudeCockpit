// SetupScriptTests.cs
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class SetupScriptTests
{
    private const string RealVariant = "#if Pruefung == \"0\"";

    private static string RepoText(params string[] parts)
    {
        var path = Path.Combine([Repository.Root(), .. parts]);
        if (!File.Exists(path))
            Assert.Fail($"Datei nicht gefunden: „{path}“.");
        return File.ReadAllText(path);
    }

    private static string SetupScript() => RepoText("installer", "ClaudeCockpit.iss");

    [Fact]
    public void AppMutex_des_Setups_gleicht_dem_Mutex_der_App()
    {
        var appName = Regex.Match(RepoText("src", "ClaudeCockpit.App", "Platform", "CockpitMutex.cs"),
            "const string Name = \"([^\"]+)\"").Groups[1].Value;
        var setupNames = Regex.Matches(SetupScript(), @"^AppMutex=(.*)$", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value.Trim()).ToList();

        Assert.Equal("ClaudeCockpit.Running", appName);
        Assert.Equal(new[] { appName }, setupNames);
    }

    [Fact]
    public void Pruefvariante_enthaelt_keinen_Toast_Schluessel_und_keine_Abmeldung()
    {
        // Stapel der Präprozessor-Bedingungen; #else und #elif ersetzen die oberste.
        var conditions = new Stack<string>();
        var guarded = 0;
        foreach (var raw in SetupScript().Split('\n'))
        {
            var line = raw.Trim();
            if (Regex.IsMatch(line, @"^#\s*(if|ifdef|ifndef)\b")) { conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*(elif|else)\b")) { conditions.Pop(); conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*endif\b")) { conditions.Pop(); continue; }
            if (line.StartsWith(';') || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (!line.Contains("AppUserModelId", StringComparison.OrdinalIgnoreCase)
                && !line.Contains("--cockpit-unregister-notifications", StringComparison.Ordinal))
                continue;
            guarded++;
            Assert.True(conditions.Count > 0 && conditions.Peek() == RealVariant,
                $"Zeile außerhalb von „{RealVariant}“: {line}");
        }
        Assert.Empty(conditions);
        // DisplayName, IconUri und der Aufruf in [UninstallRun]
        Assert.Equal(3, guarded);
    }

    [Fact]
    public void AppIds_bleiben_die_festen_Werte()
    {
        var iss = SetupScript();
        Assert.Matches(@"#if Pruefung == ""1""\s+#define AppGuid ""\{F101D062-2525-4BBF-9537-7FFC9ACFA497\}""", iss);
        Assert.Matches(@"#elif Pruefung == ""0""\s+#define AppGuid ""\{1F0F5F4F-6DB1-4D24-83D0-84379138F1C0\}""", iss);
        Assert.Equal(new[] { "{{#AppGuid}" }, Regex.Matches(iss, @"^AppId=(.*)$", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value.Trim()).ToList());
    }

    [Fact]
    public void Pruefvariante_startet_nach_dem_Setup_kein_Cockpit()
    {
        // Der Eintrag „postinstall“ in [Run] steht nur in einem Block #if Pruefung == "0".
        var conditions = new Stack<string>();
        var found = 0;
        foreach (var raw in SetupScript().Split('\n'))
        {
            var line = raw.Trim();
            if (Regex.IsMatch(line, @"^#\s*(if|ifdef|ifndef)\b")) { conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*(elif|else)\b")) { conditions.Pop(); conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*endif\b")) { conditions.Pop(); continue; }
            if (line.StartsWith(';') || !line.Contains("postinstall", StringComparison.Ordinal))
                continue;
            found++;
            Assert.True(conditions.Count > 0 && conditions.Peek() == RealVariant, $"Zeile außerhalb von „{RealVariant}“: {line}");
        }
        Assert.Equal(1, found);
    }

    [Fact]
    public void Setup_nimmt_abgewaehlte_Haekchen_zurueck_und_hinterlaesst_keine_leeren_Schluessel()
    {
        var iss = SetupScript();

        Assert.Matches(@"WizardIsTaskSelected\('desktopicon'\)\s+then\s+RemoveDesktopIcon\(\)", iss);
        Assert.Contains("DeleteFile(LinkFile)", iss);
        // nur löschen, wenn die vorige Installation das Häkchen hatte und das Ziel das Cockpit ist
        Assert.Contains("'Inno Setup: Selected Tasks'", iss);
        Assert.Contains("ShortcutTarget(LinkFile)", iss);
        Assert.Contains("RegDeleteValue(HKCU, EnvironmentKey, 'Path')", iss);
        foreach (var key in new[] { @"Software\Classes\Directory", @"Software\Classes\Drive" })
            Assert.Matches($@"Subkey: ""{Regex.Escape(key)}""; Tasks: contextmenu; Flags: uninsdeletekeyifempty", iss);
    }

    private static List<string> SetupLines() => SetupScript().Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    [Fact]
    public void Herausgeber_ist_SpecialT131()
    {
        var props = RepoText("Directory.Build.props");
        Assert.Contains("<Company>SpecialT131</Company>", props);
        Assert.Contains("<Authors>SpecialT131</Authors>", props);
        Assert.Contains("<Copyright>Copyright 2026 SpecialT131</Copyright>", props);

        var lines = SetupLines();
        Assert.Contains("AppPublisher=SpecialT131", lines);
        Assert.Contains("AppCopyright=Copyright 2026 SpecialT131", lines);
    }

    [Fact]
    public void Name_Ordner_und_Mutex_bleiben()
    {
        var iss = SetupScript();
        var real = iss.IndexOf("#elif Pruefung == \"0\"", StringComparison.Ordinal);
        Assert.True(real > 0, "Zweig der echten Variante fehlt.");
        var end = iss.IndexOf("#else", real, StringComparison.Ordinal);
        Assert.Contains("#define AppName \"Claude Cockpit\"", iss[real..end]);
        var lines = SetupLines();
        Assert.Contains("DefaultDirName={autopf}\\{#AppName}", lines);
        Assert.Contains("UninstallDisplayName={#AppName}", lines);
        Assert.Contains("AppMutex=ClaudeCockpit.Running", lines);
    }

    [Fact]
    public void Setup_zeigt_und_installiert_die_Lizenz()
    {
        var lines = SetupLines();
        Assert.Contains("LicenseFile=LICENSE.rtf", lines);
        Assert.Contains(lines, l => l.StartsWith("Source: \"..\\LICENSE\"; DestDir: \"{app}\"", StringComparison.Ordinal));
    }

    /// <summary>Oberste Präprozessor-Bedingung (#if/#elif/#else) an der ersten Zeile mit <paramref name="needle"/>; null, wenn keine.</summary>
    private static string? ConditionAt(string needle)
    {
        var conditions = new Stack<string>();
        foreach (var raw in SetupScript().Split('\n'))
        {
            var line = raw.Trim();
            if (Regex.IsMatch(line, @"^#\s*(if|ifdef|ifndef)\b")) { conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*(elif|else)\b")) { conditions.Pop(); conditions.Push(line); continue; }
            if (Regex.IsMatch(line, @"^#\s*endif\b")) { conditions.Pop(); continue; }
            if (line.StartsWith(';') || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.Contains(needle, StringComparison.Ordinal))
                return conditions.Count > 0 ? conditions.Peek() : null;
        }
        Assert.Fail($"Zeile mit „{needle}“ fehlt.");
        return null;
    }

    [Fact]
    public void Deinstallation_loescht_updates_nur_in_der_echten_Fassung()
    {
        Assert.Contains("[UninstallDelete]", SetupScript());
        Assert.Equal(RealVariant, ConditionAt("[UninstallDelete]"));
        Assert.Equal(RealVariant, ConditionAt(@"Type: filesandordirs; Name: ""{localappdata}\ClaudeCockpit\updates"""));
    }

    [Fact]
    public void Pruef_Fehlschlag_nur_in_der_Pruefvariante()
    {
        var iss = SetupScript();
        Assert.Contains("GetEnv('CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER') = '1'", iss);
        Assert.Contains("Prüf-Fehlschlag (CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER)", iss);
        Assert.Equal("#if Pruefung == \"1\"", ConditionAt("CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER') = '1'"));
        // vor dem Beenden der Werkzeug-Server
        Assert.True(iss.IndexOf("CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER') = '1'", StringComparison.Ordinal)
            < iss.IndexOf("if not StopMcpServers() then\r\n    Result", StringComparison.Ordinal)
            || iss.IndexOf("CLAUDE_COCKPIT_PRUEF_SETUP_FEHLER') = '1'", StringComparison.Ordinal)
            < iss.IndexOf("if not StopMcpServers() then\n    Result", StringComparison.Ordinal));
    }
}
