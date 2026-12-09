// BadgeRenderer.cs – zeichnet das Abzeichen der Taskleiste (BadgeModel) als Bild für TaskbarItemInfo.Overlay
// Zweck: grau/grün/gelb als Kreis mit der Zahl der laufenden
//        Agenten, ohne Agenten ein kleinerer Punkt ohne Zahl. TaskbarState setzt das Bild auf Haupt- und Agentenfenster.
// Stand: 2026-11-26
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal static class BadgeRenderer
{
    private const double SizeDip = 16;
    private const double DotDiameterDip = 10;
    private const double DigitFontDip = 11;   // „1“–„9“
    private const double WideFontDip = 9;     // „9+“
    private const double LineDip = 1;         // Rand des gelben Abzeichens
    private const double MinFontDip = 6;
    private const double MaxInkWidthDip = 13; // passt in den Kreis (Sehne auf Höhe der Ziffern ≈ 14,7 DIP)

    private static readonly Brush GrayFill = Frozen(Color.FromRgb(0x8A, 0x8F, 0x98));
    private static readonly Brush GreenFill = Frozen(Color.FromRgb(0x2F, 0x9E, 0x44));
    private static readonly Brush YellowFill = Frozen(ColorOf(CockpitPalette.Dark.Badge));
    private static readonly Pen YellowLine = FrozenPen(ColorOf(CockpitPalette.Dark.BadgeLine));
    private static readonly Brush LightText = Frozen(Colors.White);
    private static readonly Brush DarkText = Frozen(ColorOf(CockpitPalette.Dark.OnBadge));
    private static readonly Typeface BoldFont =
        new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    /// <summary>Bild des Abzeichens mit 16 × <paramref name="scale"/> Pixeln bei 96 dpi, eingefroren (ungültige Skalierung
    /// gilt wie 1).</summary>
    public static ImageSource Render(BadgeModel model, double scale)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!double.IsFinite(scale) || scale <= 0)
            scale = 1;
        var pixels = Math.Max(1, (int)Math.Round(SizeDip * scale));
        var factor = pixels / SizeDip; // füllt die Pixelfläche genau
        var center = new Point(SizeDip / 2, SizeDip / 2);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(factor, factor));
            var fill = model.Color switch
            {
                BadgeColor.Yellow => YellowFill,
                BadgeColor.Green => GreenFill,
                _ => GrayFill,
            };
            var pen = model.Color == BadgeColor.Yellow ? YellowLine : null;
            if (model.Text is null)
            {
                dc.DrawEllipse(fill, pen, center, DotDiameterDip / 2 - (pen is null ? 0 : LineDip / 2), DotDiameterDip / 2 - (pen is null ? 0 : LineDip / 2));
            }
            else
            {
                dc.DrawEllipse(fill, pen, center, SizeDip / 2 - LineDip / 2, SizeDip / 2 - LineDip / 2);
                var ink = TextInk(model.Text, factor);
                var bounds = ink.Bounds;
                if (!bounds.IsEmpty)
                {
                    // Versatz auf ganze Pixel runden: sonst verschwimmen die Ziffern über zwei Pixelreihen.
                    var dx = Math.Round((center.X - (bounds.Left + bounds.Width / 2)) * factor) / factor;
                    var dy = Math.Round((center.Y - (bounds.Top + bounds.Height / 2)) * factor) / factor;
                    dc.PushTransform(new TranslateTransform(dx, dy));
                    dc.DrawGeometry(model.Color == BadgeColor.Yellow ? DarkText : LightText, null, ink);
                    dc.Pop();
                }
            }
            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Umriss der Glyphen in DIP; zu breite Texte (fremde Ersatzschrift) werden kleiner gesetzt, bis sie passen.
    private static Geometry TextInk(string text, double pixelsPerDip)
    {
        var size = text.Length == 1 ? DigitFontDip : WideFontDip;
        while (true)
        {
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BoldFont, size,
                                              LightText, pixelsPerDip);
            var ink = formatted.BuildGeometry(new Point(0, 0));
            if (ink.Bounds.IsEmpty || ink.Bounds.Width <= MaxInkWidthDip || size <= MinFontDip)
                return ink;
            size -= 0.5;
        }
    }

    private static Color ColorOf(string hex)
    {
        var (r, g, b) = CentralPalette.Rgb(hex);
        return Color.FromRgb(r, g, b);
    }

    private static Pen FrozenPen(Color color)
    {
        var pen = new Pen(Frozen(color), LineDip);
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
