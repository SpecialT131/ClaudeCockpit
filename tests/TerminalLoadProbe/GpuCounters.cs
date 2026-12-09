// GpuCounters.cs – GPU-Speicher und GPU-Auslastung je Prozess über die Leistungsindikatoren von Windows (PDH)
// Stand: 2026-11-16
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace TerminalLoadProbe;

internal sealed record GpuSample(
    IReadOnlyDictionary<int, long> Dedicated, IReadOnlyDictionary<int, long> Shared,
    IReadOnlyDictionary<int, double> Engine3D, IReadOnlyDictionary<int, double> EngineAll);

internal sealed unsafe partial class GpuCounters : IDisposable
{
    private const uint PdhMoreData = 0x800007D2;
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhFmtLarge = 0x00000400;
    private const uint PdhFmtNoCap100 = 0x00008000;

    private static readonly Regex PidPattern = new(@"^pid_(\d+)_", RegexOptions.CultureInvariant);

    private nint _query;
    private readonly nint _dedicated;
    private readonly nint _shared;
    private readonly nint _engine;

    [StructLayout(LayoutKind.Sequential)]
    private struct PdhItem { public char* Name; public uint CStatus; public long Value; }

    private GpuCounters(nint query, nint dedicated, nint shared, nint engine)
    {
        _query = query;
        _dedicated = dedicated;
        _shared = shared;
        _engine = engine;
    }

    /// <summary>Öffnet die Abfrage und sammelt einmal (Anfang des Messfensters); null, wenn PDH oder die Indikatoren fehlen.</summary>
    public static GpuCounters? TryOpen()
    {
        try
        {
            if (PdhOpenQueryW(null, 0, out var query) != 0) return null;
            if (PdhAddEnglishCounterW(query, @"\GPU Process Memory(*)\Dedicated Usage", 0, out var dedicated) != 0
                | PdhAddEnglishCounterW(query, @"\GPU Process Memory(*)\Shared Usage", 0, out var shared) != 0
                | PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out var engine) != 0)
            {
                PdhCloseQuery(query);
                return null;
            }
            var counters = new GpuCounters(query, dedicated, shared, engine);
            PdhCollectQueryData(query);
            return counters;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Sammelt ein zweites Mal (Ende des Messfensters) und liefert die Werte je Prozess oder null.</summary>
    public GpuSample? CollectAndRead()
    {
        try
        {
            if (_query == 0 || PdhCollectQueryData(_query) != 0) return null;
            var dedicated = new Dictionary<int, long>();
            var shared = new Dictionary<int, long>();
            var engine3D = new Dictionary<int, double>();
            var engineAll = new Dictionary<int, double>();
            foreach (var (name, value) in Read(_dedicated, PdhFmtLarge))
                if (Pid(name) is { } pid) dedicated[pid] = dedicated.GetValueOrDefault(pid) + value;
            foreach (var (name, value) in Read(_shared, PdhFmtLarge))
                if (Pid(name) is { } pid) shared[pid] = shared.GetValueOrDefault(pid) + value;
            foreach (var (name, value) in Read(_engine, PdhFmtDouble | PdhFmtNoCap100))
            {
                if (Pid(name) is not { } pid) continue;
                var percent = BitConverter.Int64BitsToDouble(value);
                engineAll[pid] = engineAll.GetValueOrDefault(pid) + percent;
                if (name.EndsWith("engtype_3D", StringComparison.Ordinal))
                    engine3D[pid] = engine3D.GetValueOrDefault(pid) + percent;
            }
            return new GpuSample(dedicated, shared, engine3D, engineAll);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int? Pid(string name)
    {
        var match = PidPattern.Match(name);
        return match.Success && int.TryParse(match.Groups[1].ValueSpan, out var pid) ? pid : null;
    }

    private static List<(string Name, long Value)> Read(nint counter, uint format)
    {
        var result = new List<(string, long)>();
        uint size = 0;
        var status = PdhGetFormattedCounterArrayW(counter, format, ref size, out _, null);
        if (status != PdhMoreData || size == 0) return result;
        var buffer = (byte*)NativeMemory.Alloc(size);
        try
        {
            status = PdhGetFormattedCounterArrayW(counter, format, ref size, out var count, buffer);
            if (status != 0) return result;
            var items = (PdhItem*)buffer;
            for (var i = 0; i < count; i++)
            {
                if (items[i].CStatus > 1 || items[i].Name == null) continue;
                result.Add((new string(items[i].Name), items[i].Value));
            }
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
        return result;
    }

    public void Dispose()
    {
        if (_query == 0) return;
        try
        {
            PdhCloseQuery(_query);
        }
        catch (Exception)
        {
            // nichts
        }
        _query = 0;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQueryW(string? szDataSource, nint dwUserData, out nint phQuery);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounterW(nint hQuery, string szFullCounterPath, nint dwUserData, out nint phCounter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint hQuery);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterArrayW(nint hCounter, uint dwFormat, ref uint lpdwBufferSize,
        out uint lpdwItemCount, byte* itemBuffer);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(nint hQuery);
}
