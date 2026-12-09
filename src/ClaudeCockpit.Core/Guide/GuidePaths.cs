// GuidePaths.cs – Pfad von guide.json
// Zweck: Standardort %LOCALAPPDATA%\ClaudeCockpit\guide.json (wie window.json) oder, nur für Rauchtests, der Ordner der
//        Prüf-Option --cockpit-guide-data (dann ‹ordner›\guide.json). Rein, ohne Dateizugriff.
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.Guide;

/// <summary>Pfad der Datei mit dem Zustand der Anleitung („gesehen“, Entscheidung Bestand/neu, Angebot).</summary>
public static class GuidePaths
{
    /// <summary>Dateiname im Ordner des Cockpits bzw. im Ordner der Prüf-Option.</summary>
    public const string FileName = "guide.json";

    /// <summary>Name der Lagedatei des Hauptfensters (<c>WindowPlacementStore</c>); ihr Alter gilt als zweiter Beleg für „Bestand“.</summary>
    public const string WindowFileName = "window.json";

    /// <summary><c>window.json</c> im Ordner von <paramref name="guideFile"/> (Standardort: neben <c>guide.json</c> unter <c>%LOCALAPPDATA%\ClaudeCockpit</c>;
    /// mit der Prüf-Option der Prüf-Ordner, nie die echte Datei). Rein, ohne Dateizugriff.</summary>
    public static string WindowFile(string guideFile) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(guideFile)) ?? "", WindowFileName);

    /// <summary><paramref name="localAppData"/> = <c>%LOCALAPPDATA%</c>; <paramref name="guideData"/> = Wert von
    /// <c>--cockpit-guide-data</c> (null = Standardort).</summary>
    public static string File(string localAppData, string? guideData) =>
        guideData is null
            ? Path.Combine(localAppData, "ClaudeCockpit", FileName)
            : Path.Combine(guideData, FileName);
}
