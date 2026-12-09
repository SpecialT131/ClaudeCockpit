// GuideHostSourceTests.cs – Quelltext-Wächter: GuideHost je Prozess, Weg der guide-Nachrichten in drei Fenstern, Prüf-Ordner im Rauchtest
// Stand: 2026-12-08
using System.Text.RegularExpressions;
using Xunit;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class GuideHostSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string Code(params string[] parts) =>
        LineComment().Replace(File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts])).Replace("\r\n", "\n"), "");

    private static void Has(string text, string pattern, string what) => Assert.True(Regex.IsMatch(text, pattern), what);

    [Fact]
    public void GuideHost_schreibt_nur_guide_enabled_und_nie_auf_dem_UI_Thread()
    {
        var host = Code("Hosting", "GuideHost.cs");
        // config.json: genau ein Schlüssel.
        var saves = Regex.Matches(host, @"SaveJsonValues\(").Count;
        Assert.Equal(1, saves);
        Has(host, @"SaveJsonValues\(\s*_configPath\s*,\s*\[new\(\s*""guide\.enabled""\s*,\s*JsonValue\.Create\(\s*value\s*==\s*""true""\s*\)\s*\)\]\s*\)", "nur guide.enabled");
        Has(host, @"new\s+ConfigSaveQueue\(", "Speichern über die Schlange (Thread-Pool)");
        // GuideStore.Update nur einmal, im Hilfsweg RunUpdate und dort nach Task.Run; alle Zugriffe gehen über ihn.
        var updates = Regex.Matches(host, @"GuideStore\.Update\(");
        Assert.Single(updates);
        var helper = host.IndexOf("void RunUpdate(", StringComparison.Ordinal);
        Assert.True(helper >= 0 && helper < updates[0].Index);
        Assert.Contains("Task.Run", host[helper..updates[0].Index]);
        Assert.True(Regex.Matches(host, @"RunUpdate\(").Count >= 6, "Start, Request, Seen, Offer (2), Reset und die Definition");
        // Keine eigenen Dateizugriffe außerhalb von GuideStore.
        Assert.DoesNotMatch(@"\bFile\.|FileStream|StreamReader|StreamWriter|Directory\.", host);
        // Fehler nie mit Text aus der Seite oder Pfad ins Protokoll: kein ex.Message.
        Assert.DoesNotContain("ex.Message", host, StringComparison.Ordinal);
    }

    [Fact]
    public void Drei_Fenster_leiten_die_Nachrichten_weiter()
    {
        var router = Code("Hosting", "MessageRouter.cs");
        foreach (var type in new[] { "GuideRequestMessage", "GuideSeenMessage", "GuideOfferMessage", "GuideResetMessage", "GuideEnabledMessage" })
            Has(router, $@"case\s+{type}\s+\w+\s*:", "Router der Hauptseite: " + type);
        foreach (var file in new[] { "CentralWindow.xaml.cs", "AgentWindow.xaml.cs" })
        {
            var text = Code(file);
            foreach (var type in new[] { "GuideRequestMessage", "GuideSeenMessage", "GuideResetMessage", "GuideEnabledMessage" })
                Has(text, $@"case\s+{type}\s+\w+\s*:", file + ": " + type);
            Assert.DoesNotContain("GuideOfferMessage", text, StringComparison.Ordinal);
        }
        Has(Code("CentralWindow.xaml.cs"), @"GuideOwners\.Central", "Besitzer Zentrale");
        Has(Code("AgentWindow.xaml.cs"), @"GuideOwners\.Agents", "Besitzer Agentenfenster");
        Has(router, @"GuideOwners\.Main", "Besitzer Hauptfenster");
    }

    [Fact]
    public void Jeder_Prozess_legt_den_Host_an_und_startet_ihn_gleich()
    {
        var app = Code("App.xaml.cs");
        Has(app, @"new\s+GuideHost\(", "App legt den Host an");
        Has(app, @"\.Guide\.Start\(\)|guide\.Start\(\)", "App startet ihn");
        Has(Code("Hosting", "StartupState.cs"), @"GuideFilePath", "Pfad der Datei in StartupState");
        // Der Start geht über RunUpdate (Task.Run) im Host selbst, nie auf dem UI-Thread.
        Has(Code("Hosting", "GuideHost.cs"), @"public\s+void\s+Start\(\)\s*=>\s*RunUpdate\(", "Start im Thread-Pool");
        // Das Hauptfenster gibt die Folge beim Schließen frei; Zentrale und Agentenfenster ebenso.
        Has(Code("MainWindow.Guide.cs"), @"Release\(GuideOwners\.Main\)", "Hauptfenster gibt frei");
        Has(Code("CentralWindow.xaml.cs"), @"Release\(GuideOwners\.Central\)", "Zentrale gibt frei");
        Has(Code("AgentWindow.xaml.cs"), @"Release\(GuideOwners\.Agents\)", "Agentenfenster gibt frei");
    }

}
