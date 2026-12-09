// UrlPolicy.cs – Link-Regeln: welche Aktion ein Link auslöst (Browser, Datei, gesperrt), und die
//                Pfadregel für jeden Dateipfad aus Claudes Daten
// Stand: 2026-10-25
using System.Diagnostics.CodeAnalysis;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Was das Cockpit mit einem Link tut.</summary>
public enum LinkKind { Denied, Browser, File }

/// <summary>
/// Aktion für einen Link. <see cref="Target"/>: bei <see cref="LinkKind.Browser"/> die escapte Adresse
/// (<see cref="System.Uri.AbsoluteUri"/>), bei <see cref="LinkKind.File"/> der geprüfte Laufwerkspfad,
/// bei <see cref="LinkKind.Denied"/> null.
/// </summary>
public sealed record LinkAction(LinkKind Kind, string? Target);

public static class UrlPolicy
{
    private static readonly LinkAction DeniedAction = new(LinkKind.Denied, null);

    /// <summary>
    /// Ordnet einen Link ein: http, https, mailto → Browser; file: mit leerem Host und einem Pfad,
    /// der <see cref="CheckLocalPath"/> besteht → Datei; alles andere → gesperrt.
    /// </summary>
    public static LinkAction Classify(string? uri)
    {
        if (string.IsNullOrEmpty(uri) || !Uri.TryCreate(uri, UriKind.Absolute, out var u)) return DeniedAction;

        // Uri.TryCreate nimmt auch „C:\x“ und „\\server\x“ als file:-Adresse an. Ein Link muss deshalb
        // mit seinem Schema beginnen; ein Schema aus einem Buchstaben wäre ein Laufwerk.
        if (u.Scheme.Length < 2 || !uri.StartsWith(u.Scheme + ":", StringComparison.OrdinalIgnoreCase)) return DeniedAction;

        if (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeMailto)
            return new LinkAction(LinkKind.Browser, u.AbsoluteUri);

        if (u.Scheme == Uri.UriSchemeFile && u.Host.Length == 0 && !u.IsUnc && CheckLocalPath(u.LocalPath) is { } path)
            return new LinkAction(LinkKind.File, path);

        return DeniedAction;
    }

    /// <summary>
    /// Pfadregel: liefert den normalisierten Pfad oder null (gesperrt). Erlaubt sind nur absolute Pfade
    /// mit Laufwerksbuchstaben (<c>X:\…</c> oder <c>X:/…</c>, zugeordnete Netzlaufwerke eingeschlossen).
    /// Gesperrt sind UNC- und Gerätepfade, relative und laufwerksrelative Pfade und leere Eingaben, dazu jedes
    /// Ergebnis, das eine weitere Normalisierung noch ändert (kein Fixpunkt, etwa aus <c>C:\x\NUL\.</c>).
    /// Reine Zeichenkettenarbeit, ohne jeden Zugriff auf Dateisystem oder Netz; die Datei muss nicht existieren.
    /// </summary>
    public static string? CheckLocalPath(string? path)
    {
        // Die erste Prüfung schließt UNC (\\server, //server), Gerätepfade (\\?\, \\.\, \??\),
        // relative und laufwerksrelative Pfade (x\y, C:foo) aus, bevor irgendetwas anderes geschieht.
        if (!IsDriveRooted(path, allowForwardSlash: true)) return null;

        // „*“ ist in Windows-Dateinamen verboten und dient unten als Platzhalter für „~“.
        if (path.Contains('*')) return null;

        try
        {
            var full = Normalize(path);

            // Sicherung: Auch nach der Normalisierung muss ein Laufwerkspfad herauskommen.
            if (!IsDriveRooted(full, allowForwardSlash: false)) return null;

            // Fixpunkt: Win32 erkennt einen Gerätenamen nur am letzten Segment der Eingabe. „C:\x\NUL\.“ wird zu
            // „C:\x\NUL“, und erst die nächste Normalisierung – beim Öffnen (FileStream → GetFullPath → CreateFileW) –
            // macht \\.\NUL daraus. Ein Ergebnis, das dieselbe Normalisierung
            // noch ändert, ist deshalb gesperrt; gewöhnliche Pfade sind Fixpunkte.
            return string.Equals(Normalize(full), full, StringComparison.Ordinal) ? full : null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Path.GetFullPath ohne Auflösung von 8.3-Kurznamen: GetFullPathNameW selbst ist reine Zeichenkettenarbeit;
    /// .NET löst aber Kurznamen auf, sobald das Ergebnis ein „~“ enthält (Dateizugriff, siehe Kopf). Der Platzhalter
    /// „*“ verhindert das; die übrige Normalisierung (Trennzeichen, „.“, „..“, Punkte und Leerzeichen am Ende)
    /// behandelt „~“ und „*“ gleich. Die Eingabe enthält kein „*“ (vorher geprüft).
    /// </summary>
    private static string Normalize(string path) => Path.GetFullPath(path.Replace('~', '*')).Replace('*', '~');

    /// <summary><c>&lt;Buchstabe&gt;:</c> und ein Trennzeichen am Anfang.</summary>
    private static bool IsDriveRooted([NotNullWhen(true)] string? p, bool allowForwardSlash) =>
        p is { Length: >= 3 } && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || (allowForwardSlash && p[2] == '/'));
}
