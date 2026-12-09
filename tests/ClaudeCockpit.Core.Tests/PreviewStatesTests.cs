// PreviewStatesTests.cs – Zustände der Vorschau bei Lesefehlern und die
//                         Regel der Beobachtung offener Reiter
// Stand: 2026-12-06
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewStatesTests
{
    private int _directoryAsked;

    private (string State, string? Reason) Classify(Exception error, bool isDirectory = false) =>
        PreviewStates.OfReadError(error, () => { _directoryAsked++; return isDirectory; });

    [Fact]
    public void Zustände_und_Texte()
    {
        Assert.Equal(["ok", "missing", "denied", "error", "unsupported", "too-large"],
            [PreviewStates.Ok, PreviewStates.Missing, PreviewStates.Denied, PreviewStates.Error, PreviewStates.Unsupported, PreviewStates.TooLarge]);
        Assert.Equal("nicht lesbar", HostTexts.PreviewUnreadable);
    }

    [Fact]
    public void Fehlende_Datei_ist_missing()
    {
        Assert.Equal((PreviewStates.Missing, (string?)null), Classify(new FileNotFoundException()));
        Assert.Equal((PreviewStates.Missing, (string?)null), Classify(new DirectoryNotFoundException()));
        Assert.Equal((PreviewStates.Missing, (string?)null), Classify(new DriveNotFoundException()));
    }

    [Fact]
    public void Ordner_mit_Trenner_am_Ende_ist_ein_Ordner()
    {
        // „C:\proj\docs\“: File.OpenHandle meldet „nicht gefunden“
        // (gemessen im Prüfstand von Teil B), gemeint ist der Ordner.
        Assert.Equal((PreviewStates.Denied, HostTexts.PreviewFolder), Classify(new FileNotFoundException(), isDirectory: true));
        Assert.Equal((PreviewStates.Denied, HostTexts.PreviewFolder), Classify(new DirectoryNotFoundException(), isDirectory: true));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020))]   // ERROR_SHARING_VIOLATION
    [InlineData(unchecked((int)0x80070021))]   // ERROR_LOCK_VIOLATION
    public void Gesperrt_ist_error_und_wird_neu_gelesen(int hresult)   // vorübergehend
    {
        Assert.Equal((PreviewStates.Error, HostTexts.PreviewLocked), Classify(new IOException("x", hresult), isDirectory: true));
        Assert.Equal(0, _directoryAsked);
    }

    [Fact]
    public void Ordner_und_kein_Zugriff_sind_denied()
    {
        Assert.Equal((PreviewStates.Denied, HostTexts.PreviewFolder), Classify(new UnauthorizedAccessException(), isDirectory: true));
        Assert.Equal((PreviewStates.Denied, HostTexts.PreviewNoAccess), Classify(new UnauthorizedAccessException()));
        // Ein Ordner mit einem anderen Fehler (etwa „C:\proj\docs\“ mit Trenner am Ende) bleibt ein Ordner.
        Assert.Equal((PreviewStates.Denied, HostTexts.PreviewFolder), Classify(new IOException("x", unchecked((int)0x8007007B)), isDirectory: true));
        Assert.Equal(3, _directoryAsked);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070015))]   // ERROR_NOT_READY (Laufwerk nicht bereit)
    [InlineData(unchecked((int)0x80070780))]   // ERROR_CANT_ACCESS_FILE
    [InlineData(unchecked((int)0x80131620))]   // COR_E_IO ohne Win32-Code
    [InlineData(unchecked((int)0x00000020))]   // nur die unteren 16 Bit wie eine Sperre: keine Sperre
    public void Anderer_Lesefehler_ist_error_nicht_lesbar(int hresult)
    {
        Assert.Equal((PreviewStates.Error, HostTexts.PreviewUnreadable), Classify(new IOException("x", hresult)));
    }

    [Fact]
    public void Unerwartete_Ausnahme_ist_error_nicht_lesbar()
    {
        Assert.Equal((PreviewStates.Error, HostTexts.PreviewUnreadable), Classify(new PathTooLongException()));
        Assert.Equal((PreviewStates.Error, HostTexts.PreviewUnreadable), Classify(new InvalidOperationException()));
        Assert.Throws<ArgumentNullException>(() => PreviewStates.OfReadError(null!, () => false));
        Assert.Throws<ArgumentNullException>(() => PreviewStates.OfReadError(new IOException(), null!));
    }

    [Fact]
    public void Neu_lesen_bei_anderem_Stand_oder_nach_einem_Fehler()
    {
        var at = new DateTime(2026, 10, 25, 10, 0, 0, DateTimeKind.Utc);
        var stamp = new FileStamp(true, 100, at);
        FileStamp none = default;                                                       // fehlt oder ist ein Ordner
        Assert.Equal(new FileStamp(false, 0, default), none);
        Assert.False(PreviewStates.NeedsReread(stamp, stamp, PreviewStates.Ok));
        Assert.False(PreviewStates.NeedsReread(stamp, stamp, PreviewStates.Denied));    // Ordner, kein Zugriff, Endpfad
        Assert.False(PreviewStates.NeedsReread(none, none, PreviewStates.Missing));     // fehlt weiter: einmal missing
        Assert.False(PreviewStates.NeedsReread(none, none, PreviewStates.Denied));      // Ordner bleibt Ordner
        Assert.True(PreviewStates.NeedsReread(stamp, stamp with { Length = 101 }, PreviewStates.Ok));   // angehängt
        Assert.True(PreviewStates.NeedsReread(stamp, stamp with { LastWriteUtc = at.AddTicks(1) }, PreviewStates.Ok));
        Assert.True(PreviewStates.NeedsReread(stamp, none, PreviewStates.Ok));          // gelöscht → missing
        Assert.True(PreviewStates.NeedsReread(none, stamp, PreviewStates.Missing));     // wieder da → ok
        Assert.True(PreviewStates.NeedsReread(stamp, stamp, PreviewStates.Error));      // gesperrt: jedes Mal versuchen
        Assert.True(PreviewStates.NeedsReread(none, none, PreviewStates.Error));
        Assert.True(PreviewStates.NeedsReread(null, stamp, PreviewStates.Ok));          // noch kein Stand
    }

    [Fact]
    public void Gruende_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal((PreviewStates.Error, "locked by another program"), Classify(new IOException("x", unchecked((int)0x80070020))));
        Assert.Equal((PreviewStates.Denied, "no access"), Classify(new UnauthorizedAccessException()));
        Assert.Equal((PreviewStates.Denied, "a folder, not a file"), Classify(new FileNotFoundException(), isDirectory: true));
        Assert.Equal((PreviewStates.Error, "not readable"), Classify(new IOException("x", 1234)));
    }
}
