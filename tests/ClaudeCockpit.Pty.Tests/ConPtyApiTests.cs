// ConPtyApiTests.cs – Tests für das Laden der ConPTY (gebündelt oder System) und ihre Aufrufe
// Zweck: Erkennung der gebündelten ConPTY (beweist die Kopierregel aus
//        build/ConPtyBundle.targets), stiller Rückfall ohne OpenConsole.exe, Release-Export, Flags und ein
//        Durchlauf Anlegen → Größe → Release → Schließen ohne Kindprozess für beide Varianten.
// Stand: 2026-10-20
using ClaudeCockpit.Pty.Native;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty.Tests;

public sealed class ConPtyApiTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public void Gebündelte_ConPTY_wird_erkannt()
    {
        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled: true);

        Assert.True(api.Variant.Bundled, $"Variante: {api.Variant.Description}");
        Assert.NotNull(api.Variant.HostVersion);
        Assert.StartsWith("1.25.", api.Variant.HostVersion);
        Assert.Equal("ConPTY gebündelt " + api.Variant.HostVersion, api.Variant.Description);
        Assert.True(api.HasRelease);
        Assert.Equal(Kernel32.PSEUDOCONSOLE_GLYPH_WIDTH_WCSWIDTH, api.CreateFlags);
    }

    [Fact]
    public void Ohne_OpenConsole_gilt_die_ConPTY_des_Systems()
    {
        using var dir = new TempDir();
        File.Copy(Path.Combine(AppContext.BaseDirectory, "conpty.dll"), dir.Combine("conpty.dll"));

        var api = ConPtyApi.Load(dir.Root, preferBundled: true);

        Assert.False(api.Variant.Bundled);
        Assert.Null(api.Variant.HostVersion);
        Assert.Equal("ConPTY des Systems", api.Variant.Description);
        Assert.Equal(0u, api.CreateFlags);
    }

    [Fact]
    public void Ohne_Vorzug_gilt_die_ConPTY_des_Systems_auch_neben_OpenConsole()
    {
        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled: false);

        Assert.False(api.Variant.Bundled);
        Assert.Null(api.Variant.HostVersion);
        Assert.Equal("ConPTY des Systems", api.Variant.Description);
        Assert.Equal(0u, api.CreateFlags);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ohne_Release_fehlt_nur_der_Release_Export(bool preferBundled)
    {
        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled, useRelease: false);

        Assert.Equal(preferBundled, api.Variant.Bundled);
        Assert.False(api.HasRelease);
        Assert.Throws<InvalidOperationException>(() => api.ReleasePseudoConsole(0));
    }

    [Fact]
    public void OpenConsole_wird_neben_der_DLL_und_im_Architekturordner_gesucht()
    {
        using var dir = new TempDir();
        Assert.Null(ConPtyApi.FindHost(dir.Root));

        var inArch = dir.Combine(ConPtyApi.HostArchitectureFolder, "OpenConsole.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(inArch)!);
        File.WriteAllBytes(inArch, []);
        Assert.Equal(inArch, ConPtyApi.FindHost(dir.Root));

        var beside = dir.Combine("OpenConsole.exe");
        File.WriteAllBytes(beside, []);
        Assert.Equal(beside, ConPtyApi.FindHost(dir.Root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pseudokonsole_lässt_sich_anlegen_ändern_und_schließen(bool preferBundled)
    {
        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled);
        Assert.Equal(preferBundled, api.Variant.Bundled);

        Assert.True(Kernel32.CreatePipe(out var inputRead, out var inputWrite, 0, 0));
        Assert.True(Kernel32.CreatePipe(out var outputRead, out var outputWrite, 0, 0));
        using var ownInput = inputWrite;
        using var ownOutput = outputRead;

        int created;
        nint pseudoConsole;
        using (inputRead)
        using (outputWrite)
        {
            created = api.CreatePseudoConsole(80, 25, inputRead, outputWrite, out pseudoConsole);
        }
        Assert.Equal(0, created);
        Assert.NotEqual(0, pseudoConsole);

        // Lesen läuft weiter, während geschlossen wird; beides auf eigenen Threads.
        var reader = Task.Factory.StartNew(() => ReadUntilEnd(ownOutput), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.Equal(0, api.ResizePseudoConsole(pseudoConsole, 100, 30));
        if (api.HasRelease)
            Assert.Equal(0, api.ReleasePseudoConsole(pseudoConsole));
        var close = Task.Factory.StartNew(() => api.ClosePseudoConsole(pseudoConsole), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var both = Task.WhenAll(reader, close);
        Assert.Same(both, await Task.WhenAny(both, Task.Delay(Limit)));
        await both;
    }

    private static unsafe long ReadUntilEnd(SafeFileHandle pipe)
    {
        var buffer = new byte[4096];
        long total = 0;
        fixed (byte* p = buffer)
        {
            while (Kernel32.ReadFile(pipe, p, buffer.Length, out var read, 0) && read > 0)
                total += read;
        }
        return total;
    }
}
