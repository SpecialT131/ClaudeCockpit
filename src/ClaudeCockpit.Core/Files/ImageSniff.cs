// ImageSniff.cs – Bildformat an den ersten Bytes für die Bilder der Markdown-Vorschau (PNG, JPEG, GIF, WebP) und die
//                 Grenze je Bild
// Zweck: Der Host liest ein Bild aus dem Arbeitsordner
//        (Regel 13.6, PreviewService.RequestImage, Teil B) und schickt es nur, wenn seine ersten Bytes eines der vier
//        Formate zeigen; die Seite macht daraus eine Blob-URL. Rein, ohne Dateisystem.
// Stand: 2026-10-25
namespace ClaudeCockpit.Core.Files;

public static class ImageSniff
{
    /// <summary>Höchstens so groß darf ein Bild der Vorschau sein; darüber „too-large“.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>So viele Bytes vom Dateianfang braucht <see cref="MimeOf"/> höchstens (WebP: „RIFF“ + 4 + „WEBP“).</summary>
    public const int HeadBytes = 12;

    /// <summary>
    /// MIME-Typ nach den ersten Bytes: <c>image/png</c>, <c>image/jpeg</c>, <c>image/gif</c>,
    /// <c>image/webp</c>; sonst (auch SVG, BMP, leer, zu kurz) null.
    /// </summary>
    public static string? MimeOf(ReadOnlySpan<byte> head) => head switch
    {
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, 0x38, 0x37 or 0x39, 0x61, ..] => "image/gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };
}
