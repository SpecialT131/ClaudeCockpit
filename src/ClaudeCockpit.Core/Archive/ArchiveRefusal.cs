// ArchiveRefusal.cs – eigene Verweigerungen des Archivs mit Code und Text
// Zweck: Heute entschied der Wortlaut, ob eine Ausnahme eine eigene Verweigerung ist (KnownRefusal verglich deutsche Sätze,
//        CombinePreviews verglich den Satz „Der Zeitraum muss vor heute enden.“) – unter Englisch brächte das den Ersatztext
//        und eine Fehlerzeile. Neu tragen Code und Text zusammen (ArchiveRefusal); Ausnahmen tragen sie als
//        ArchiveRefusalException. Entschieden wird nach dem Code, der Text entsteht beim Aufruf von Of aus
//        ArchiveTexts.Current in dem Prozess, der ihn zeigt, und lebt nur im Speicher. Nichts davon wird gespeichert.
// Stand: 2026-12-07
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Grund einer eigenen Verweigerung des Archivs (für die Anzeige freigegeben).</summary>
public enum ArchiveRefusalCode
{
    Future, Empty, IndexSpace, NotRunning, Busy, Unreachable, InvalidPath, PackedLater, OtherVersion, UnderClaudeFolder, UnderClaudeZip,
}

/// <summary>Eine Verweigerung: Code (maßgebend) und Text für die Anzeige.</summary>
public sealed record ArchiveRefusal(ArchiveRefusalCode Code, string Text);

public static class ArchiveRefusals
{
    /// <summary>Verweigerung mit dem Text der aktuellen Sprache; <paramref name="neededBytes"/> nur für
    /// <see cref="ArchiveRefusalCode.IndexSpace"/> (Datenbank plus Reserve).</summary>
    public static ArchiveRefusal Of(ArchiveRefusalCode code, long neededBytes = 0)
    {
        var t = ArchiveTexts.Current;
        var text = code switch
        {
            ArchiveRefusalCode.Future => t.FutureRefusal,
            ArchiveRefusalCode.Empty => t.EmptyRefusal,
            ArchiveRefusalCode.IndexSpace => t.IndexSpaceRefusal(neededBytes),
            ArchiveRefusalCode.NotRunning => t.NotRunningText,
            ArchiveRefusalCode.Busy => t.BusyText,
            ArchiveRefusalCode.Unreachable => t.UnreachableText,
            ArchiveRefusalCode.InvalidPath => t.InvalidPathText,
            ArchiveRefusalCode.PackedLater => t.PackedLaterText,
            ArchiveRefusalCode.OtherVersion => t.OtherVersionText,
            ArchiveRefusalCode.UnderClaudeFolder => t.UnderClaudeFolder,
            ArchiveRefusalCode.UnderClaudeZip => t.UnderClaudeZip,
            _ => throw new ArgumentOutOfRangeException(nameof(code), code, null),
        };
        return new ArchiveRefusal(code, text);
    }
}

/// <summary>Ausnahme einer eigenen Verweigerung; die Meldung ist der Text, der Code in <see cref="Refusal"/>.</summary>
public sealed class ArchiveRefusalException(ArchiveRefusal refusal) : InvalidOperationException(refusal.Text)
{
    public ArchiveRefusal Refusal { get; } = refusal;
}
