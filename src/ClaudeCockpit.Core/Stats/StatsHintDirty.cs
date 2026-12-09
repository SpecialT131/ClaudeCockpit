// StatsHintDirty.cs – Merker „Fakten der Hinweise neu lesen“
// Zweck: Der Dienst „Statistik“ liest die Fakten (StatsStore.HintFacts) nur neu, wenn der Merker steht. Gesetzt: am Anfang, beim
//        Eintritt in den Bereich, nach einem Tageswechsel, nach jedem Durchgang mit gelesenen Bytes – auch einem abgebrochenen, er hat
//        Stücke committet – und nach jedem ohne Ergebnis (Fehler). Gelöscht erst nach gelungenem Lesen und gebautem Bericht (Clear):
//        Eine abgebrochene Gegenprobe lässt ihn stehen, ein späterer Durchgang ohne Bytes löscht ihn nicht. Die Gegenprobe an der Platte
//        läuft unabhängig davon nach jedem fertigen Durchgang.
// Stand: 2026-12-01
namespace ClaudeCockpit.Core.Stats;

public sealed class StatsHintDirty
{
    private DateOnly? _day;

    /// <summary>Die Fakten sind neu zu lesen; am Anfang true (noch nichts gelesen).</summary>
    public bool IsSet { get; private set; } = true;

    /// <summary>Eintritt in den Bereich „Statistik“.</summary>
    public void Entered() => IsSet = true;

    /// <summary>Tag der Gegenprobe (Ortszeit); ein anderer als beim letzten Mal setzt den Merker.</summary>
    public void Day(DateOnly day)
    {
        if (_day == day) return;
        _day = day;
        IsSet = true;
    }

    /// <summary>Ein Durchgang ist zu Ende: gelesene Bytes, null = ohne Ergebnis (Fehler).</summary>
    public void Ran(long? bytes)
    {
        if (bytes is null or > 0) IsSet = true;
    }

    /// <summary>Fakten gelesen und Bericht gebaut.</summary>
    public void Clear() => IsSet = false;
}
