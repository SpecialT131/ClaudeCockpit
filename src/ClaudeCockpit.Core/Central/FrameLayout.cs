// FrameLayout.cs – Spaltenrechnung und Rechteckprüfung des Rahmens der Zentrale
// Zweck: reine Rechnung ohne Fenster: wie viele Spalten in einen Rahmen passen, die Spaltenrechtecke, ob ein Rahmen
//        auf einem Bildschirm liegt und groß genug ist, und die Kodierung eines Rechtecks im lParam der
//        Fensternachricht an die Cockpits.
// Stand: 2026-11-21
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ergebnis von <see cref="FrameLayout.Check"/>.</summary>
public enum FrameRectCheck { Ok, OffScreen, TooSmall }

/// <summary>Rechnung für den Rahmen der Zentrale.</summary>
public static class FrameLayout
{
    /// <summary>Mindestbreite einer Spalte in DIP.</summary>
    public const int ColumnMinDip = 700;

    /// <summary>Höchstzahl der Spalten.</summary>
    public const int MaxColumns = 3;

    /// <summary>Kleinste Breite eines Rahmens in DIP.</summary>
    public const int MinWidthDip = 600;

    /// <summary>Kleinste Höhe eines Rahmens in DIP.</summary>
    public const int MinHeightDip = 400;

    /// <summary>Wie viele Spalten (1 bis <see cref="MaxColumns"/>) von mindestens 700 DIP in den Rahmen passen.</summary>
    public static int MaxColumnsFor(PixelRect frame, double scale)
    {
        long width = (long)frame.Right - frame.Left;
        long per = AgentWindowPlacement.Scaled(ColumnMinDip, scale);
        long n = per > 0 ? width / per : 1;
        return (int)Math.Clamp(n, 1, MaxColumns);
    }

    /// <summary>Spaltenrechtecke: gleich breit, der Rest geht an die letzte, ohne Lücke; <paramref name="count"/> ≥ 1.</summary>
    public static IReadOnlyList<PixelRect> Columns(PixelRect frame, int count)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        int width = frame.Right - frame.Left, each = width / count;
        var list = new PixelRect[count];
        for (var i = 0; i < count; i++)
        {
            var left = frame.Left + i * each;
            var right = i == count - 1 ? frame.Right : left + each;
            list[i] = new PixelRect(left, frame.Top, right, frame.Bottom);
        }
        return list;
    }

    /// <summary>Prüft einen Rahmen: auf keinem Bildschirm sichtbar → <c>OffScreen</c>, sonst kleiner als 600 × 400 DIP
    /// (mal Faktor des Bildschirms mit dem größten Anteil) → <c>TooSmall</c>.</summary>
    public static FrameRectCheck Check(PixelRect rect, IReadOnlyList<ScreenInfo> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        var onScreen = false;
        foreach (var s in screens)
        {
            long w = Math.Min((long)rect.Right, s.Bounds.Right) - Math.Max(rect.Left, s.Bounds.Left);
            long h = Math.Min((long)rect.Bottom, s.Bounds.Bottom) - Math.Max(rect.Top, s.Bounds.Top);
            if (w >= WindowPlacement.MinVisiblePixels && h >= WindowPlacement.MinVisiblePixels) { onScreen = true; break; }
        }
        if (!onScreen) return FrameRectCheck.OffScreen;
        var scale = AgentWindowPlacement.Largest(screens, rect)?.Scale ?? 1.0;
        long width = (long)rect.Right - rect.Left, height = (long)rect.Bottom - rect.Top;
        return width < AgentWindowPlacement.Scaled(MinWidthDip, scale) || height < AgentWindowPlacement.Scaled(MinHeightDip, scale)
            ? FrameRectCheck.TooSmall
            : FrameRectCheck.Ok;
    }

    /// <summary>Kodiert links, oben, Breite und Höhe als vier Int16 in einen lParam (64 Bit).</summary>
    public static nint EncodeRect(PixelRect r)
    {
        long width = (long)r.Right - r.Left, height = (long)r.Bottom - r.Top;
        foreach (var v in new[] { (long)r.Left, r.Top, width, height })
            if (v < short.MinValue || v > short.MaxValue) throw new ArgumentOutOfRangeException(nameof(r));
        ulong bits = (ushort)(short)r.Left
            | ((ulong)(ushort)(short)r.Top << 16)
            | ((ulong)(ushort)(short)width << 32)
            | ((ulong)(ushort)(short)height << 48);
        return unchecked((nint)(long)bits);
    }

    /// <summary>Gegenstück zu <see cref="EncodeRect"/>; <c>false</c>, wenn Breite oder Höhe nicht größer als 0 sind.</summary>
    public static bool TryDecodeRect(nint lParam, out PixelRect r)
    {
        ulong bits = unchecked((ulong)(long)lParam);
        int left = (short)(bits & 0xFFFF), top = (short)((bits >> 16) & 0xFFFF);
        int width = (short)((bits >> 32) & 0xFFFF), height = (short)((bits >> 48) & 0xFFFF);
        if (width <= 0 || height <= 0) { r = default; return false; }
        r = new PixelRect(left, top, left + width, top + height);
        return true;
    }
}
