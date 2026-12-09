// ProcessMeter.cs
// Zweck: das Prüfprogramm selbst (Gruppe host) und alle msedgewebview2.exe, deren Befehlszeile den Datenordner nennt
//        (--user-data-dir=…, so findet die Messung auch Renderer und GPU-Prozess) oder deren Elternprozess ein solcher ist
//        (Elternnummern aus ClaudeCockpit.Pty.Native.ProcessNetwork.ReadParents; der Prozessbaum, den das Skript über CIM
//        liest, ist derselbe). Gruppe = --type= der Befehlszeile, ohne Angabe „browser“. Je Prozess CPU-Zeit, Speicher
//        (privater Arbeitssatz, private Bytes, Arbeitssatz) und Startzeit.
// Stand: 2026-11-25
using System.Diagnostics;
using System.Text.RegularExpressions;
using ClaudeCockpit.Pty.Native;

namespace WebViewTabsProbe;

internal sealed record ProcSample(int Pid, int ParentPid, string Group, long Created, long Cpu100ns, MemoryInfo? Memory, string? CommandLine);

internal static partial class ProcessMeter
{
    [GeneratedRegex(@"--type=([a-z\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TypePattern();

    public static List<ProcSample> Sample(string dataDir)
    {
        var result = new List<ProcSample>();
        try
        {
            var parents = ProcessNetwork.ReadParents();
            var needle = dataDir.TrimEnd('\\');
            var own = new Dictionary<int, string>();   // pid → Befehlszeile
            foreach (var process in Process.GetProcessesByName("msedgewebview2"))
            {
                using (process)
                {
                    var commandLine = Native.CommandLine(process.Id) ?? "";
                    if (commandLine.Contains(needle, StringComparison.OrdinalIgnoreCase)) own[process.Id] = commandLine;
                }
            }
            // Kinder eigener Prozesse, die den Ordner in der Befehlszeile nicht nennen (Handler, Hilfsprozesse).
            foreach (var process in Process.GetProcessesByName("msedgewebview2"))
            {
                using (process)
                {
                    if (!own.ContainsKey(process.Id) && parents.TryGetValue(process.Id, out var parent) && own.ContainsKey(parent))
                        own[process.Id] = Native.CommandLine(process.Id) ?? "";
                }
            }

            var self = Environment.ProcessId;
            result.Add(Describe(self, parents.GetValueOrDefault(self), "host", null));
            foreach (var (pid, commandLine) in own)
            {
                var type = TypePattern().Match(commandLine);
                result.Add(Describe(pid, parents.GetValueOrDefault(pid), type.Success ? type.Groups[1].Value : "browser", commandLine));
            }
        }
        catch (Exception)
        {
            // halbe Aufnahme ist besser als keine
        }
        return result;
    }

    private static ProcSample Describe(int pid, int parent, string group, string? commandLine)
    {
        var times = Native.Times(pid);
        return new ProcSample(pid, parent, group, times?.Created ?? 0, times?.Cpu ?? 0, Native.Memory(pid), commandLine);
    }
}
