// ClipboardAccess.cs – Zwischenablage für clipboard-write (Kopieren, OSC 52) und paste-request (Einfügen)
// Stand: 2026-11-20
using System.Runtime.InteropServices;
using System.Windows;
using ClaudeCockpit.App.Logging;

namespace ClaudeCockpit.App.Platform;

/// <summary>Was die Zwischenablage zum Einfügen hergibt: Text (auch der Pfad einer kopierten Datei) oder nur ein Bild oder nichts.</summary>
internal readonly record struct ClipboardContent(string? Text, bool HasImage);

internal static class ClipboardAccess
{
    /// <summary>Legt <paramref name="text"/> als Text in die Zwischenablage; leerer Text wird übergangen. true = gelegt.</summary>
    public static bool SetText(string text, FileLog log)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException ex)
        {
            log.Warn($"Zwischenablage belegt, Text nicht kopiert ({text.Length} Zeichen, HRESULT 0x{ex.ErrorCode:X8}).");
            return false;
        }
    }

    /// <summary>Liest die Zwischenablage zum Einfügen.</summary>
    public static ClipboardContent Read(FileLog log)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (text.Length > 0)
                    return new ClipboardContent(text, false);
            }
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count > 0 && !string.IsNullOrEmpty(files[0]))
                    return new ClipboardContent(files[0], false);
            }
            return new ClipboardContent(null, Clipboard.ContainsImage());
        }
        catch (ExternalException ex)
        {
            log.Warn($"Zwischenablage belegt, nichts eingefügt (HRESULT 0x{ex.ErrorCode:X8}).");
            return new ClipboardContent(null, false);
        }
    }
}
