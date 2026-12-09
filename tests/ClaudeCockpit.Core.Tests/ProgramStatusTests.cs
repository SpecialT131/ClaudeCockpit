// ProgramStatusTests.cs – Parser für Claudes Statusmeldungen über OSC 7501 (ProgramStatus.Parse)
// Stand: 2026-11-02
using System.Text;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Tests;

public sealed class ProgramStatusTests
{
    private static string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    private static string B64(params byte[] bytes) => Convert.ToBase64String(bytes);

    [Fact]
    public void Idle_working_done()
    {
        Assert.Equal(new ProgramStatus(ProgramState.Idle, null, null, false, null),
                     ProgramStatus.Parse("state=idle:app=claude-code"));
        Assert.Equal(new ProgramStatus(ProgramState.Working, null, null, false, "Printing the word e1probe"),
                     ProgramStatus.Parse("state=working:app=claude-code:msg=" + B64("Printing the word e1probe")));
        Assert.Equal(new ProgramStatus(ProgramState.Done, null, null, false, null), ProgramStatus.Parse("state=done"));
        Assert.Equal(new ProgramStatus(ProgramState.Error, null, null, false, "API Error: Rate limit reached"),
                     ProgramStatus.Parse("state=error:app=claude-code:msg=" + B64("API Error: Rate limit reached")));
        Assert.Equal(new ProgramStatus(ProgramState.Clear, null, null, false, null), ProgramStatus.Parse("state=clear"));
    }

    [Fact]
    public void Blocked_mit_kind_und_msg()
    {
        Assert.Equal(new ProgramStatus(ProgramState.Blocked, "permission", null, false, "approve Write: x"),
                     ProgramStatus.Parse("state=blocked:app=claude-code:kind=permission:msg=YXBwcm92ZSBXcml0ZTogeA=="));
        Assert.Equal("question", ProgramStatus.Parse("state=blocked:app=claude-code:kind=question")?.Kind);
        Assert.Equal("auth", ProgramStatus.Parse("state=blocked:app=claude-code:kind=auth")?.Kind);

        // Ohne kind („dialog open“) oder mit unbekanntem bzw. anders geschriebenem kind: Meldung gilt, Kind null.
        foreach (var data in new[] { "state=blocked:app=claude-code", "state=blocked:kind=telepathy", "state=blocked:kind=Permission",
                                     "state=blocked:kind=" })
        {
            var status = ProgramStatus.Parse(data);
            Assert.NotNull(status);
            Assert.Equal(ProgramState.Blocked, status.State);
            Assert.Null(status.Kind);
        }

        // Base64 ohne Auffüllung (wie decodeBase64Utf8 in osc.js); ungültiges Base64 oder UTF-8 lässt nur Message leer.
        Assert.Equal("approve Write: x", ProgramStatus.Parse("state=blocked:msg=YXBwcm92ZSBXcml0ZTogeA")?.Message);
        Assert.Equal("a", ProgramStatus.Parse("state=blocked:msg=YQ")?.Message);
        foreach (var bad in new[] { "!!!!", "Y", "YQ=x", B64(0xC3, 0x28), B64(0xFF), B64(0xED, 0xA0, 0x80) })
        {
            var status = ProgramStatus.Parse("state=blocked:app=claude-code:kind=permission:msg=" + bad);
            Assert.Equal(new ProgramStatus(ProgramState.Blocked, "permission", null, false, null), status);
        }
    }

    [Fact]
    public void Progress_nur_0_bis_100()
    {
        Assert.Equal(42, ProgramStatus.Parse("state=working:app=claude-code:progress=42")?.Progress);
        Assert.Equal(0, ProgramStatus.Parse("state=working:progress=0")?.Progress);
        Assert.Equal(100, ProgramStatus.Parse("state=working:progress=100")?.Progress);

        foreach (var bad in new[] { "101", "-1", "x", "", "+5", " 5", "5 ", "4.5", "1e2", "99999999999999999999" })
        {
            var status = ProgramStatus.Parse("state=working:app=claude-code:progress=" + bad);
            Assert.NotNull(status);
            Assert.Equal(ProgramState.Working, status.State);
            Assert.Null(status.Progress);
        }
    }

    [Fact]
    public void Meldung_mit_id_hat_HasId()
    {
        Assert.Equal(new ProgramStatus(ProgramState.Working, null, null, true, null),
                     ProgramStatus.Parse("state=working:app=claude-code:id=bg/a1:title=" + B64("Tests laufen lassen")));
        Assert.True(ProgramStatus.Parse("state=blocked:app=claude-code:id=bg/a1:kind=permission")?.HasId);
        Assert.True(ProgramStatus.Parse("state=clear:id=bg/a1")?.HasId);
        Assert.True(ProgramStatus.Parse("state=clear:id=")?.HasId);
        Assert.False(ProgramStatus.Parse("state=working:app=claude-code")?.HasId);
    }

    [Fact]
    public void Unbekannter_Zustand_und_ohne_state_ist_null()
    {
        foreach (var data in new[]
                 {
                     "state=sleeping:app=claude-code", "state=IDLE", "state=Idle", "state=", "state", "state =idle", "state= idle",
                     "state=idle ", "app=claude-code", "app=claude-code:msg=" + B64("hallo"), "id=bg/a1:kind=permission", "",
                     ":", "?", "? : states=idle,working,done,blocked,error : kinds=permission,question,auth", "=idle",
                 })
            Assert.Null(ProgramStatus.Parse(data));
        Assert.Null(ProgramStatus.Parse(null));
    }

    [Fact]
    public void Zu_lange_Meldung_wird_verworfen()
    {
        const string head = "state=idle:app=claude-code:title=";
        var longest = head + new string('A', 4096 - head.Length);
        Assert.Equal(4096, longest.Length);

        Assert.Equal(ProgramState.Idle, ProgramStatus.Parse(longest)?.State);
        Assert.Null(ProgramStatus.Parse(longest + "A"));
        Assert.Null(ProgramStatus.Parse("state=working:msg=" + new string('Q', 5000)));
    }

    [Fact]
    public void Msg_mit_Steuerzeichen_bereinigt()
    {
        // ESC, BEL und C1 (CSI) fallen weg, Zeilenumbruch und Tabulator werden zu einem Leerzeichen.
        var text = "Läuft\e[31m rot\a\nweiter\tdanach" + (char)0x9B + "2J";
        Assert.Equal("Läuft[31m rot weiter danach2J", ProgramStatus.Parse("state=working:msg=" + B64(text))?.Message);

        var cut = ProgramStatus.Parse("state=working:msg=" + B64(new string('x', 300)))?.Message;
        Assert.NotNull(cut);
        Assert.Equal(200, cut.Length);
        Assert.Equal(new string('x', 199) + "…", cut);
        Assert.Equal(new string('ä', 200), ProgramStatus.Parse("state=working:msg=" + B64(new string('ä', 200)))?.Message);

        // Nichts übrig (nur Steuerzeichen oder leer) → Message null; die Meldung gilt weiter.
        Assert.Equal(new ProgramStatus(ProgramState.Working, null, null, false, null),
                     ProgramStatus.Parse("state=working:msg=" + B64("\e\a\r\n")));
        Assert.Equal(new ProgramStatus(ProgramState.Working, null, null, false, null), ProgramStatus.Parse("state=working:msg="));
    }

    [Fact]
    public void Doppelte_Schlüssel_der_erste_gilt_unbekannte_übergangen()
    {
        Assert.Equal(ProgramState.Working, ProgramStatus.Parse("state=working:state=idle")?.State);
        Assert.Null(ProgramStatus.Parse("state=sleeping:state=idle"));
        Assert.Equal("erst", ProgramStatus.Parse("state=working:msg=" + B64("erst") + ":msg=" + B64("dann"))?.Message);
        Assert.Null(ProgramStatus.Parse("state=working:progress=x:progress=50")?.Progress);
        Assert.Equal("question", ProgramStatus.Parse("state=blocked:kind=question:kind=auth")?.Kind);

        // Felder ohne „=“, leere Felder, leere Schlüssel und unbekannte Schlüssel stören nicht.
        Assert.Equal(new ProgramStatus(ProgramState.Done, null, 7, false, null),
                     ProgramStatus.Parse("::app=claude-code:nokey:=x:foo=bar:STATE=idle:state=done:title=:progress=7:"));
    }
}
