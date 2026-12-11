// Stand: 2026-12-10
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverMarkTests
{
    [Fact]
    public void Marke_als_letzte_Zeile() =>
        Assert.Equal("0f1e2d3c-aaaa-4bbb-8ccc-000000000001",
            HandoverMark.Read("# Bericht\nText\n<!-- handover-complete: 0f1e2d3c-aaaa-4bbb-8ccc-000000000001 -->\n"));

    [Fact]
    public void CRLF_BOM_und_Leerzeilen_am_Ende() =>
        Assert.Equal("s-1", HandoverMark.Read("\uFEFF# Bericht\r\n<!-- handover-complete: s-1 -->  \r\n\r\n"));

    [Fact]
    public void BOM_vor_der_Marke_in_einer_Zeile() =>
        Assert.Equal("s-1", HandoverMark.Read("\uFEFF<!-- handover-complete: s-1 -->"));

    [Fact]
    public void Marke_nicht_zuletzt() =>
        Assert.Null(HandoverMark.Read("<!-- handover-complete: s-1 -->\nnoch Text\n"));

    [Fact]
    public void Platzhalter_passt_nie() =>
        Assert.Null(HandoverMark.Read("<!-- handover-complete: ‹Sitzungs-ID, nur beim Wechsel setzen› -->"));

    [Fact]
    public void Leerraum_am_Zeilenanfang_gilt_nicht() =>
        Assert.Null(HandoverMark.Read("Text\n  <!-- handover-complete: s-1 -->\n"));

    [Theory]
    [InlineData("<!--handover-complete:s-1-->")]
    [InlineData("<!-- HANDOVER-COMPLETE: s-1 -->")]
    public void Andere_Schreibweise_gilt_nicht(string line) => Assert.Null(HandoverMark.Read(line + "\n"));

    [Theory]
    [InlineData("")]
    [InlineData("\n\n  \n")]
    public void Leer_ist_null(string text) => Assert.Null(HandoverMark.Read(text));
}
