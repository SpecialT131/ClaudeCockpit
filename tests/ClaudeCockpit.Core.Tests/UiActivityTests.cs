// UiActivityTests.cs – „was tut der UI-Thread gerade“: Abschnitte, Verschachtelung, feste Namen (Hänger-Diagnose, 2026-12-01)
// Stand: 2026-12-01
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.Core.Tests;

public sealed class UiActivityTests : IDisposable
{
    public UiActivityTests() => UiActivity.BindToCurrentThread();

    public void Dispose() => UiActivity.Unbind();

    [Fact]
    public void Geschachtelt_kommt_der_aeussere_wieder()
    {
        Assert.Equal("ohne Abschnitt", UiActivity.Current);
        using (UiActivity.Enter("außen"))
        {
            Assert.Equal("außen", UiActivity.Current);
            using (UiActivity.Enter("innen"))
                Assert.Equal("innen", UiActivity.Current);
            Assert.Equal("außen", UiActivity.Current);
            UiActivity.Set("Teil 2");   // Taktmesser: ersetzt innerhalb des äußeren
            using (UiActivity.Enter("innen"))
                Assert.Equal("innen", UiActivity.Current);
            Assert.Equal("Teil 2", UiActivity.Current);
        }
        Assert.Equal("ohne Abschnitt", UiActivity.Current);
    }

    [Fact]
    public void Nach_einer_Ausnahme_gilt_wieder_der_aeussere()
    {
        Assert.Throws<InvalidOperationException>(new Action(Failing));
        Assert.Equal("ohne Abschnitt", UiActivity.Current);

        static void Failing()
        {
            using var section = UiActivity.Enter("innen");
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public void Andere_Threads_aendern_nichts()   // Toasts und Taskleiste könnten je auch aus dem Thread-Pool kommen
    {
        using var outer = UiActivity.Enter("UI");
        string? seen = null;
        var thread = new Thread(() =>
        {
            using (UiActivity.Enter("Pool"))
            {
                UiActivity.Set("Pool");
                seen = UiActivity.Current;
            }
        });
        thread.Start();
        thread.Join();
        Assert.Equal("UI", seen);
        Assert.Equal("UI", UiActivity.Current);
    }

    [Fact]
    public void Ohne_gebundenen_Thread_tut_es_nichts()
    {
        UiActivity.Unbind();
        using (UiActivity.Enter("x"))
            Assert.Equal("ohne Abschnitt", UiActivity.Current);
    }

    [Fact]
    public void Ein_Abschnitt_belegt_keinen_Speicher()
    {
        _ = UiSections.Message("open-link");
        _ = UiSections.Command(CentralCommand.Frame);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            using (UiActivity.Enter(UiSections.AgentTick))
            using (UiActivity.Enter(UiSections.Message("open-link")))
            using (UiActivity.Enter(UiSections.Command(CentralCommand.Frame)))
            {
            }
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Namen_der_Nachrichten_nur_feste_Typen()
    {
        Assert.Equal("Nachricht terminal-link-open", UiSections.Message("terminal-link-open"));
        Assert.Same(UiSections.Message("open-link"), UiSections.Message("open-link"));   // einmalig angelegt
        Assert.Equal("Nachricht log", UiSections.Message(WebMessageParser.TypeName(new LogMessage("info", "geheim"))));
        foreach (var bad in new[] { null, "", "LogMessage", "open link", "https://x", "a/b", "ä", new string('a', 41) })
            Assert.Equal(UiSections.PageMessage, UiSections.Message(bad));
    }

    [Fact]
    public void Namen_der_Befehle_sind_der_Code()
    {
        foreach (var command in Enum.GetValues<CentralCommand>())
        {
            Assert.Equal($"Befehl {(int)command}", UiSections.Command(command));
            Assert.Same(UiSections.Command(command), UiSections.Command(command));
        }
        Assert.Equal(UiSections.CentralCommand, UiSections.Command((CentralCommand)9999));
    }

    [Fact]
    public void Feste_Namen_sind_eindeutig_und_ohne_Platzhalter()
    {
        var names = typeof(UiSections).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        names.AddRange(Enum.GetValues<AgentTickPart>().Select(UiSections.TickPart));
        Assert.True(names.Count >= 20);
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.All(names, n => Assert.Matches(new Regex(@"^\p{L}[\p{L} .:\-]{2,50}$"), n));
    }
}
