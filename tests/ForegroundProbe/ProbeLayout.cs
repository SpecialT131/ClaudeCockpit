// ProbeLayout.cs – Nachrichten und Fensterlagen des Prüfprogramms X1 (ForegroundProbe)
// Stand: 2026-11-20
namespace ForegroundProbe;

internal static class ProbeMessages
{
    public const string CentralName = "ClaudeCockpit.Central.v1";
    public const string ControlName = "ClaudeCockpit.ForegroundProbe.v1";
    public const int CodeFront = 1;
    public const int ControlPing = 0;
    public const int ControlCase = 1;
    public const int ControlEnd = 2;

    /// <summary>lParam der Steuernachricht „Fall“: Fallnummer ab Bit 24, Lage in Bit 16–23, Verzögerung/10 in Bit 0–15.</summary>
    public static nint PackCase(int caseNo, ProbePosition position, int delayMs) =>
        (nint)(((long)caseNo << 24) | ((long)(int)position << 16) | (long)((delayMs / 10) & 0xFFFF));

    public static (int CaseNo, ProbePosition Position, int DelayMs) UnpackCase(nint lParam)
    {
        var v = (long)lParam;
        return ((int)(v >> 24), (ProbePosition)(int)((v >> 16) & 0xFF), (int)(v & 0xFFFF) * 10);
    }
}

internal sealed record ProbeLayout(ScreenInfo Main, ScreenInfo? Other, PixelRect Sender, PixelRect TargetNormal,
    PixelRect TargetCovered, PixelRect? TargetOther)
{
    /// <summary>Rand, um den das verdeckte Ziel innerhalb des Senders liegt (größer als der unsichtbare Rahmen).</summary>
    public const int CoverInset = 40;

    public static ProbeLayout Compute(IReadOnlyList<ScreenInfo> screens)
    {
        if (screens.Count == 0) throw new InvalidOperationException("Kein Bildschirm gefunden.");
        var main = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var other = screens.FirstOrDefault(s => s.Monitor != main.Monitor);
        var w = main.Work;
        var sender = new PixelRect(w.Left + w.Width * 5 / 100, w.Top + w.Height * 15 / 100,
            w.Left + w.Width * 40 / 100, w.Top + w.Height * 65 / 100);
        var normal = new PixelRect(w.Left + w.Width * 50 / 100, w.Top + w.Height * 15 / 100,
            w.Left + w.Width * 90 / 100, w.Top + w.Height * 65 / 100);
        PixelRect? onOther = null;
        if (other is not null)
        {
            var o = other.Work;
            onOther = new PixelRect(o.Left + o.Width * 20 / 100, o.Top + o.Height * 20 / 100,
                o.Left + o.Width * 80 / 100, o.Top + o.Height * 80 / 100);
        }
        return new ProbeLayout(main, other, sender, normal, sender.Inset(CoverInset), onOther);
    }

    /// <summary>Rechteck (normale Lage) des Ziels für eine Lage; null = auf diesem Rechner nicht herstellbar.</summary>
    public PixelRect? TargetRect(ProbePosition position) => position switch
    {
        ProbePosition.Covered => TargetCovered,
        ProbePosition.OtherScreen => TargetOther,
        _ => TargetNormal,
    };

    /// <summary>Bildschirm, auf dem das Ziel in dieser Lage liegen soll.</summary>
    public nint ExpectedMonitor(ProbePosition position) =>
        position == ProbePosition.OtherScreen && Other is not null ? Other.Monitor : Main.Monitor;

    public Dictionary<string, object?> Describe() => new()
    {
        ["main"] = new Dictionary<string, object?> { ["bounds"] = Main.Bounds.ToArray(), ["work"] = Main.Work.ToArray() },
        ["other"] = Other is null ? null
            : new Dictionary<string, object?> { ["bounds"] = Other.Bounds.ToArray(), ["work"] = Other.Work.ToArray() },
        ["sender"] = Sender.ToArray(),
        ["targetNormal"] = TargetNormal.ToArray(),
        ["targetCovered"] = TargetCovered.ToArray(),
        ["targetOther"] = TargetOther?.ToArray(),
    };
}
