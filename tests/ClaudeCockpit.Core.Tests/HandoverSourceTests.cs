// Stand: 2026-12-21
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class HandoverSourceTests
{
    private static string ProgramPath => Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Handover", "Program.cs");

    private static List<string> ProgramFiles()
    {
        var dir = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Handover");
        var files = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(dir, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .ToList();
        Assert.Contains(files, f => Path.GetFileName(f) == "Program.cs");
        return files;
    }

    private static List<string> CoreFiles()
    {
        var files = Directory.GetFiles(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Core", "Handover"), "*.cs").ToList();
        Assert.Contains(files, f => Path.GetFileName(f) == "HandoverRoutine.cs");
        Assert.Contains(files, f => Path.GetFileName(f) == "HandoverLog.cs");
        return files;
    }

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    [Fact]
    public void Kein_JsonSerializer()
    {
        foreach (var file in ProgramFiles().Concat(CoreFiles()))
        {
            var code = LineComment().Replace(File.ReadAllText(file), "");
            Assert.DoesNotMatch(@"\bJsonSerializ", code);   // JsonSerializer, JsonSerializerOptions, [JsonSerializable]
        }
    }

    private static List<string> ReachedFiles()
    {
        var core = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Core");
        var files = Directory.GetFiles(Path.Combine(core, "Texts"), "HandoverTexts*.cs").ToList();
        foreach (var relative in new[]
        {
            Path.Combine("Texts", "UiText.cs"), Path.Combine("Logging", "LogFiles.cs"), Path.Combine("Logging", "LogFileAppender.cs"),
            Path.Combine("SessionSwitch", "HandoverFolderScan.cs"), Path.Combine("SessionSwitch", "HandoverMark.cs"),
        })
        {
            var path = Path.Combine(core, relative);
            Assert.True(File.Exists(path), $"Datei nicht gefunden: „{path}“.");
            files.Add(path);
        }
        Assert.True(files.Count >= 8, "HandoverTexts*.cs (drei Dateien) und fünf weitere");
        return files;
    }

    [Fact]
    public void Kein_JsonSerializer_und_keine_Reflexion_in_den_erreichten_Dateien()
    {
        foreach (var file in ReachedFiles())
        {
            var code = LineComment().Replace(File.ReadAllText(file), "");
            Assert.DoesNotMatch(@"\bJsonSerializ", code);
            Assert.DoesNotContain("System.Reflection", code, StringComparison.Ordinal);
            Assert.DoesNotContain("Activator.", code, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Nie_stderr()
    {
        var text = File.ReadAllText(ProgramPath);
        Assert.DoesNotContain("OpenStandardError", text, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\bConsole\s*\.\s*Error\b", text);
    }

    [Fact]
    public void Konsole_nur_als_rohe_Ströme()
    {
        foreach (var file in ProgramFiles())
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("System.Console", text, StringComparison.Ordinal);   // „using static“ oder Alias umginge die Suche
            var uses = Regex.Matches(text, @"\bConsole\s*\.\s*\w+(\(\))?").Select(m => Regex.Replace(m.Value, @"\s", "")).ToList();
            string[] expected = Path.GetFileName(file) == "Program.cs" ? ["Console.OpenStandardInput()", "Console.OpenStandardOutput()"] : [];
            Assert.Equal(expected, uses.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Keine_Entscheidungsschlüssel()
    {
        foreach (var file in ProgramFiles().Concat(CoreFiles()))
        {
            var text = File.ReadAllText(file);
            foreach (var key in new[] { "\"decision\"", "\"permissionDecision\"", "\"continue\"", "\"stopReason\"", "\"systemMessage\"" })
                Assert.DoesNotContain(key, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Sprache_genau_einmal_gesetzt()
    {
        var text = File.ReadAllText(ProgramPath);
        Assert.Single(Regex.Matches(text, @"UiText\s*\.\s*SetProcess\("));
        Assert.DoesNotMatch(@"UiText\s*\.\s*Use\(", text);
    }
}
