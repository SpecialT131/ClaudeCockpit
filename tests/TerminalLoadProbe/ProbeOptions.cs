// ProbeOptions.cs
// Stand: 2026-11-16
using System.Globalization;
using System.IO;

namespace TerminalLoadProbe;

internal sealed record ProbeOptions(
    string Run, string OutDir, string DataDir, string TickerPath, int? Port, int Fps, int Lines, int LimitSeconds)
{
    public static readonly string[] Runs = ["a", "b", "c", "d1", "d2", "d3", "d4", "d5", "e1", "e2", "s1", "s2"];

    public const string Usage =
        "TerminalLoadProbe --run a|b|c|d1|d2|d3|d4|d5|e1|e2|s1|s2 --out <ordner> --data <webview2-ordner> --ticker <ConsoleProbe.exe> " +
        "[--port N] [--fps F] [--lines L] [--limit S]";

    /// <exception cref="ArgumentException">Falscher Aufruf (Meldung auf Deutsch).</exception>
    public static ProbeOptions Parse(string[] args)
    {
        string? run = null, outDir = null, dataDir = null, ticker = null;
        int? port = null;
        int fps = 10, lines = 10, limit = 300;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--run": run = Value(args, ref i); break;
                case "--out": outDir = Value(args, ref i); break;
                case "--data": dataDir = Value(args, ref i); break;
                case "--ticker": ticker = Value(args, ref i); break;
                case "--port": port = Number(args, ref i, 1024, 65535); break;
                case "--fps": fps = Number(args, ref i, 1, 60); break;
                case "--lines": lines = Number(args, ref i, 0, 1000); break;
                case "--limit": limit = Number(args, ref i, 10, 3600); break;
                default: throw new ArgumentException($"Unbekannte Option „{args[i]}“.");
            }
        }
        if (run is null || Array.IndexOf(Runs, run) < 0) throw new ArgumentException("--run fehlt oder ist unbekannt.");
        if (outDir is null || !Path.IsPathFullyQualified(outDir) || !Directory.Exists(outDir))
            throw new ArgumentException("--out fehlt, ist nicht absolut oder existiert nicht.");
        if (dataDir is null || !Path.IsPathFullyQualified(dataDir)) throw new ArgumentException("--data fehlt oder ist nicht absolut.");
        if (ticker is null || !File.Exists(ticker)) throw new ArgumentException("--ticker fehlt oder die Datei existiert nicht.");
        return new ProbeOptions(run, Path.GetFullPath(outDir), Path.GetFullPath(dataDir), Path.GetFullPath(ticker), port, fps, lines, limit);
    }

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new ArgumentException($"Bei „{args[i]}“ fehlt der Wert.");
        return args[++i];
    }

    private static int Number(string[] args, ref int i, int min, int max)
    {
        var name = args[i];
        var text = Value(args, ref i);
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new ArgumentException($"„{name} {text}“: erlaubt ist eine ganze Zahl von {min} bis {max}.");
    }
}
