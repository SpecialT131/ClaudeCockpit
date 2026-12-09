// FileErrorsTests.cs – eine Regel für „gesperrt“ und „kein Zugriff“ (FileErrors), genutzt von der Vorschau
//                     (PreviewStates.OfReadError) und den Gründen zu config.json (ConfigStore.ReadErrorReason)
// Zweck: Sperrverletzung nur als IOException mit HRESULT 0x80070020/0x80070021 (Win32-Fehler 32/33
//        in der Facility Win32); vorher prüfte ConfigStore nur die unteren 16 Bit.
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class FileErrorsTests
{
    [Theory]
    [InlineData(unchecked((int)0x80070020), true)]    // ERROR_SHARING_VIOLATION (32)
    [InlineData(unchecked((int)0x80070021), true)]    // ERROR_LOCK_VIOLATION (33)
    [InlineData(unchecked((int)0x80030020), false)]   // STG_E_SHAREVIOLATION: andere Facility
    [InlineData(unchecked((int)0x80030021), false)]   // STG_E_LOCKVIOLATION: andere Facility
    [InlineData(unchecked((int)0x00000020), false)]   // nur die unteren 16 Bit
    [InlineData(unchecked((int)0x80070005), false)]   // ERROR_ACCESS_DENIED als IOException: weder gesperrt noch „kein Zugriff“
    [InlineData(unchecked((int)0x80131620), false)]   // COR_E_IO
    public void Gesperrt_nur_bei_Win32_32_und_33(int hresult, bool locked)
    {
        var error = new IOException("x", hresult);
        Assert.Equal(locked, FileErrors.IsLocked(error));
        Assert.False(FileErrors.IsNoAccess(error));
    }

    [Fact]
    public void Kein_Zugriff_und_andere_Ausnahmen()
    {
        Assert.True(FileErrors.IsNoAccess(new UnauthorizedAccessException()));
        Assert.False(FileErrors.IsLocked(new UnauthorizedAccessException()));
        Assert.False(FileErrors.IsLocked(new FileNotFoundException()));
        Assert.False(FileErrors.IsNoAccess(new FileNotFoundException()));
        Assert.False(FileErrors.IsLocked(new InvalidOperationException()));
        Assert.Throws<ArgumentNullException>(() => FileErrors.IsLocked(null!));
        Assert.Throws<ArgumentNullException>(() => FileErrors.IsNoAccess(null!));
    }

    [Theory]
    [InlineData(unchecked((int)0x80030020))]   // andere Facility: für die Vorschau ebenso keine Sperre
    [InlineData(unchecked((int)0x00000020))]
    public void Vorschau_nach_derselben_Regel(int hresult)
    {
        Assert.Equal((PreviewStates.Error, HostTexts.PreviewUnreadable), PreviewStates.OfReadError(new IOException("x", hresult), () => false));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020), "von einem anderen Programm gesperrt")]    // ERROR_SHARING_VIOLATION
    [InlineData(unchecked((int)0x80070021), "von einem anderen Programm gesperrt")]    // ERROR_LOCK_VIOLATION
    [InlineData(unchecked((int)0x80030020), "Fehler IOException, HRESULT 0x80030020")] // andere Facility (STG): keine Sperre
    [InlineData(unchecked((int)0x00000020), "Fehler IOException, HRESULT 0x00000020")] // nur die unteren 16 Bit: keine Sperre
    public void Grund_zu_config_json_nach_derselben_Regel_wie_die_Vorschau(int hresult, string reason)
    {
        Assert.Equal(reason, ConfigStore.ReadErrorReason(new IOException("x", hresult)));
        Assert.Equal(HostTexts.PreviewNoAccess, ConfigStore.ReadErrorReason(new UnauthorizedAccessException()));
    }
}
