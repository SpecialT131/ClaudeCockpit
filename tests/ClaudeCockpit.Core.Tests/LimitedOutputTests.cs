// LimitedOutputTests.cs – Lesen der Werkzeugausgabe bis zur Bytegrenze (LimitedOutput, Teil des gemeinsamen Läufers
//                         ToolProcessRunner für git und das Claude-CLI)
// Zweck: den Überlauf, den git (32 MiB) und das Claude-CLI
//        (1 MiB) teilen, ohne Prozess prüfen. Zeitlimit und Startfehler brauchen einen Prozess; der Läufer liegt in App, für App gibt es kein Testprojekt.
// Stand: 2026-11-07
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class LimitedOutputTests
{
    private static byte[] Bytes(int n) => [.. Enumerable.Range(0, n).Select(i => (byte)i)];

    /// <summary>Liefert je Lesevorgang höchstens ein Byte (ein Rohr gibt oft weniger als einen Block).</summary>
    private sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public int Reads { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            return base.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);
        }
    }

    [Theory]
    [InlineData(0, 10, 4)]     // leer
    [InlineData(9, 10, 4)]     // unter der Grenze, letzter Block kurz
    [InlineData(10, 10, 4)]    // genau die Grenze ist erlaubt
    [InlineData(10, 10, 16)]   // Block größer als die ganze Ausgabe
    [InlineData(0, 0, 4)]      // Grenze 0, nichts gelesen
    public async Task Bis_zur_Grenze_alles(int length, int maxBytes, int bufferSize)
    {
        var data = Bytes(length);
        var overflows = 0;
        var result = await LimitedOutput.ReadAsync(new MemoryStream(data), maxBytes, bufferSize, () => overflows++);
        Assert.NotNull(result);
        Assert.Equal(data, result.ToArray());
        Assert.Equal(0, overflows);
    }

    [Fact]
    public async Task Ueber_der_Grenze_null_und_kein_Weiterlesen()
    {
        var source = new MemoryStream(Bytes(100));
        var overflows = 0;
        Assert.Null(await LimitedOutput.ReadAsync(source, 25, 10, () => overflows++));
        Assert.Equal(1, overflows);
        Assert.Equal(30, source.Position);   // der dritte Block hätte 25 überschritten; danach nichts mehr gelesen

        Assert.Null(await LimitedOutput.ReadAsync(new MemoryStream(Bytes(11)), 10, 4, () => overflows++));   // ein Byte zu viel
        Assert.Equal(2, overflows);
        Assert.Null(await LimitedOutput.ReadAsync(new MemoryStream(Bytes(1)), 0, 4, () => overflows++));     // Grenze 0
        Assert.Equal(3, overflows);
    }

    [Fact]
    public async Task Kurze_Lesevorgaenge_zaehlen_zusammen()
    {
        var data = Bytes(12);
        var trickle = new TrickleStream(data);
        var result = await LimitedOutput.ReadAsync(trickle, 12, 8, () => Assert.Fail("kein Überlauf"));
        Assert.Equal(data, result!.ToArray());
        Assert.Equal(13, trickle.Reads);   // 12 Bytes einzeln, dann das Ende

        var overflows = 0;
        var tooMuch = new TrickleStream(Bytes(12));
        Assert.Null(await LimitedOutput.ReadAsync(tooMuch, 11, 8, () => overflows++));
        Assert.Equal(1, overflows);
        Assert.Equal(12, tooMuch.Reads);   // das zwölfte Byte löst den Überlauf aus, danach kein Lesen mehr
    }

    [Fact]
    public async Task Fehler_des_Stroms_gehen_an_den_Aufrufer()
    {
        var closed = new MemoryStream(Bytes(4));
        closed.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => LimitedOutput.ReadAsync(closed, 10, 4, () => { }));
    }

    [Fact]
    public async Task Argumente_werden_geprueft()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => LimitedOutput.ReadAsync(null!, 10, 4, () => { }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => LimitedOutput.ReadAsync(new MemoryStream(), 10, 4, null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => LimitedOutput.ReadAsync(new MemoryStream(), -1, 4, () => { }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => LimitedOutput.ReadAsync(new MemoryStream(), 10, 0, () => { }));
    }
}
