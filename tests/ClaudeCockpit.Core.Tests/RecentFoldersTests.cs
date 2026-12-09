// RecentFoldersTests.cs – Logik der gemeinsamen Ordnerliste „zuletzt geöffnet“ (RecentFolders)
// Zweck: Touch stellt den Ordner nach oben und ersetzt
//        denselben Ordner in anderer Schreibweise, höchstens 20 Einträge, Remove entfernt nur diesen Ordner,
//        Laufwerkswurzeln bleiben Wurzeln,
//        Pfade ohne Laufwerk bleiben unverändert, kaputtes, fremdes oder zu großes JSON (über 256 KiB) ergibt eine
//        leere Liste, einzelne unbrauchbare Einträge fallen weg, Zeitpunkte stehen als UTC-Text mit „Z“ (IsoTime) in
//        der Datei.
// Stand: 2026-11-09
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class RecentFoldersTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 9, 9, 0, 0, TimeSpan.Zero);

    private static RecentFolder F(string path, int minutes) => new(path, T0.AddMinutes(minutes));

    [Fact]
    public void Touch_stellt_den_Ordner_nach_oben()
    {
        IReadOnlyList<RecentFolder> list = [F(@"C:\a", 2), F(@"C:\b", 1), F(@"C:\c", 0)];
        var now = T0.AddMinutes(10);

        var result = RecentFolders.Touch(list, @"C:\c", now);

        Assert.Equal([new RecentFolder(@"C:\c", now), F(@"C:\a", 2), F(@"C:\b", 1)], result);
        Assert.Equal([F(@"C:\a", 2), F(@"C:\b", 1), F(@"C:\c", 0)], list);   // die Eingabe bleibt, wie sie war

        // Ein neuer Ordner kommt ebenfalls nach oben, die übrigen behalten ihre Reihenfolge.
        var added = RecentFolders.Touch(result, @"D:\neu", now.AddMinutes(1));
        Assert.Equal([@"D:\neu", @"C:\c", @"C:\a", @"C:\b"], added.Select(f => f.Path));
        Assert.Equal([new RecentFolder(@"C:\x", now)], RecentFolders.Touch([], @"C:\x", now));
    }

    [Fact]
    public void Touch_ersetzt_denselben_Ordner_in_anderer_Schreibweise()
    {
        IReadOnlyList<RecentFolder> list = [F(@"D:\anderer", 1), F(@"C:\projekt", 0)];
        var now = T0.AddMinutes(5);

        var result = RecentFolders.Touch(list, @"c:\Projekt\", now);

        // Ein Eintrag, Pfad in der neuen Schreibweise (ohne den Backslash am Ende), Zeit neu.
        Assert.Equal([new RecentFolder(@"c:\Projekt", now), F(@"D:\anderer", 1)], result);

        // Schrägstriche und „.“ am Ende sind derselbe Ordner.
        var again = RecentFolders.Touch(result, "C:/PROJEKT/.", now.AddMinutes(1));
        Assert.Equal([new RecentFolder(@"C:\PROJEKT", now.AddMinutes(1)), F(@"D:\anderer", 1)], again);
    }

    [Fact]
    public void Touch_kuerzt_auf_20()
    {
        Assert.Equal(20, RecentFolders.Max);
        var list = Enumerable.Range(0, RecentFolders.Max).Select(i => F($@"C:\ordner{i}", -i)).ToArray();   // ordner0 oben

        var result = RecentFolders.Touch(list, @"C:\neu", T0.AddMinutes(1));

        Assert.Equal(20, result.Count);
        Assert.Equal(new RecentFolder(@"C:\neu", T0.AddMinutes(1)), result[0]);
        Assert.Equal(list[..19], result.Skip(1));   // der unterste fällt weg

        // Ein Ordner, der schon in der Liste steht, verdrängt keinen anderen.
        var same = RecentFolders.Touch(list, @"C:\ordner19", T0.AddMinutes(1));
        Assert.Equal(20, same.Count);
        Assert.Equal(@"C:\ordner19", same[0].Path);
        Assert.Equal(list[..19], same.Skip(1));

        // Eine längere Liste (etwa von Hand verlängert) wird ebenfalls gekürzt.
        var longer = Enumerable.Range(0, 25).Select(i => F($@"C:\lang{i}", -i)).ToArray();
        Assert.Equal(20, RecentFolders.Touch(longer, @"C:\neu", T0).Count);
    }

    [Fact]
    public void Touch_wirft_bei_einem_Pfad_ohne_Laufwerk()
    {
        // Der Host trägt nur den absoluten Arbeitsordner aus dem Startplan ein; alles andere ist ein Programmfehler.
        Assert.Throws<ArgumentException>(() => RecentFolders.Touch([], "Projekt", T0));
        Assert.Throws<ArgumentException>(() => RecentFolders.Touch([], "", T0));
        Assert.Throws<ArgumentException>(() => RecentFolders.Touch([], @"C:Projekt", T0));   // laufwerksrelativ
        Assert.Throws<ArgumentException>(() => RecentFolders.Touch([], @"\Projekt", T0));    // ohne Laufwerk
        Assert.Throws<ArgumentNullException>(() => RecentFolders.Touch([], null!, T0));
        Assert.Throws<ArgumentNullException>(() => RecentFolders.Touch(null!, @"C:\a", T0));
    }

    [Fact]
    public void Remove_entfernt_nur_diesen_Ordner()
    {
        IReadOnlyList<RecentFolder> list = [F(@"C:\a", 3), F(@"C:\projekt", 2), F(@"C:\projekt2", 1), F(@"C:\b", 0)];

        Assert.Equal([F(@"C:\a", 3), F(@"C:\projekt2", 1), F(@"C:\b", 0)], RecentFolders.Remove(list, @"c:\PROJEKT\"));
        Assert.Equal(list, RecentFolders.Remove(list, @"C:\fehlt"));
        Assert.Equal(list, RecentFolders.Remove(list, "relativ"));
        Assert.Empty(RecentFolders.Remove([], @"C:\a"));
        Assert.Equal(4, list.Count);   // die Eingabe bleibt, wie sie war
    }

    [Fact]
    public void NormalizePath_behaelt_die_Wurzel()
    {
        Assert.Equal(@"C:\", RecentFolders.NormalizePath(@"C:\"));
        Assert.Equal(@"D:\", RecentFolders.NormalizePath("D:"));
        Assert.Equal(@"C:\x", RecentFolders.NormalizePath(@"C:\x\."));
        Assert.Equal(@"d:\", RecentFolders.NormalizePath("d:"));   // Schreibweise bleibt
        Assert.Equal(@"C:\", RecentFolders.NormalizePath("C:/"));
        Assert.Equal(@"C:\", RecentFolders.NormalizePath(@"C:\."));
        Assert.Equal(@"C:\x", RecentFolders.NormalizePath(@"C:\x\\"));
        Assert.Equal(@"C:\x\y", RecentFolders.NormalizePath("C:/x/y/"));
        Assert.Equal(@"C:\x", RecentFolders.NormalizePath(@"C:\x\y\.."));
        Assert.Equal(@"c:\Projekt", RecentFolders.NormalizePath(@"c:\Projekt\"));
        Assert.Equal(@"\\server\freigabe\ordner", RecentFolders.NormalizePath(@"\\server\freigabe\ordner\"));
    }

    [Fact]
    public void NormalizePath_nimmt_fuer_ein_Laufwerk_nicht_den_Arbeitsordner()
    {
        // Path.GetFullPath("F:") liefert den Arbeitsordner des Prozesses auf F:.
        // Der Testlauf steht in bin\…, also nicht in der Wurzel seines Laufwerks.
        var cwd = Environment.CurrentDirectory;
        if (cwd is [_, ':', ..])
            Assert.Equal(cwd[..2] + @"\", RecentFolders.NormalizePath(cwd[..2]));

        // Pfade ohne Laufwerk bleiben, wie sie sind (kein Arbeitsordner, keine Ausnahme).
        Assert.Equal("Projekt", RecentFolders.NormalizePath("Projekt"));
        Assert.Equal(@"C:Projekt", RecentFolders.NormalizePath(@"C:Projekt"));
        Assert.Equal(@"\Projekt", RecentFolders.NormalizePath(@"\Projekt"));
        Assert.Equal("", RecentFolders.NormalizePath(""));
        Assert.Equal("C:\\x\0", RecentFolders.NormalizePath("C:\\x\0"));   // ungültiges Zeichen: unverändert
        Assert.Throws<ArgumentNullException>(() => RecentFolders.NormalizePath(null!));
    }

    [Fact]
    public void SamePath_vergleicht_ohne_Gross_und_Kleinschreibung_und_Backslash_am_Ende()
    {
        Assert.True(RecentFolders.SamePath(@"c:\Projekt\", @"C:\projekt"));
        Assert.True(RecentFolders.SamePath("D:", @"d:\"));
        Assert.True(RecentFolders.SamePath(@"C:\x\.", "C:/X"));
        Assert.False(RecentFolders.SamePath(@"C:\projekt", @"C:\projekt2"));
        Assert.False(RecentFolders.SamePath(@"C:\", @"D:\"));
        Assert.Throws<ArgumentNullException>(() => RecentFolders.SamePath(null!, @"C:\"));
    }

    [Fact]
    public void FromJson_liefert_leer_bei_kaputtem_JSON()
    {
        Assert.Empty(RecentFolders.FromJson("{"));
        Assert.Empty(RecentFolders.FromJson("[1,2]"));
        Assert.Empty(RecentFolders.FromJson(null));
        Assert.Empty(RecentFolders.FromJson(""));
        Assert.Empty(RecentFolders.FromJson("\"text\""));
        Assert.Empty(RecentFolders.FromJson("""{"folders":5}"""));
        Assert.Empty(RecentFolders.FromJson("""{"ordner":[]}"""));
        Assert.Empty(RecentFolders.FromJson("{\"folders\":[{\"path\":\"C:\\\\a\uD800\"}]}"));   // einsames Ersatzzeichen

        // Über 256 KiB: leer, auch wenn das JSON gültig ist; genau 256 KiB werden gelesen.
        const string Prefix = """{"folders":[{"path":"C:\\a","lastUsed":"2026-11-09T09:00:00.000Z"}],"pad":""";
        string Sized(int length) => Prefix + "\"" + new string('x', length - Prefix.Length - 3) + "\"}";
        Assert.Equal([new RecentFolder(@"C:\a", T0)], RecentFolders.FromJson(Sized(256 * 1024)));
        Assert.Empty(RecentFolders.FromJson(Sized(256 * 1024 + 1)));
    }

    [Fact]
    public void FromJson_ueberspringt_unbrauchbare_Eintraege()
    {
        const string Json = """
            {"folders":[
              {"path":"C:\\gut\\","lastUsed":"2026-11-09T10:00:00.000+01:00"},
              {"path":"C:\\ohne-zeit"},
              {"path":"C:\\falsche-zeit","lastUsed":"gestern"},
              {"path":"C:\\zahl-als-zeit","lastUsed":5},
              {"path":5,"lastUsed":"2026-11-09T09:00:00.000Z"},
              {"lastUsed":"2026-11-09T09:00:00.000Z"},
              {"path":"relativ","lastUsed":"2026-11-09T09:00:00.000Z"},
              {"path":"","lastUsed":"2026-11-09T09:00:00.000Z"},
              {"path":"C:\\ersatz\ud800","lastUsed":"2026-11-09T09:00:00.000Z"},
              7,
              null,
              {"path":"c:\\GUT","lastUsed":"2026-11-09T08:00:00.000Z"},
              {"path":"D:","lastUsed":"2026-11-09T08:00:00.000Z","extra":true}
            ],"version":1}
            """;

        // Pfade normalisiert, derselbe Ordner nur einmal (der erste gilt), Reihenfolge der Datei.
        Assert.Equal([new RecentFolder(@"C:\gut", T0), new RecentFolder(@"D:\", T0.AddHours(-1))], RecentFolders.FromJson(Json));
    }

    [Fact]
    public void FromJson_liest_hoechstens_20()
    {
        var list = Enumerable.Range(0, 25).Select(i => F($@"C:\o{i}", -i)).ToArray();

        Assert.Equal(list[..20], RecentFolders.FromJson(RecentFolders.ToJson(list)));
    }

    [Fact]
    public void ToJson_FromJson_Rundreise()
    {
        var t = new DateTimeOffset(2026, 11, 9, 10, 15, 30, 123, TimeSpan.FromHours(1));
        IReadOnlyList<RecentFolder> list = [new(@"C:\Cockpit Prüfung", t), new(@"D:\", T0)];

        var json = RecentFolders.ToJson(list);

        // Format der Datei: Zeit in UTC mit Millisekunden und „Z“ (IsoTime), Umlaute lesbar, ohne Einrückung.
        Assert.Equal("""{"folders":[{"path":"C:\\Cockpit Prüfung","lastUsed":"2026-11-09T09:15:30.123Z"},{"path":"D:\\","lastUsed":"2026-11-09T09:00:00.000Z"}]}""",
                     json);
        var back = RecentFolders.FromJson(json);
        Assert.Equal(list, back);                                   // derselbe Zeitpunkt
        Assert.Equal(t.UtcDateTime, back[0].LastUsed.UtcDateTime);
        Assert.Equal("""{"folders":[]}""", RecentFolders.ToJson([]));
        Assert.Empty(RecentFolders.FromJson(RecentFolders.ToJson([])));
    }
}
