// OutputCoalescerTests.cs – Dekodieren und Bündeln der Terminal-Ausgabe (OutputCoalescer)
// Zweck: zustandsbehafteter UTF-8-Dekoder über Blockgrenzen, Stücke zu höchstens maxChars ohne
//        getrenntes Surrogatpaar, Meldung „war leer, ist jetzt nicht leer“ (auch unter Last mit dem Schalter
//        der Sitzungssteuerung), HasPending, ungültige Folgen über Blockgrenzen und Thread-Sicherheit.
// Stand: 2026-10-20
using System.Text;
using ClaudeCockpit.Core.Terminal;

namespace ClaudeCockpit.Core.Tests;

public sealed class OutputCoalescerTests
{
    [Fact]
    public void Umlaut_über_zwei_Blöcke_bleibt_heil()
    {
        var c = new OutputCoalescer();

        Assert.False(c.Append([0xC3]));
        Assert.True(c.Append([0xA4]));
        Assert.Equal("ä", c.Flush());
    }

    [Fact]
    public void Großer_Block_wird_in_Stücken_geliefert()
    {
        var c = new OutputCoalescer(maxChars: 4);
        c.Append("abcdefghij"u8);

        Assert.Equal("abcd", c.Flush());
        Assert.Equal("efgh", c.Flush());
        Assert.Equal("ij", c.Flush());
        Assert.Null(c.Flush());
    }

    [Fact]
    public void Meldet_nur_den_ersten_Block_bis_zum_Flush()
    {
        var c = new OutputCoalescer();

        Assert.True(c.Append("a"u8));
        Assert.False(c.Append("b"u8));
        Assert.Equal("ab", c.Flush());
        Assert.True(c.Append("c"u8));
    }

    [Fact]
    public async Task Append_von_mehreren_Threads_verliert_nichts()
    {
        const int writerCount = 4;
        const int appendsPerWriter = 10_000;
        const int maxChars = 64; // klein, damit der Flush-Thread oft nur einen Teil abholt
        var c = new OutputCoalescer(maxChars);
        var pieces = new List<string>();
        using var start = new ManualResetEventSlim(false);
        using var writersDone = new CountdownEvent(writerCount);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var writers = Enumerable.Range(0, writerCount).Select(_ => Task.Factory.StartNew(() =>
        {
            try
            {
                start.Wait(deadline.Token);
                for (var i = 0; i < appendsPerWriter; i++) c.Append("x"u8);
            }
            finally
            {
                writersDone.Signal();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var flusher = Task.Factory.StartNew(() =>
        {
            start.Wait(deadline.Token);
            while (!writersDone.IsSet && !deadline.IsCancellationRequested)
                if (c.Flush() is { } piece) pieces.Add(piece);
            // Alle Append-Aufrufe sind beendet (CountdownEvent): den Rest vollständig abholen.
            while (c.Flush() is { } rest) pieces.Add(rest);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        start.Set();
        await Task.WhenAll([.. writers, flusher]).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(writerCount * appendsPerWriter, pieces.Sum(p => p.Length));
        Assert.All(pieces, p => Assert.True(p.Length is > 0 and <= maxChars && p.All(ch => ch == 'x'), p));
        Assert.False(c.HasPending);
    }

    [Fact]
    public async Task Meldung_leer_zu_nicht_leer_geht_unter_Last_nicht_verloren()
    {
        // Ahmt den Schalter der Sitzungssteuerung nach: Liefert Append
        // true, wird der Schalter gesetzt und, wenn er frei war, ein Flush angefordert. Der Flush-Thread setzt ihn
        // zuerst zurück, holt höchstens zwei Stücke und fordert bei HasPending selbst nach. Anders als oben gibt es am
        // Ende kein Abholen ohne Anforderung: Ein verlorenes true ließe Text liegen.
        const int writerCount = 4;
        const int appendsPerWriter = 10_000;
        const int maxChars = 16;
        const int piecesPerFlush = 2;
        var c = new OutputCoalescer(maxChars);
        var flag = 0;
        var trueCount = 0;
        var received = 0;
        var nonEmptyFlushes = 0;
        using var requests = new SemaphoreSlim(0);
        using var start = new ManualResetEventSlim(false);
        using var writersDone = new CountdownEvent(writerCount);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        void RequestFlush()
        {
            if (Interlocked.Exchange(ref flag, 1) == 0) requests.Release();
        }

        var writers = Enumerable.Range(0, writerCount).Select(_ => Task.Factory.StartNew(() =>
        {
            try
            {
                start.Wait(deadline.Token);
                for (var i = 0; i < appendsPerWriter; i++)
                {
                    if (c.Append("x"u8))
                    {
                        Interlocked.Increment(ref trueCount);
                        RequestFlush();
                    }
                }
            }
            finally
            {
                writersDone.Signal();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();

        var flusher = Task.Factory.StartNew(() =>
        {
            start.Wait(deadline.Token);
            while (!deadline.IsCancellationRequested)
            {
                if (!requests.Wait(TimeSpan.FromMilliseconds(20)))
                {
                    // Keine Anforderung offen (eine Freigabe folgt immer erst auf das Setzen des Schalters) und niemand
                    // schreibt mehr: fertig.
                    if (writersDone.IsSet && Volatile.Read(ref flag) == 0) return;
                    continue;
                }
                Interlocked.Exchange(ref flag, 0); // zuerst zurücksetzen, dann leeren
                for (var i = 0; i < piecesPerFlush && c.Flush() is { } piece; i++)
                {
                    received += piece.Length;
                    nonEmptyFlushes++;
                }
                if (c.HasPending) RequestFlush();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        start.Set();
        await Task.WhenAll([.. writers, flusher]).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(c.HasPending, "Text liegt, ohne dass ein Flush angefordert ist (ein true ging verloren).");
        Assert.Equal(writerCount * appendsPerWriter, received);
        // Jedes true ist ein Wechsel leer → nicht leer; am Ende ist der Puffer leer, also leerte je Wechsel ein eigener
        // Flush mit Stück den Puffer wieder. Mehr true als solche Flushes hieße: true ohne Wechsel.
        Assert.InRange(trueCount, 1, nonEmptyFlushes);
    }

    [Fact]
    public void Surrogatpaar_wird_nicht_getrennt()
    {
        var c = new OutputCoalescer(maxChars: 2);
        c.Append("a😀"u8);

        Assert.Equal("a", c.Flush());
        Assert.Equal("😀", c.Flush());
        Assert.Null(c.Flush());
    }

    [Fact]
    public void Leeres_Flush_liefert_null()
    {
        var c = new OutputCoalescer();

        Assert.Null(c.Flush());
    }

    [Fact]
    public void HasPending_zeigt_den_Rest()
    {
        Assert.False(new OutputCoalescer().HasPending);

        var c = new OutputCoalescer(maxChars: 4);
        c.Append("abcdefghij"u8);
        Assert.True(c.HasPending);
        c.Flush();
        Assert.True(c.HasPending);
        c.Flush();
        Assert.True(c.HasPending);
        c.Flush();
        Assert.False(c.HasPending);

        var halfChar = new OutputCoalescer();
        halfChar.Append([0xC3]);
        Assert.False(halfChar.HasPending);
    }

    [Fact]
    public void Ungültige_Bytes_werden_Ersatzzeichen()
    {
        var c = new OutputCoalescer();

        Assert.True(c.Append([0xFF]));
        Assert.Equal("�", c.Flush());
    }

    [Theory]
    [InlineData("C3 41", "�A")]                 // Anfang eines Zweibyte-Zeichens, dann ASCII
    [InlineData("E2 82 41", "�A")]              // abgebrochenes Dreibyte-Zeichen (€ = E2 82 AC)
    [InlineData("F0 9F 98 41", "�A")]           // abgebrochenes Vierbyte-Zeichen (😀 = F0 9F 98 80)
    [InlineData("C3 C3 A4", "�ä")]              // abgebrochenes Zeichen, dann ein ganzes
    [InlineData("ED A0 80", "���")]   // kodiertes Surrogat (CESU-8) ist in UTF-8 ungültig
    [InlineData("C0 80", "��")]            // überlange Form
    [InlineData("80 41", "�A")]                 // Folgebyte ohne Anfang
    public void Ungültige_Folgen_über_Blockgrenzen_werden_Ersatzzeichen(string hex, string expected)
    {
        // Zählung (GetCharCount) und Schreibung (GetChars) müssen auch dann übereinstimmen, wenn das Ersatzzeichen erst
        // mit dem nächsten Block feststeht. Jede Teilung in zwei Blöcke und Byte für Byte ergeben dasselbe wie am Stück.
        var bytes = Convert.FromHexString(hex.Replace(" ", ""));
        Assert.Equal(expected, new UTF8Encoding(false).GetString(bytes));

        for (var split = 1; split < bytes.Length; split++)
        {
            var c = new OutputCoalescer();
            c.Append(bytes.AsSpan(0, split));
            c.Append(bytes.AsSpan(split));
            Assert.Equal(expected, FlushAll(c));
        }

        var bytewise = new OutputCoalescer();
        foreach (var b in bytes) bytewise.Append([b]);
        Assert.Equal(expected, FlushAll(bytewise));
    }

    private static string FlushAll(OutputCoalescer c)
    {
        var text = new StringBuilder();
        while (c.Flush() is { } piece) text.Append(piece);
        return text.ToString();
    }

    // ---- zusätzlich zum Auftrag (Vertrag aus dem Auftrag, siehe task-4-notes.md) ----

    [Fact]
    public void Nach_teilweisem_Flush_meldet_Append_nicht_erneut()
    {
        var c = new OutputCoalescer(maxChars: 2);
        c.Append("abc"u8);

        Assert.Equal("ab", c.Flush());
        Assert.False(c.Append("d"u8));
        Assert.Equal("cd", c.Flush());
        Assert.Null(c.Flush());
        Assert.True(c.Append("e"u8));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Zu_kleines_maxChars_wird_abgelehnt(int maxChars)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OutputCoalescer(maxChars));
    }

    [Theory]
    [InlineData(2)]    // Rückstau wächst: Feld wird vergrößert
    [InlineData(5)]
    [InlineData(16)]   // Flush hält knapp mit: Rest wird an den Anfang gerückt
    [InlineData(4096)] // jeder Flush leert alles
    public void Zufällige_Blöcke_und_Flushes_ergeben_den_Text(int maxChars)
    {
        // Fester Startwert: jeder Lauf trennt an denselben Stellen (auch mitten in ä, € und 😀).
        // Ein Block hat 1 bis 39 Bytes, im Mittel 20; bei diesem Text (16 Bytes je 11 UTF-16-Zeichen) sind das im
        // Mittel knapp 14 Zeichen. Je Block kommt im Mittel ein Flush.
        var random = new Random(20261020);
        var text = string.Concat(Enumerable.Range(0, 3000).Select(i => (i % 6) switch
        {
            0 => "a",
            1 => "ä",
            2 => "😀",
            3 => "€",
            4 => "\u001b[0m",
            _ => "\r\n",
        }));
        var bytes = Encoding.UTF8.GetBytes(text);
        var c = new OutputCoalescer(maxChars);
        var received = new StringBuilder();

        void Take(string piece)
        {
            Assert.InRange(piece.Length, 1, maxChars);
            Assert.False(char.IsHighSurrogate(piece[^1]), "Stück endet mit einem hohen Surrogat");
            Assert.False(char.IsLowSurrogate(piece[0]), "Stück beginnt mit einem tiefen Surrogat");
            received.Append(piece);
        }

        for (var position = 0; position < bytes.Length;)
        {
            var length = Math.Min(random.Next(1, 40), bytes.Length - position);
            c.Append(bytes.AsSpan(position, length));
            position += length;
            for (var flushes = random.Next(0, 3); flushes > 0 && c.Flush() is { } piece; flushes--) Take(piece);
        }
        while (c.Flush() is { } rest) Take(rest);

        Assert.Equal(text, received.ToString());
        Assert.False(c.HasPending);
    }
}
