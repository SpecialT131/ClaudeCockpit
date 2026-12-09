// ProbeOptions.cs – Befehlszeile des Prüfprogramms WebViewTabsProbe
// Stand: 2026-11-25
using System.Globalization;
using System.IO;

namespace WebViewTabsProbe;

internal sealed record ProbeOptions(string Mode, string OutDir, string DataDir, int N, int LimitSeconds, bool CheckOnly = false, bool CheckResult = false)
{
    public const string Usage = "WebViewTabsProbe --mode login|ticks --out <ordner> --data <webview2-ordner> [--n 1|3|5|8] [--limit S] [--check-args] [--check-result]";

    private static readonly int[] LoginCounts = [1, 3, 5, 8];

    /// <exception cref="ArgumentException">Falscher Aufruf (Meldung auf Deutsch).</exception>
    public static ProbeOptions Parse(string[] args)
    {
        string? mode = null, outDir = null, dataDir = null;
        int n = 1;
        int? limit = null;
        var check = false;
        var checkResult = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--mode": mode = Value(args, ref i); break;
                case "--out": outDir = Value(args, ref i); break;
                case "--data": dataDir = Value(args, ref i); break;
                case "--n": n = Number(args, ref i, 1, 8); break;
                case "--limit": limit = Number(args, ref i, 10, 3600); break;
                case "--check-args": check = true; break;
                case "--check-result": checkResult = true; break;
                default: throw new ArgumentException($"Unbekannte Option „{args[i]}“.");
            }
        }
        if (mode is not ("login" or "ticks")) throw new ArgumentException("--mode fehlt oder ist unbekannt (login oder ticks).");
        if (mode == "login" && Array.IndexOf(LoginCounts, n) < 0) throw new ArgumentException("--n muss 1, 3, 5 oder 8 sein.");
        if (outDir is null || !Path.IsPathFullyQualified(outDir) || !Directory.Exists(outDir))
            throw new ArgumentException("--out fehlt, ist nicht absolut oder existiert nicht.");
        if (dataDir is null || !Path.IsPathFullyQualified(dataDir)) throw new ArgumentException("--data fehlt oder ist nicht absolut.");
        var outFull = Path.GetFullPath(outDir);
        var dataFull = Path.GetFullPath(dataDir);
        RequireScratch(outFull, "--out", "ma-m9", "ma-m9-ergebnis");
        RequireScratch(dataFull, "--data", "ma-m9");
        return new ProbeOptions(mode, outFull, dataFull, mode == "ticks" ? 3 : n, limit ?? (mode == "ticks" ? 600 : 300), check, checkResult);
    }

    /// <summary>Der Ordner muss echt unter %TEMP%\Cockpit Prüfung\ma-m9 liegen und darf den Datenordner des Cockpits nicht berühren.</summary>
    private static void RequireScratch(string path, string name, params string[] folders)
    {
        var allowedList = folders.Select(f => Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", f)).TrimEnd('\\') + "\\").ToArray();
        var candidate = path.TrimEnd('\\') + "\\";
        if (!allowedList.Any(a => candidate.StartsWith(a, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"{name} muss unter „{string.Join("“ oder „", allowedList)}“ liegen.");
        foreach (var special in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
        {
            var own = Path.Combine(Environment.GetFolderPath(special), "ClaudeCockpit").TrimEnd('\\') + "\\";
            if (candidate.StartsWith(own, StringComparison.OrdinalIgnoreCase) || own.StartsWith(candidate, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{name} berührt den Datenordner des Cockpits.");
        }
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
