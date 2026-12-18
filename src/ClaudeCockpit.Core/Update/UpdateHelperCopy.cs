// UpdateHelperCopy.cs – Kopie des Hilfsprogramms nach updates\helper\
// Zweck: Die Kopie cockpit-update-‹v›.exe kann noch laufen (der Helfer zeigt am Ende eine
//        MessageBox, nachdem er den Mutex Updating freigegeben hat); ein Überschreiben scheiterte dann an der laufenden Datei
//        und eine zweite Installation derselben Version schlüge fehl. Ist das Ziel inhaltsgleich (Länge und SHA-256), wird nicht
//        kopiert. Sonst wird überschrieben wie bisher; ein Fehler dabei geht an den Aufrufer (UpdateInstallSequence rollt zurück).
// Stand: 2026-12-17
using System.Security.Cryptography;

namespace ClaudeCockpit.Core.Update;

public static class UpdateHelperCopy
{
    /// <summary>Legt den Zielordner an und kopiert <paramref name="source"/> nach <paramref name="target"/>, außer das Ziel
    /// ist inhaltsgleich (dann bleibt es, auch wenn es läuft). Liefert true, wenn kopiert wurde.</summary>
    public static bool EnsureCopy(string source, string target)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        ArgumentException.ThrowIfNullOrEmpty(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (SameContent(source, target)) return false;
        File.Copy(source, target, overwrite: true);
        return true;
    }

    private static bool SameContent(string source, string target)
    {
        try
        {
            var s = new FileInfo(source);
            var t = new FileInfo(target);
            if (!t.Exists || !s.Exists || s.Length != t.Length) return false;
            return Hash(source).AsSpan().SequenceEqual(Hash(target));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;   // nicht lesbar: der Kopierversuch entscheidet
        }
    }

    private static byte[] Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(stream);
    }
}
