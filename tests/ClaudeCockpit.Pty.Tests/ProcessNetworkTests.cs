// ProcessNetworkTests.cs – Absenderprobe unter Windows: TCP-Tabelle mit Besitzer
//                          (GetExtendedTcpTable), Elternprozesse (Toolhelp), Startzeit und Griff eines Prozesses
// Zweck: Die Probe des HookServers (HookPeerProbe in der App) baut auf diese vier Abfragen; hier laufen sie gegen die
//        echte API mit eigenen Verbindungen und Prozessen. Die Regeln (FindOwner, IsInTree, Resolve) testet Core.
//        Kosten_der_Abfragen misst nur (Ausgabe mit --logger "console;verbosity=detailed"), ohne Zeitgrenze.
// Stand: 2026-11-07
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Pty.Native;
using Microsoft.Win32.SafeHandles;
using Xunit.Abstractions;

namespace ClaudeCockpit.Pty.Tests;

public sealed class ProcessNetworkTests(ITestOutputHelper output)
{
    /// <summary>Eine Nummer, die es nie gibt (Windows vergibt Nummern in Vielfachen von 4, weit unter dieser).</summary>
    private const int MissingPid = 0x3FFF_FFFC;

    [Fact]
    public void ReadTcpTable_findet_eine_eigene_Loopback_Verbindung()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var serverPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new TcpClient(AddressFamily.InterNetwork);
            client.Connect(IPAddress.Loopback, serverPort);
            using var accepted = listener.AcceptTcpClient();
            var clientPort = ((IPEndPoint)client.Client.LocalEndPoint!).Port;

            var rows = ProcessNetwork.ReadTcpTable();

            var row = Assert.Single(rows, r => r.LocalPort == clientPort && r.RemotePort == serverPort);
            Assert.Equal(Environment.ProcessId, row.ProcessId);
            Assert.Equal(IPAddress.Loopback, row.LocalAddress);
            Assert.Equal(IPAddress.Loopback, row.RemoteAddress);
            // Gegenrichtung: die Zeile des Servers mit vertauschten Ports (Bytefolge beider Ports richtig)
            Assert.Single(rows, r => r.LocalPort == serverPort && r.RemotePort == clientPort && r.ProcessId == Environment.ProcessId);
            Assert.Equal(Environment.ProcessId, HookPeerRules.FindOwner(rows, clientPort, serverPort));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void ReadParents_kennt_den_eigenen_Prozess()
    {
        var parents = ProcessNetwork.ReadParents();

        Assert.True(parents.TryGetValue(Environment.ProcessId, out var parent), "eigener Prozess fehlt in der Liste");
        Assert.True(parent > 0, $"Elternnummer {parent}");
        Assert.NotEqual(Environment.ProcessId, parent);
    }

    [Fact]
    public void CreatedUtcTicks_des_eigenen_Prozesses()
    {
        var ticks = ProcessNetwork.CreatedUtcTicks(Environment.ProcessId);

        Assert.NotNull(ticks);
        using var self = Process.GetCurrentProcess();
        var expected = self.StartTime.ToUniversalTime().Ticks;
        Assert.InRange(ticks.Value, expected - TimeSpan.TicksPerSecond, expected + TimeSpan.TicksPerSecond);
        Assert.Null(ProcessNetwork.CreatedUtcTicks(MissingPid));
        Assert.Null(ProcessNetwork.CreatedUtcTicks(0));
        Assert.Null(ProcessNetwork.CreatedUtcTicks(-4));
    }

    [Fact]
    public void Kindprozess_liegt_im_Baum()
    {
        using var child = StartPing();
        try
        {
            var parents = ProcessNetwork.ReadParents();
            ProcessNode? Node(int pid) =>
                parents.TryGetValue(pid, out var p) ? new ProcessNode(p, ProcessNetwork.CreatedUtcTicks(pid)) : null;

            Assert.Equal(Environment.ProcessId, parents[child.Id]);
            Assert.True(HookPeerRules.IsInTree(child.Id, Environment.ProcessId, Node));
            Assert.False(HookPeerRules.IsInTree(Environment.ProcessId, child.Id, Node));
        }
        finally
        {
            Stop(child);
        }
    }

    [Fact]
    public void OpenForQuery_haelt_den_Griff()
    {
        using var handle = ProcessNetwork.OpenForQuery(Environment.ProcessId);

        Assert.NotNull(handle);
        Assert.False(handle.IsInvalid);
        Assert.Null(ProcessNetwork.OpenForQuery(MissingPid));
        Assert.Null(ProcessNetwork.OpenForQuery(0));
    }

    [Fact]
    public void OpenForQuery_haelt_die_Nummer_ueber_das_Ende_hinaus()
    {
        // Solange ein Griff offen ist, bleibt das Prozessobjekt und mit ihm die Nummer (Raymond Chen, „When does a
        // process ID become available for reuse?“, The Old New Thing, 2011-01-07): Die Wurzel der Probe wird nie neu
        // vergeben, auch nach dem Ende von Claude.
        int pid;
        long? createdBefore;
        SafeProcessHandle? handle;
        using (var child = StartPing())
        {
            pid = child.Id;
            createdBefore = ProcessNetwork.CreatedUtcTicks(pid);
            handle = ProcessNetwork.OpenForQuery(pid);
            Stop(child);
        }   // Process gibt hier seinen eigenen Griff frei; danach hält nur noch handle das Objekt
        using (handle)
        {
            Assert.NotNull(handle);
            Assert.NotNull(createdBefore);
            Assert.False(ProcessNetwork.ReadParents().ContainsKey(pid), "beendeter Prozess steht noch in der Liste");
            Assert.Equal(createdBefore, ProcessNetwork.CreatedUtcTicks(pid));   // die Nummer gehört noch demselben Objekt
        }
    }

    [Fact]
    public void Strukturgroessen_wie_in_Windows()
    {
        // sizeof(MIB_TCPROW_OWNER_PID) = 24; sizeof(PROCESSENTRY32W) = 568 (x64) bzw. 556 (x86) – Process32FirstW
        // verlangt die genaue Größe in dwSize.
        Assert.Equal(24, ProcessNetwork.TcpRowSize);
        Assert.Equal(Environment.Is64BitProcess ? 568 : 556, ProcessNetwork.ProcessEntrySize);
    }

    [Fact]
    public void Kosten_der_Abfragen()
    {
        const int Runs = 50;
        var tcp = new List<double>(Runs);
        var parents = new List<double>(Runs);
        var created = new List<double>(Runs);
        var rows = 0;
        var processes = 0;
        for (var i = 0; i < Runs; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            rows = ProcessNetwork.ReadTcpTable().Count;
            tcp.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            var t1 = Stopwatch.GetTimestamp();
            processes = ProcessNetwork.ReadParents().Count;
            parents.Add(Stopwatch.GetElapsedTime(t1).TotalMilliseconds);
            var t2 = Stopwatch.GetTimestamp();
            _ = ProcessNetwork.CreatedUtcTicks(Environment.ProcessId);
            created.Add(Stopwatch.GetElapsedTime(t2).TotalMilliseconds);
        }
        output.WriteLine(FormattableString.Invariant(
            $"ReadTcpTable ({rows} Zeilen): Median {Median(tcp):0.000} ms, Höchstwert {tcp.Max():0.000} ms"));
        output.WriteLine(FormattableString.Invariant(
            $"ReadParents ({processes} Prozesse): Median {Median(parents):0.000} ms, Höchstwert {parents.Max():0.000} ms"));
        output.WriteLine(FormattableString.Invariant(
            $"CreatedUtcTicks: Median {Median(created):0.000} ms, Höchstwert {created.Max():0.000} ms"));
        Assert.True(rows > 0);
        Assert.True(processes > 0);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    /// <summary>ping.exe aus System32 ohne Shell (läuft etwa 2 s); Ausgabe umgeleitet, damit nichts in die Konsole geht.</summary>
    private static Process StartPing()
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        info.ArgumentList.Add("-n");
        info.ArgumentList.Add("3");
        info.ArgumentList.Add("127.0.0.1");
        return Process.Start(info) ?? throw new InvalidOperationException("ping.exe startet nicht");
    }

    private static void Stop(Process child)
    {
        try
        {
            if (!child.HasExited) child.Kill();
        }
        catch (InvalidOperationException)
        {
            // schon beendet
        }
        Assert.True(child.WaitForExit(5000), "ping.exe endet nicht");
    }
}
