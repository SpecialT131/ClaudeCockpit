// ArtifactViewGuardTests.cs – Tests für ArtifactViewGuard (Prüfung der WebView2-Umgebung der Anzeige)
// Zweck: kein Debug-Port, kein fremder Datenordner.
// Stand: 2026-11-12
using ClaudeCockpit.Core.Artifacts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ArtifactViewGuardTests
{
    private const string Folder = @"C:\Users\x\AppData\Local\ClaudeCockpit\claude-ai";
    private const string Plain = "msedgewebview2.exe --type=browser --enable-features=Foo";

    [Fact]
    public void Check_meldet_Debugschalter_fremden_Ordner_und_Unlesbares()
    {
        Assert.Equal(ArtifactViewGuardResult.Ok, ArtifactViewGuard.Check(Folder, Folder, Plain));
        Assert.Equal(ArtifactViewGuardResult.Ok, ArtifactViewGuard.Check(Folder, Folder.ToUpperInvariant() + "\\", Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, @"C:\anderer", Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, null, Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, "", Plain));
        Assert.Equal(ArtifactViewGuardResult.DebugSwitch, ArtifactViewGuard.Check(Folder, Folder, "x.exe --remote-debugging-port=9222"));
        Assert.Equal(ArtifactViewGuardResult.DebugSwitch, ArtifactViewGuard.Check(Folder, Folder, "x.exe \"--remote-debugging-pipe\""));
        Assert.Equal(ArtifactViewGuardResult.DebugSwitch, ArtifactViewGuard.Check(Folder, Folder, "x.exe --remote-debugging-address=0.0.0.0"));
        Assert.Equal(ArtifactViewGuardResult.Unreadable, ArtifactViewGuard.Check(Folder, Folder, null));
        Assert.Equal(ArtifactViewGuardResult.Unreadable, ArtifactViewGuard.Check(Folder, Folder, ""));
        // Der Ordner wird vor dem Schalter geprüft.
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, @"C:\anderer", "x.exe --remote-debugging-port=1"));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, @"C:\anderer", null));
    }

    [Fact]
    public void Check_vergleicht_nur_absolute_gueltige_Ordner()
    {
        // Schrägstriche und abschließender Trenner sind gleich.
        Assert.Equal(ArtifactViewGuardResult.Ok, ArtifactViewGuard.Check(Folder, "C:/Users/x/AppData/Local/ClaudeCockpit/claude-ai/", Plain));
        Assert.Equal(ArtifactViewGuardResult.Ok, ArtifactViewGuard.Check(Folder + "\\", Folder, Plain));
        // Relative oder ungültige Pfade werden nie gegen das Arbeitsverzeichnis aufgelöst.
        var rel = Path.GetRelativePath(Directory.GetCurrentDirectory(), Directory.GetCurrentDirectory());
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(rel, Directory.GetCurrentDirectory(), Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Directory.GetCurrentDirectory(), rel, Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(@"claude-ai", @"claude-ai", Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check(Folder, "C:\\x\0y", Plain));
        Assert.Equal(ArtifactViewGuardResult.FolderMismatch, ArtifactViewGuard.Check("C:\\x\0y", "C:\\x\0y", Plain));
    }

    [Theory]
    [InlineData("--remote-debugging-port=9222", true)]
    [InlineData("x.exe --Remote-Debugging-Port=1", true)]
    [InlineData("x.exe -remote-debugging-port=1", true)]
    [InlineData("x.exe /remote-debugging-port=1", true)]
    [InlineData("x.exe\t--remote-debugging-pipe", true)]
    [InlineData("-remote-debugging-port=1", true)]
    [InlineData("/REMOTE-DEBUGGING-PORT=1", true)]
    [InlineData(@"C:\x-remote-debugging-port\y", false)]
    [InlineData(@"C:\x/remote-debugging-port\y", false)]
    [InlineData("x.exe\t--remote-debugging-port=0", true)]
    [InlineData("--remote-debugging-port", true)]
    [InlineData(@"C:\x--remote-debugging-port\y", false)]
    [InlineData("\"C:\\x--remote-debugging-port\\y\"", false)]
    [InlineData("x.exe --enable-features=RemoteDebugging", false)]
    [InlineData("x.exe --remote-debug", false)]
    [InlineData("", false)]
    public void HasDebugSwitch_trifft_keine_aehnlichen_Woerter(string line, bool expected)
        => Assert.Equal(expected, ArtifactViewGuard.HasDebugSwitch(line));
}
