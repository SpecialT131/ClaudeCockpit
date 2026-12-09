// McpSourceTests.cs – Quelltext-Prüfung des Servers „cockpit-aufgaben“: stdout trägt nur MCP-Nachrichten
// Stand: 2026-12-02
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpSourceTests
{
    private static readonly string[] RawStreams = ["Console.OpenStandardInput()", "Console.OpenStandardOutput()", "Console.OpenStandardError()"];

    private static IEnumerable<string> ServerFiles()
    {
        var root = Repository.Root();
        var mcp = SourceFiles(Path.Combine(root, "src", "ClaudeCockpit.Mcp"));
        var core = SourceFiles(Path.Combine(root, "src", "ClaudeCockpit.Core"));
        Assert.Contains(mcp, f => Path.GetFileName(f) == "Program.cs");
        Assert.Contains(core, f => Path.GetFileName(f) == "McpServerLoop.cs");
        Assert.Contains(core, f => Path.GetFileName(f) == "AutoTaskStore.cs");
        return mcp.Concat(core);
    }

    // Alle Quelldateien unter dem Projektordner, ohne die Build-Ausgaben bin und obj.
    private static List<string> SourceFiles(string projectDir) =>
        Directory.GetFiles(projectDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(projectDir, f).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"))
            .ToList();

    // StatsReader.cs öffnet nie schreibend und baut nie auf den Schreiber auf
    // (Vergleich ordinal über die ganze Datei, Kommentare eingeschlossen: sie umschreiben die Namen).
    [Fact]
    public void StatsReader_oeffnet_nie_schreibend()
    {
        var path = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Core", "Stats", "StatsReader.cs");
        Assert.True(File.Exists(path));
        var text = File.ReadAllText(path);
        foreach (var forbidden in (string[])["StatsStore.Open", "ReadWriteCreate", "Writer"])
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Kein_Console_Write_im_Server()
    {
        var problems = new List<string>();
        foreach (var file in ServerFiles())
        {
            var text = File.ReadAllText(file);
            var name = Path.GetRelativePath(Repository.Root(), file);
            var isProgram = name.Replace('\\', '/') == "src/ClaudeCockpit.Mcp/Program.cs";
            // „using static System.Console“ oder ein Alias umginge die Suche nach „Console.“.
            if (text.Contains("System.Console", StringComparison.Ordinal))
                problems.Add($"{name}: System.Console");
            var uses = Regex.Matches(text, @"\bConsole\s*\.\s*\w+(\(\))?").Select(m => Regex.Replace(m.Value, @"\s", "")).ToList();
            if (!isProgram)
            {
                problems.AddRange(uses.Select(u => $"{name}: {u}"));
                continue;
            }
            foreach (var use in uses.Where(u => !RawStreams.Contains(u)))
                problems.Add($"{name}: {use}");
            foreach (var raw in RawStreams)
            {
                var count = uses.Count(u => u == raw);
                if (count != 1) problems.Add($"{name}: {raw} {count}-mal statt genau einmal");
            }
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }
}
