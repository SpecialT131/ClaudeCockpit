// StatsMcpSwitchSourceTests.cs – Quelltext-Wächter: Schalter „Statistik für Claude“ (stats.mcp) in Hauptfenster und Zentrale
// Stand: 2026-12-02
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class StatsMcpSwitchSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string Code(params string[] parts) =>
        LineComment().Replace(File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts])).Replace("\r\n", "\n"), "");

    private static void Has(string text, string pattern, string what) => Assert.True(Regex.IsMatch(text, pattern), what);

    [Fact]
    public void Hauptfenster_speichert_ueber_die_Schlange_nur_stats_mcp()
    {
        var main = Code("MainWindow.xaml.cs");
        Has(main, @"_statsMcpSaves\s*=\s*new\s+ConfigSaveQueue\(\s*SaveStatsMcp\s*,\s*OnStatsMcpSaved\s*\)", "Schlange im Hauptfenster");
        var tasks = Code("MainWindow.TasksWindow.cs");
        Has(tasks, @"void\s+IRouterWindow\.StatsMcp\(\s*bool\s+on\s*\)\s*=>\s*SetStatsMcp\(\s*on\s*\)", "IRouterWindow.StatsMcp → SetStatsMcp");
        Has(tasks, @"_config\s*=\s*_config\s+with\s*\{\s*StatsMcp\s*=\s*on\s*\}", "_config mit StatsMcp");
        Has(tasks, @"_statsMcpSaves\.Request\(", "Wahl geht an die Schlange");
        Has(tasks, @"SaveJsonValues\(\s*StartupState\.ConfigPath\s*,\s*\[new\(\s*""stats\.mcp""\s*,\s*JsonValue\.Create\(\s*value\s*==\s*""true""\s*\)\s*\)\]\s*\)",
            "nur der Schlüssel stats.mcp");
        Has(tasks, @"HostMessages\.Banner\(\s*""warn""\s*,\s*HostTexts\.StatsMcpNotSaved\(\s*reason\s*\)\s*\)", "Banner bei Misserfolg");
    }

    [Fact]
    public void Zentrale_speichert_ueber_die_Schlange_nur_stats_mcp()
    {
        Has(Code("CentralWindow.xaml.cs"), @"_statsMcpSaves\s*=\s*new\s+ConfigSaveQueue\(\s*SaveStatsMcp\s*,\s*OnStatsMcpSaved\s*\)", "Schlange in der Zentrale");
        Has(Code("CentralWindow.xaml.cs"), @"case\s+StatsMcpMessage\s+\w+\s*:[^;]*SetStatsMcp\(", "Router der Zentrale nimmt stats-mcp an");
        var settings = Code("CentralWindow.Settings.cs");
        Has(settings, @"ApplyChosen\(\s*Config\s+with\s*\{\s*StatsMcp\s*=\s*on\s*\}\s*\)", "Config mit StatsMcp");
        Has(settings, @"_statsMcpSaves\.Request\(", "Wahl geht an die Schlange");
        Has(settings, @"SaveJsonValues\(\s*StartupState\.ConfigPath\s*,\s*\[new\(\s*""stats\.mcp""\s*,\s*JsonValue\.Create\(\s*value\s*==\s*""true""\s*\)\s*\)\]\s*\)",
            "nur der Schlüssel stats.mcp");
        Has(settings, @"ReportSaved\([^;]*HostTexts\.StatsMcpNotSaved\s*\)", "Hinweis bei Misserfolg");
    }

    [Fact]
    public void Router_reicht_stats_mcp_an_das_Fenster()
    {
        var router = Code("Hosting", "MessageRouter.cs");
        Has(router, @"case\s+StatsMcpMessage\s+(\w+)\s*:\s*window\.StatsMcp\(\s*\1\.On\s*\)\s*;", "case StatsMcpMessage → window.StatsMcp(.On)");
        Has(router, @"void\s+StatsMcp\(\s*bool\s+on\s*\)\s*;", "IRouterWindow.StatsMcp");
    }

    [Fact]
    public void Wahl_beruehrt_keine_laufende_Sitzung()
    {
        foreach (var (file, head) in new[] { ("MainWindow.TasksWindow.cs", "private void SetStatsMcp("), ("CentralWindow.Settings.cs", "private void SetStatsMcp(") })
        {
            var text = Code(file);
            var from = text.IndexOf(head, StringComparison.Ordinal);
            Assert.True(from >= 0, file);
            var body = text[from..(from + 700)];
            foreach (var forbidden in (string[])["HookSession", "WriteMcpConfig", "McpConfigFile", "McpAttach"])
                Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
        }
    }
}
