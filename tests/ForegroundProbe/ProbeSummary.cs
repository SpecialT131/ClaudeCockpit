// ProbeSummary.cs
// Stand: 2026-11-20
using System.Globalization;
using System.IO;
using System.Text;

namespace ForegroundProbe;

internal static class ProbeSummary
{
    public static void Write(string path, ProbeOptions o, IReadOnlyDictionary<string, object?> environment,
        ProbeLayout layout, IReadOnlyList<Dictionary<string, object?>> results, string? abort)
    {
        var s = new StringBuilder();
        s.AppendLine("# X1 „nach vorn“ – Ergebnis " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        s.AppendLine();
        s.AppendLine("- Lauf: " + (o.DryRun ? "Trockenlauf (nichts gemessen, kein SendInput)" : "echter Lauf mit SendInput")
                     + (abort is null ? "" : $"; **abgebrochen:** {abort}"));
        s.AppendLine($"- Windows: {environment.GetValueOrDefault("os")}, Build {environment.GetValueOrDefault("build")}"
                     + $" ({environment.GetValueOrDefault("displayVersion")}); ForegroundLockTimeout"
                     + $" {environment.GetValueOrDefault("foregroundLockTimeoutMs")} ms");
        s.AppendLine($"- Bildschirme: {environment.GetValueOrDefault("screens")}; Haupt {layout.Main.Bounds}"
                     + (layout.Other is null ? "; kein zweiter" : $"; anderer {layout.Other.Bounds}"));
        s.AppendLine($"- Wartezeit vor Weg (a) im Weg „b+a“: {o.WaitMs} ms; Wiederholungen: {o.Repeat}; Fälle: {results.Count}");
        s.AppendLine("- Wege: „b+a“ = P-1 (AllowSetForegroundWindow + Code 1, nach der Wartezeit Weg a), „b“ = nur Weg (b),"
                     + " „a“ = nur Weg (a); Verzögerung bei „b+a“ und „b“ = so viel später reagiert das Ziel, bei „a“ = so"
                     + " viel später ruft der Sender Weg (a); „m“ = Mausbewegungen über dem Sender in dieser Zeit");
        s.AppendLine();
        s.AppendLine("| Lage | Verzögerung | Weg | Fälle | vorn (b) | vorn (a) | nicht vorn | Vorbedingung verfehlt | nicht gemessen | Lage danach ok | blinkt | ms bis vorn (Median b / a) |");
        s.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var group in results.GroupBy(r => (Str(r, "position"), Str(r, "delay"), Str(r, "way"))))
        {
            var list = group.ToList();
            var viaB = list.Where(r => Str(r, "result") == SenderRun.ViaB).ToList();
            var viaA = list.Where(r => Str(r, "result") == SenderRun.ViaA).ToList();
            var measured = list.Where(r => r.ContainsKey("positionOk")).ToList();
            s.AppendLine($"| {group.Key.Item1} | {group.Key.Item2} | {group.Key.Item3} | {list.Count} | {viaB.Count} | {viaA.Count}"
                         + $" | {list.Count(r => Str(r, "result") == SenderRun.NotFront)}"
                         + $" | {list.Count(r => Str(r, "result") == SenderRun.PreText)}"
                         + $" | {list.Count(r => Str(r, "result")?.StartsWith("nicht gemessen", StringComparison.Ordinal) == true || Str(r, "result") == SenderRun.OneScreenText)}"
                         + $" | {measured.Count(r => r["positionOk"] is true)} von {measured.Count}"
                         + $" | {list.Count(r => r.GetValueOrDefault("flashes") is int n && n > 0)}"
                         + $" | {Median(viaB)} / {Median(viaA)} |");
        }
        s.AppendLine();
        s.AppendLine("## Status");
        s.AppendLine();
        foreach (var g in results.GroupBy(r => Str(r, "result") ?? "?").OrderBy(g => g.Key, StringComparer.Ordinal))
            s.AppendLine($"- {g.Key}: {g.Count()}");
        File.WriteAllText(path, s.ToString(), new UTF8Encoding(false));
    }

    private static string? Str(IReadOnlyDictionary<string, object?> r, string key) => r.GetValueOrDefault(key) as string;

    private static string Median(List<Dictionary<string, object?>> list)
    {
        var values = list.Select(r => r.GetValueOrDefault("msToFront")).OfType<double>().OrderBy(v => v).ToList();
        if (values.Count == 0) return "–";
        var mid = values.Count / 2;
        var median = values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
        return median.ToString("0", CultureInfo.InvariantCulture);
    }
}
