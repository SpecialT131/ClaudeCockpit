// ArtifactViewVariablesTests.cs – Tests für ArtifactViewVariables (Variablen des WebView2-Laders, die die Anzeige
//                                 claude.ai beim Anlegen ihrer Umgebung leert)
// Zweck: jede Schreibweise des Präfixes WEBVIEW2_
//        zählt, ähnliche Namen nicht.
// Stand: 2026-11-12
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactViewVariablesTests
{
    [Theory]
    [InlineData("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", true)]
    [InlineData("WEBVIEW2_USER_DATA_FOLDER", true)]
    [InlineData("webview2_user_data_folder", true)]
    [InlineData("WebView2_Pipe_For_Script_Debugger", true)]
    [InlineData("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", true)]
    [InlineData("WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", true)]
    [InlineData("WEBVIEW2_", true)]
    [InlineData("WEBVIEW2", false)]
    [InlineData("WEBVIEW2-X", false)]
    [InlineData("XWEBVIEW2_A", false)]
    [InlineData(" WEBVIEW2_A", false)]
    [InlineData("COREWEBVIEW2_FORCED_HOSTING_MODE", false)]
    [InlineData("PATH", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Leert_jede_WEBVIEW2_Variable_ohne_Ruecksicht_auf_Schreibweise(string? name, bool expected)
        => Assert.Equal(expected, ArtifactViewVariables.IsLoaderVariable(name));
}
