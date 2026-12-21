// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Texts;

/// <summary>Hinweise der Übergabe-Routine an Claude in der aktuellen Sprache.</summary>
public abstract class HandoverTexts
{
    private static readonly HandoverTexts De = new HandoverTextsDe();
    private static readonly HandoverTexts En = new HandoverTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static HandoverTexts Current => UiText.Pick(De, En);

    /// <summary>Anfang jedes Hinweises.</summary>
    public abstract string Prefix { get; }

    /// <summary>Eingebaute Gliederung des Berichts (ohne Vorlage).</summary>
    public abstract string Outline { get; }

    /// <summary>Bitte um den Bericht (ab der Stufe <paramref name="level"/>), ausdrücklich ohne Fertig-Marke.</summary>
    public abstract string Report(int percent, int level, string path, string? template);

    /// <summary>Erinnerung, wenn im Zyklus noch kein Bericht der Sitzung liegt.</summary>
    public abstract string Remind(int percent, int level, string path);

    /// <summary>Wechselbitte; <paramref name="cockpitSwitches"/> true: das Cockpit wechselt selbst, sonst empfiehlt Claude den Wechsel.</summary>
    public abstract string Switch(int percent, int level, string path, string markLine, bool cockpitSwitches);

    /// <summary>Eine Zeile Erinnerung über der ersten Wechselstufe.</summary>
    public abstract string Line(int percent, string path, string markLine);

    /// <summary>Bitte um einen frischen Bericht nach einer automatischen Verdichtung.</summary>
    public abstract string Compact(string path, string? template);

    /// <summary>Zeiger auf den neuesten offenen Bericht nach <c>startup</c> und <c>clear</c>.</summary>
    public abstract string Pointer(string path, string writtenAt);

    /// <summary>Ordner „archive“ neben dem Bericht. Relativ zum Projekt stehen Pfade mit „/“, außerhalb absolut mit „\“; der letzte Trenner gilt auch für den Archivordner.</summary>
    protected static string ArchiveFolder(string path)
    {
        var i = path.LastIndexOfAny(['/', '\\']);
        return i < 0 ? "archive/" : path[..(i + 1)] + "archive" + path[i];
    }
}
