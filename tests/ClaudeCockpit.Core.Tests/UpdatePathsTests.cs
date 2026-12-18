// UpdatePathsTests.cs – Tests für UpdatePaths (Ordner, Dateinamen, Mutex-Namen der Update-Funktion)
// Stand: 2026-12-17
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdatePathsTests
{
    [Fact]
    public void Default_ohne_Suffix()
    {
        var p = UpdatePaths.Default(@"C:\x");
        Assert.Equal(@"C:\x\ClaudeCockpit\updates", p.Folder);
        Assert.Equal(@"C:\x\ClaudeCockpit\updates\state.json", p.StateFile);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateCheck", p.CheckMutexName);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateState", p.StateMutexName);
    }

    [Fact]
    public void ForTestData_Suffix_16_Hex_gleich_fuer_gleiche_Pfade()
    {
        var a = UpdatePaths.ForTestData(@"C:\Temp\Abc");
        var b = UpdatePaths.ForTestData(@"c:\temp\ABC\");
        var c = UpdatePaths.ForTestData(@"C:\Temp\Other");
        Assert.Matches(new Regex(@"^Local\\ClaudeCockpit\.UpdateCheck\.[0-9a-f]{16}$"), a.CheckMutexName);
        Assert.Matches(new Regex(@"^Local\\ClaudeCockpit\.UpdateState\.[0-9a-f]{16}$"), a.StateMutexName);
        Assert.Equal(a.CheckMutexName, b.CheckMutexName);
        Assert.NotEqual(a.CheckMutexName, c.CheckMutexName);
        Assert.Equal(@"C:\Temp\Abc\state.json", a.StateFile);
    }

    [Fact]
    public void Dateinamen_der_Version()
    {
        var p = UpdatePaths.Default(@"C:\x");
        var v = new UpdateVersion(1, 6, 1);
        Assert.EndsWith("ClaudeCockpit-Setup-1.6.1.exe", p.SetupFile(v));
        Assert.EndsWith("ClaudeCockpit-Setup-1.6.1.exe.part", p.PartFile(v));
    }

    [Fact]
    public void Neue_Mutexe_und_Dateien()
    {
        var p = UpdatePaths.Default(@"C:\x");
        Assert.Equal(@"Local\ClaudeCockpit.UpdateWait", p.WaitMutexName);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateRestore", p.RestoreMutexName);
        Assert.Equal(@"Local\ClaudeCockpit.Updating", p.UpdatingMutexName);
        Assert.Equal(@"C:\x\ClaudeCockpit\updates\restore.json", p.RestoreFile);
        Assert.Equal(@"C:\x\ClaudeCockpit\updates\helper", p.HelperFolder);
        Assert.Equal(@"C:\x\ClaudeCockpit\updates\helper\cockpit-update-1.6.1.exe", p.HelperFile(new UpdateVersion(1, 6, 1)));
    }

    [Fact]
    public void Pruefordner_haengt_Suffix_an_alle_Mutexe()
    {
        var p = UpdatePaths.ForTestData(@"C:\Temp\Abc");
        var suffix = p.CheckMutexName[@"Local\ClaudeCockpit.UpdateCheck".Length..];
        Assert.Matches(new Regex(@"^\.[0-9a-f]{16}$"), suffix);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateWait" + suffix, p.WaitMutexName);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateRestore" + suffix, p.RestoreMutexName);
        Assert.Equal(@"Local\ClaudeCockpit.Updating" + suffix, p.UpdatingMutexName);
        Assert.Equal(@"C:\Temp\Abc\restore.json", p.RestoreFile);
        Assert.Equal(@"C:\Temp\Abc\helper", p.HelperFolder);
    }

    [Fact]
    public void For_waehlt_Default_oder_Pruefordner()
    {
        Assert.Equal(UpdatePaths.Default(@"C:\x").Folder, UpdatePaths.For(null, @"C:\x").Folder);
        Assert.Equal(@"Local\ClaudeCockpit.UpdateWait", UpdatePaths.For(null, @"C:\x").WaitMutexName);
        var t = UpdatePaths.For(@"C:\Temp\Abc", @"C:\x");
        Assert.Equal(@"C:\Temp\Abc", t.Folder);
        Assert.Equal(UpdatePaths.ForTestData(@"C:\Temp\Abc").WaitMutexName, t.WaitMutexName);
    }
}