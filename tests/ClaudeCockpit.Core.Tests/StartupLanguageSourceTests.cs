// StartupLanguageSourceTests.cs – Quelltext-Wächter: Sprache beim Start, Query an den Seiten, Programm des Servers
// Stand: 2026-12-05
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public sealed class StartupLanguageSourceTests
{
    private static string SrcRoot()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
        Assert.True(Directory.Exists(root), root);
        return root;
    }

    private static string Read(string relative) => File.ReadAllText(Path.Combine(SrcRoot(), relative));

    [Fact]
    public void Sprache_aus_der_Konfiguration_nur_beim_Start()
    {
        var root = SrcRoot();
        var pattern = new Regex(@"\b[cC]onfig\??\.Language\b");
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
            if (pattern.IsMatch(File.ReadAllText(file))) found.Add(rel);
        }
        Assert.Equal(["ClaudeCockpit.App/Hosting/StartupState.cs"], found);
    }

    [Fact]
    public void StartupState_setzt_Sprache_und_Formatkultur_nach_R_EN_1()
    {
        var text = Read("ClaudeCockpit.App/Hosting/StartupState.cs");
        Assert.Matches(@"UiLanguageRules\.Resolve\(", text);
        Assert.Contains("var formatCulture = UiLanguageRules.FormatCulture(language, CultureInfo.CurrentCulture);", text);
        Assert.Contains("        UiText.SetProcess(language, formatCulture);", text);
        // der Aufruf steht vor dem Start der Hooks (die mcp.json trägt die Sprache)
        var call = text.IndexOf("        SetLanguage(options, config, log);", StringComparison.Ordinal);
        Assert.True(call > 0 && call < text.IndexOf("hooks = HookSession.Start(", StringComparison.Ordinal));
    }

    [Fact]
    public void McpProgram_setzt_die_Sprache_direkt_nach_Parse()
    {
        var text = Read("ClaudeCockpit.Mcp/Program.cs");
        var parse = text.IndexOf("McpServerOptions.Parse(", StringComparison.Ordinal);
        var set = text.IndexOf("UiText.SetProcess(options.Language, UiLanguageRules.FormatCulture(options.Language, CultureInfo.CurrentCulture))",
                               StringComparison.Ordinal);
        Assert.True(parse >= 0 && set > parse, "SetProcess nach Parse");
        Assert.True(set < text.IndexOf("new McpLog(options.LogFolder", StringComparison.Ordinal), "vor dem Protokoll des Servers");
    }

    [Fact]
    public void WebViewHost_navigiert_nur_ueber_NavigateToStartPage_mit_Query()
    {
        var text = Read("ClaudeCockpit.App/Hosting/WebViewHost.cs");
        Assert.Single(Regex.Matches(text, @"Core\.Navigate\("));
        Assert.Matches(@"Core\.Navigate\(\s*CockpitOrigin\.WithLocale\(_startPage,\s*LocaleQuery\.Build\(UiText\.Language,\s*FormatProfile\.From\(UiText\.FormatCulture\)\)\)\s*\)", text);
    }

    [Fact]
    public void HookSession_gibt_die_Sprache_in_die_mcp_json()
    {
        var text = Read("ClaudeCockpit.App/Hosting/HookSession.cs");
        Assert.Contains("McpConfigFile.TasksEntry(workingDirectory, tasksData, UiText.Language)", text);
        Assert.Contains("McpConfigFile.StatsEntry(workingDirectory, statsData, centralMutex, UiText.Language)", text);
    }
}
