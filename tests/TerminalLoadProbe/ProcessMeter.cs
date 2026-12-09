// ProcessMeter.cs
// Zweck: alle Nachkommen des Prüfprogramms (Elternnummern aus ClaudeCockpit.Pty.Native.ProcessNetwork.ReadParents, nur
//        Prozesse, die nach dem Prüfprogramm gestartet sind – sonst träfe eine neu vergebene Nummer einen fremden
//        Prozess), mit Gruppe, Befehlszeile, CPU-Zeit und Speicher. Gruppen: host (das Prüfprogramm), browser,
//        gpu-process, renderer, utility, crashpad-handler und andere --type= von msedgewebview2.exe, openconsole
//        (ConPTY), ticker (ConsoleProbe), andere als „other:‹Name›“. Für msedgewebview2.exe zusätzlich, ob die
//        Befehlszeile den eigenen Datenordner nennt (--user-data-dir).
// Stand: 2026-11-16
using System.Diagnostics;
using System.Text.RegularExpressions;
using ClaudeCockpit.Pty.Native;

namespace TerminalLoadProbe;

internal sealed record ProcSample(
    int Pid, int ParentPid, string Name, string Group, bool? DataDirMatch, long Cpu100ns, MemoryInfo? Memory);

internal static partial class ProcessMeter
{
    [GeneratedRegex(@"--type=([a-z\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TypePattern();

    public static List<ProcSample> Sample(int hostPid, long hostCreated, string dataDir)
    {
        var result = new List<ProcSample>();
        try
        {
            var parents = ProcessNetwork.ReadParents();
            var children = new Dictionary<int, List<int>>();
            foreach (var (pid, parent) in parents)
            {
                if (pid == parent) continue;
                if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
                list.Add(pid);
            }

            var seen = new HashSet<int> { hostPid };
            var queue = new Queue<(int Pid, int Parent)>();
            queue.Enqueue((hostPid, parents.GetValueOrDefault(hostPid)));
            while (queue.Count > 0)
            {
                var (pid, parent) = queue.Dequeue();
                var times = Native.Times(pid);
                if (pid != hostPid && (times is null || times.Value.Created < hostCreated)) continue;   // fremd oder weg
                result.Add(Describe(pid, parent, pid == hostPid, times?.Cpu ?? 0, dataDir));
                if (children.TryGetValue(pid, out var kids))
                    foreach (var kid in kids)
                        if (seen.Add(kid)) queue.Enqueue((kid, pid));
            }
        }
        catch (Exception)
        {
            // halbe Aufnahme ist besser als keine
        }
        return result;
    }

    private static ProcSample Describe(int pid, int parent, bool isHost, long cpu, string dataDir)
    {
        string name;
        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
        }
        catch (Exception)
        {
            name = "?";
        }

        string group;
        bool? dataDirMatch = null;
        if (isHost)
        {
            group = "host";
        }
        else if (name.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase))
        {
            var commandLine = Native.CommandLine(pid) ?? "";
            var type = TypePattern().Match(commandLine);
            group = type.Success ? type.Groups[1].Value : "browser";
            dataDirMatch = commandLine.Contains(dataDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        else if (name.Equals("OpenConsole", StringComparison.OrdinalIgnoreCase) || name.Equals("conhost", StringComparison.OrdinalIgnoreCase))
        {
            group = "openconsole";
        }
        else if (name.Equals("ConsoleProbe", StringComparison.OrdinalIgnoreCase))
        {
            group = "ticker";
        }
        else
        {
            group = "other:" + name;
        }
        return new ProcSample(pid, parent, name, group, dataDirMatch, cpu, Native.Memory(pid));
    }
}
