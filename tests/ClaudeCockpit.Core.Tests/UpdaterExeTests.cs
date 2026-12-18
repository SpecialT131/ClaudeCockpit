// UpdaterExeTests.cs – Textprüfungen zu cockpit-update.exe
// Zweck: Das Projekt src\ClaudeCockpit.Updater ist NativeAOT-WinExe mit Verweis auf Core und steht in der Lösung; build.ps1
//        veröffentlicht und prüft den Helfer (release.ps1: UpdaterExeTests.Internal.cs); der Helfer meldet immer
//        Deutsch. Reine Dateitexte, kein Prozess.
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdaterExeTests
{
    private static string RepoText(params string[] parts)
    {
        var path = Path.Combine([Repository.Root(), .. parts]);
        Assert.True(File.Exists(path), $"Datei nicht gefunden: „{path}“.");
        return File.ReadAllText(path);
    }

    [Fact]
    public void Projekt_ist_NativeAOT_WinExe()
    {
        var proj = RepoText("src", "ClaudeCockpit.Updater", "ClaudeCockpit.Updater.csproj");
        foreach (var line in new[]
        {
            "<OutputType>WinExe</OutputType>", "<AssemblyName>cockpit-update</AssemblyName>",
            "<RootNamespace>ClaudeCockpit.Updater</RootNamespace>", "<AllowUnsafeBlocks>true</AllowUnsafeBlocks>",
            @"<ApplicationIcon>..\ClaudeCockpit.App\Assets\cockpit.ico</ApplicationIcon>", "<PublishAot>true</PublishAot>",
            "<IsAotCompatible>true</IsAotCompatible>", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>",
            "<TrimmerSingleWarn>false</TrimmerSingleWarn>", "<InvariantGlobalization>false</InvariantGlobalization>",
            "<RuntimeIdentifier>win-x64</RuntimeIdentifier>",
            @"<ProjectReference Include=""..\ClaudeCockpit.Core\ClaudeCockpit.Core.csproj"" />",
        })
            Assert.Contains(line, proj);
    }

    [Fact]
    public void Steht_in_der_Loesung()
    {
        Assert.Contains(@"<Project Path=""src/ClaudeCockpit.Updater/ClaudeCockpit.Updater.csproj"" />", RepoText("ClaudeCockpit.slnx"));
    }

    [Fact]
    public void Build_veroeffentlicht_und_prueft_den_Helfer()
    {
        var build = RepoText("scripts", "build.ps1");
        Assert.Contains(@"$updaterProject = Join-Path $root 'src\ClaudeCockpit.Updater\ClaudeCockpit.Updater.csproj'", build);
        Assert.Contains("dotnet publish $updaterProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo", build);
        Assert.Contains("$added[0] -ne 'cockpit-update.exe'", build);
        Assert.Matches(@"foreach \(\$file in [^\r\n]*'cockpit-mcp\.exe', 'cockpit-update\.exe'\) \{\s+if \(-not \(Test-Path", build);
        Assert.Matches(@"foreach \(\$file in 'cockpit-update\.dll', 'cockpit-update\.runtimeconfig\.json', 'cockpit-update\.deps\.json'\)", build);
        Assert.Matches(@"foreach \(\$project in [^\r\n]*'Mcp', 'Updater'\)", build);
    }

    [Fact]
    public void Quelltext_des_Helfers_setzt_die_Sprache_nie()
    {
        var folder = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Updater");
        var files = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
            Assert.DoesNotMatch(@"UiText\s*\.\s*(SetProcess|Use)\b", File.ReadAllText(file));
    }
}
