// Stand: 2026-12-21
namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverProjectTests
{
    private static string RepoText(params string[] parts)
    {
        var path = Path.Combine([Repository.Root(), .. parts]);
        Assert.True(File.Exists(path), $"Datei nicht gefunden: „{path}“.");
        return File.ReadAllText(path);
    }

    [Fact]
    public void Projekt_ist_NativeAOT_Exe()
    {
        var proj = RepoText("src", "ClaudeCockpit.Handover", "ClaudeCockpit.Handover.csproj");
        foreach (var line in new[]
        {
            "<OutputType>Exe</OutputType>", "<TargetFramework>net10.0</TargetFramework>",
            "<AssemblyName>cockpit-handover</AssemblyName>", "<RootNamespace>ClaudeCockpit.Handover</RootNamespace>",
            "<RuntimeIdentifier>win-x64</RuntimeIdentifier>", "<PublishAot>true</PublishAot>",
            "<IsAotCompatible>true</IsAotCompatible>", "<TreatWarningsAsErrors>true</TreatWarningsAsErrors>",
            "<TrimmerSingleWarn>false</TrimmerSingleWarn>", "<InvariantGlobalization>false</InvariantGlobalization>",
            @"<ProjectReference Include=""..\ClaudeCockpit.Core\ClaudeCockpit.Core.csproj"" />",
        })
            Assert.Contains(line, proj);
        Assert.DoesNotContain("<SelfContained>", proj);   // ein festes „false“ ließe den AOT-Publish scheitern (Kopf der Mcp-Projektdatei)
    }

    [Fact]
    public void Steht_in_der_Loesung()
    {
        Assert.Contains(@"<Project Path=""src/ClaudeCockpit.Handover/ClaudeCockpit.Handover.csproj"" />", RepoText("ClaudeCockpit.slnx"));
    }

    [Fact]
    public void App_kopiert_das_Programm()
    {
        var app = RepoText("src", "ClaudeCockpit.App", "ClaudeCockpit.App.csproj");
        Assert.Contains(@"<ProjectReference Include=""..\ClaudeCockpit.Handover\ClaudeCockpit.Handover.csproj"" ReferenceOutputAssembly=""false""", app);
        Assert.Contains(@"OutputItemType=""HandoverProgramOutput""", app);
        Assert.Contains(@"<Target Name=""CopyHandoverProgram"" AfterTargets=""CopyFilesToOutputDirectory"" Condition=""'@(HandoverProgramOutput)' != ''"">", app);
        foreach (var file in new[] { "cockpit-handover.exe", "cockpit-handover.dll", "cockpit-handover.runtimeconfig.json", "cockpit-handover.deps.json" })
            Assert.Contains($"@(HandoverProgramOutput->'%(RootDir)%(Directory){file}')", app);
        // Wie beim MCP-Server: Der Publish der App baut das Programm nicht eigenständig (die NativeAOT-exe kommt aus seinem eigenen Publish).
        var reference = app[app.IndexOf(@"..\ClaudeCockpit.Handover\ClaudeCockpit.Handover.csproj", StringComparison.Ordinal)..];
        reference = reference[..reference.IndexOf("/>", StringComparison.Ordinal)];
        Assert.Contains(@"GlobalPropertiesToRemove=""RuntimeIdentifier;SelfContained;_IsPublishing""", reference);
        Assert.Contains(@"Private=""false""", reference);
    }

    [Fact]
    public void Build_veroeffentlicht_und_prueft_das_Programm()
    {
        var build = RepoText("scripts", "build.ps1");
        Assert.Contains(@"$handoverProject = Join-Path $root 'src\ClaudeCockpit.Handover\ClaudeCockpit.Handover.csproj'", build);
        Assert.Contains("dotnet publish $handoverProject -c Release -r win-x64 -o $publish -p:DebugType=none -p:DebugSymbols=false -p:CopyOutputSymbolsToPublishDirectory=false @versionProps -nologo", build);
        Assert.Contains("$added[0] -ne 'cockpit-handover.exe'", build);
        Assert.Matches(@"foreach \(\$file in [^\r\n]*'cockpit-statusline\.exe', 'cockpit-handover\.exe', 'cockpit-mcp\.exe', 'cockpit-update\.exe'\) \{\s+if \(-not \(Test-Path", build);
        Assert.Matches(@"foreach \(\$file in 'cockpit-handover\.dll', 'cockpit-handover\.runtimeconfig\.json', 'cockpit-handover\.deps\.json'\)", build);
        Assert.Matches(@"foreach \(\$project in [^\r\n]*'StatusLine', 'Handover', 'Mcp', 'Updater'\)", build);
        Assert.Contains("cockpit-handover.exe {5:N0} Bytes", build);
        Assert.Contains("(Join-Path $Folder 'cockpit-handover.exe')).Length", build);
    }

    [Fact]
    public void Tests_bauen_das_Programm_vorher()
    {
        var tests = RepoText("tests", "ClaudeCockpit.Core.Tests", "ClaudeCockpit.Core.Tests.csproj");
        Assert.Contains(@"<ProjectReference Include=""..\..\src\ClaudeCockpit.Handover\ClaudeCockpit.Handover.csproj"" ReferenceOutputAssembly=""false"" Private=""false"" />", tests);
    }
}
