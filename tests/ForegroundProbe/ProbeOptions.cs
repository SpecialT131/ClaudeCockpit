// ProbeOptions.cs – Befehlszeile des Prüfprogramms X1 (ForegroundProbe)
// Stand: 2026-11-20
using System.Globalization;
using System.IO;

namespace ForegroundProbe;

internal enum ProbeRole { Target, Sender }

/// <summary>Lage des Ziels vor der Bitte „nach vorn“; der Zahlenwert geht in der Steuernachricht mit.</summary>
internal enum ProbePosition { Normal = 1, Maximized = 2, Minimized = 3, MinimizedFromMaximized = 4, Covered = 5, OtherScreen = 6 }

internal enum ProbeWay { Chain, OnlyB, OnlyA }

internal sealed record ProbeDelay(string Name, int Ms, bool Mouse);

internal sealed record ProbeOptions(
    ProbeRole Role, string OutDir, bool DryRun, bool SendInput, int Repeat, IReadOnlyList<ProbePosition> Positions,
    IReadOnlyList<ProbeDelay> Delays, IReadOnlyList<ProbeWay> Ways, int WaitMs, int StartQuietSeconds, int LimitSeconds)
{
    public static readonly ProbePosition[] AllPositions =
    [
        ProbePosition.Normal, ProbePosition.Maximized, ProbePosition.Minimized, ProbePosition.MinimizedFromMaximized,
        ProbePosition.Covered, ProbePosition.OtherScreen,
    ];

    public const string Usage =
        "ForegroundProbe --role target --out <ordner> [--dry-run] [--limit S]\n" +
        "ForegroundProbe --role sender --out <ordner> (--dry-run | --send-input) [--repeat N] [--positions a,b] " +
        "[--delays 0,200,2000,2000m] [--ways b+a,b,a] [--wait-ms 300] [--start-quiet S] [--limit S]";

    public static string Name(ProbePosition p) => p switch
    {
        ProbePosition.Normal => "normal",
        ProbePosition.Maximized => "maximiert",
        ProbePosition.Minimized => "minimiert",
        ProbePosition.MinimizedFromMaximized => "minimiert-max",
        ProbePosition.Covered => "verdeckt",
        ProbePosition.OtherScreen => "anderer-bildschirm",
        _ => "unbekannt",
    };

    public static string Name(ProbeWay w) => w switch { ProbeWay.Chain => "b+a", ProbeWay.OnlyB => "b", _ => "a" };

    /// <summary>Ordner, unter dem allein Ergebnisse liegen dürfen (mit abschließendem Trenner).</summary>
    public static string ResultRoot() =>
        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "ze-x1")).TrimEnd('\\') + "\\";

    /// <exception cref="ArgumentException">Falscher Aufruf (Meldung auf Deutsch).</exception>
    public static ProbeOptions Parse(string[] args)
    {
        string? role = null, outDir = null;
        bool dryRun = false, sendInput = false;
        int repeat = 3, waitMs = 300, startQuiet = 10, limit = 1800;
        IReadOnlyList<ProbePosition> positions = AllPositions;
        IReadOnlyList<ProbeDelay> delays = ParseDelays("0,200,2000,2000m");
        IReadOnlyList<ProbeWay> ways = [ProbeWay.Chain, ProbeWay.OnlyB, ProbeWay.OnlyA];
        var senderOnly = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "--role": role = Value(args, ref i); break;
                case "--out": outDir = Value(args, ref i); break;
                case "--dry-run": dryRun = true; break;
                case "--limit": limit = Number(args, ref i, 30, 3600); break;
                case "--send-input": sendInput = true; senderOnly.Add(name); break;
                case "--repeat": repeat = Number(args, ref i, 1, 10); senderOnly.Add(name); break;
                case "--positions": positions = ParsePositions(Value(args, ref i)); senderOnly.Add(name); break;
                case "--delays": delays = ParseDelays(Value(args, ref i)); senderOnly.Add(name); break;
                case "--ways": ways = ParseWays(Value(args, ref i)); senderOnly.Add(name); break;
                case "--wait-ms": waitMs = Number(args, ref i, 50, 2000); senderOnly.Add(name); break;
                case "--start-quiet": startQuiet = Number(args, ref i, 0, 600); senderOnly.Add(name); break;
                default: throw new ArgumentException($"Unbekannte Option „{name}“.");
            }
        }
        var parsedRole = role switch
        {
            "target" => ProbeRole.Target,
            "sender" => ProbeRole.Sender,
            _ => throw new ArgumentException("--role fehlt oder ist weder target noch sender."),
        };
        if (outDir is null || !Path.IsPathFullyQualified(outDir))
            throw new ArgumentException("--out fehlt oder ist nicht absolut.");
        var full = Path.GetFullPath(outDir).TrimEnd('\\');
        var root = ResultRoot();
        if (!(full + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.Length + 1 <= root.Length)
            throw new ArgumentException($"--out liegt nicht echt unter {root}.");
        if (!Directory.Exists(full)) throw new ArgumentException("--out existiert nicht.");
        if (parsedRole == ProbeRole.Target && senderOnly.Count > 0)
            throw new ArgumentException($"{senderOnly[0]} gilt nur für den Sender.");
        if (parsedRole == ProbeRole.Sender && dryRun == sendInput)
            throw new ArgumentException("Der Sender braucht genau eine der Optionen --dry-run und --send-input.");
        return new ProbeOptions(parsedRole, full, dryRun, sendInput, repeat, positions, delays, ways, waitMs, startQuiet, limit);
    }

    public static IReadOnlyList<ProbeDelay> ParseDelays(string text)
    {
        var list = new List<ProbeDelay>();
        foreach (var raw in Split(text))
        {
            var mouse = raw.EndsWith('m');
            var digits = mouse ? raw[..^1] : raw;
            if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)
                || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) || ms > 5000)
                throw new ArgumentException($"Verzögerung „{raw}“ ist keine Zahl von 0 bis 5000 (mit „m“ für Mausbewegung).");
            if (ms % 10 != 0) throw new ArgumentException($"Verzögerung „{raw}“ ist kein Vielfaches von 10 ms.");
            if (list.Any(d => d.Name == raw)) continue;
            list.Add(new ProbeDelay(raw, ms, mouse));
        }
        if (list.Count == 0) throw new ArgumentException("--delays ist leer.");
        return list;
    }

    private static IReadOnlyList<ProbePosition> ParsePositions(string text)
    {
        var list = new List<ProbePosition>();
        foreach (var raw in Split(text))
        {
            var match = AllPositions.Where(p => Name(p) == raw).ToArray();
            if (match.Length == 0) throw new ArgumentException($"Unbekannte Lage „{raw}“.");
            if (!list.Contains(match[0])) list.Add(match[0]);
        }
        if (list.Count == 0) throw new ArgumentException("--positions ist leer.");
        return list;
    }

    private static IReadOnlyList<ProbeWay> ParseWays(string text)
    {
        var list = new List<ProbeWay>();
        foreach (var raw in Split(text))
        {
            ProbeWay way = raw switch
            {
                "b+a" => ProbeWay.Chain,
                "b" => ProbeWay.OnlyB,
                "a" => ProbeWay.OnlyA,
                _ => throw new ArgumentException($"Unbekannter Weg „{raw}“ (erlaubt: b+a, b, a)."),
            };
            if (!list.Contains(way)) list.Add(way);
        }
        if (list.Count == 0) throw new ArgumentException("--ways ist leer.");
        return list;
    }

    private static string[] Split(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new ArgumentException($"Wert fehlt nach {args[i]}.");
        return args[++i];
    }

    private static int Number(string[] args, ref int i, int min, int max)
    {
        var name = args[i];
        var text = Value(args, ref i);
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
            throw new ArgumentException($"{name} braucht eine ganze Zahl von {min} bis {max}.");
        return n;
    }
}
