// WindowPlacement.cs – gespeicherte Position und Größe des Hauptfensters (%LOCALAPPDATA%\ClaudeCockpit\window.json)
// Stand: 2026-10-20
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Windowing;

/// <summary>Rechteck in Pixeln des Bildschirms (wie Win32 <c>RECT</c>: rechts und unten ausschließlich).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom);

/// <summary>Fensterposition: Rechteck des nicht maximierten Fensters und ob es maximiert war.</summary>
public sealed record WindowPlacement(int Left, int Top, int Width, int Height, bool Maximized)
{
    /// <summary>So viele Pixel muss das Fenster auf einem Bildschirm mindestens breit und hoch sichtbar sein.</summary>
    public const int MinVisiblePixels = 48;

    /// <summary>Größte gespeicherte Breite bzw. Höhe; größere Werte gelten als ungültig.</summary>
    public const int MaxSize = 100_000;

    /// <summary>Größter Abstand vom Ursprung; weiter entfernte Koordinaten gelten als ungültig.</summary>
    public const int MaxCoordinate = 1_000_000;

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Liegt das Rechteck auf mindestens einem der Bildschirme sichtbar?</summary>
    public bool IsOnAnyScreen(IEnumerable<PixelRect> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        long right = (long)Left + Width, bottom = (long)Top + Height;
        foreach (var s in screens)
        {
            var visibleWidth = Math.Min(right, s.Right) - Math.Max(Left, s.Left);
            var visibleHeight = Math.Min(bottom, s.Bottom) - Math.Max(Top, s.Top);
            if (visibleWidth >= MinVisiblePixels && visibleHeight >= MinVisiblePixels)
                return true;
        }
        return false;
    }

    /// <summary>Inhalt von <c>window.json</c>.</summary>
    public string ToJson() =>
        JsonSerializer.Serialize(new { left = Left, top = Top, width = Width, height = Height, maximized = Maximized }, Json.Web);

    /// <summary>Liest <c>window.json</c>; <c>null</c> bei jedem Fehler.</summary>
    public static WindowPlacement? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json, ReadOptions);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Int(root, "left") is not { } left || left is < -MaxCoordinate or > MaxCoordinate) return null;
            if (Int(root, "top") is not { } top || top is < -MaxCoordinate or > MaxCoordinate) return null;
            if (Int(root, "width") is not { } width || width < 1 || width > MaxSize) return null;
            if (Int(root, "height") is not { } height || height < 1 || height > MaxSize) return null;
            if (!root.TryGet("maximized", out var maximized)
                || maximized.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return null;
            return new WindowPlacement(left, top, width, height, maximized.GetBoolean());
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null; // ArgumentException: rohes einsames Ersatzzeichen im Text
        }
    }

    private static int? Int(JsonElement e, string name) =>
        e.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
}
