// ConPtyApi.cs – lädt die ConPTY (gebündelt oder die des Systems) und ruft ihre vier Funktionen auf
// Stand: 2026-10-20
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty.Native;

public sealed unsafe class ConPtyApi
{
    private const string BundledLibrary = "conpty.dll";
    private const string HostExecutable = "OpenConsole.exe";
    private const string SystemLibrary = "kernel32.dll";
    private const string BundledPrefix = "Conpty";

    private readonly delegate* unmanaged[Stdcall]<Coord, nint, nint, uint, nint*, int> _create;
    private readonly delegate* unmanaged[Stdcall]<nint, Coord, int> _resize;
    private readonly delegate* unmanaged[Stdcall]<nint, void> _close;
    private readonly delegate* unmanaged[Stdcall]<nint, int> _release;

    private ConPtyApi(ConPtyVariant variant, nint create, nint resize, nint close, nint release)
    {
        Variant = variant;
        _create = (delegate* unmanaged[Stdcall]<Coord, nint, nint, uint, nint*, int>)create;
        _resize = (delegate* unmanaged[Stdcall]<nint, Coord, int>)resize;
        _close = (delegate* unmanaged[Stdcall]<nint, void>)close;
        _release = (delegate* unmanaged[Stdcall]<nint, int>)release;
    }

    /// <summary>Welche ConPTY aktiv ist (für Log und Statusleiste).</summary>
    public ConPtyVariant Variant { get; }

    /// <summary>Ob der Release-Export vorhanden ist; ohne ihn braucht das Ende den Rückfall über
    /// ClosePseudoConsole.</summary>
    public bool HasRelease => _release != null;

    /// <summary>Flags für CreatePseudoConsole: 0x10 nur bei der gebündelten ConPTY, sonst 0.</summary>
    internal uint CreateFlags => Variant.Bundled ? Kernel32.PSEUDOCONSOLE_GLYPH_WIDTH_WCSWIDTH : 0u;

    /// <summary>Unterordner, in dem conpty.dll OpenConsole.exe sucht, nach der Architektur der Maschine.</summary>
    internal static string HostArchitectureFolder => RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        _ => "x64",
    };

    /// <summary>Lädt die ConPTY. Mit <paramref name="preferBundled"/> zuerst conpty.dll aus
    /// <paramref name="baseDirectory"/> (nur mit OpenConsole.exe), sonst und als Rückfall kernel32.dll.</summary>
    /// <exception cref="EntryPointNotFoundException">kernel32.dll kennt keine Pseudokonsole (vor Windows 10 1809).</exception>
    public static ConPtyApi Load(string baseDirectory, bool preferBundled) =>
        Load(baseDirectory, preferBundled, useRelease: true);

    /// <summary>Testzugang: <paramref name="useRelease"/> false lädt den Release-Export nicht (erzwingt den
    /// Rückfallweg über ClosePseudoConsole).</summary>
    internal static ConPtyApi Load(string baseDirectory, bool preferBundled, bool useRelease)
    {
        ArgumentNullException.ThrowIfNull(baseDirectory);
        if (preferBundled && TryLoadBundled(baseDirectory, useRelease) is { } bundled)
            return bundled;
        return LoadSystem(useRelease);
    }

    /// <summary>Pfad von OpenConsole.exe in der Suchreihenfolge von conpty.dll (winconpty.cpp,
    /// _ConsoleHostPath) oder null.</summary>
    internal static string? FindHost(string baseDirectory)
    {
        var beside = Path.Combine(baseDirectory, HostExecutable);
        if (File.Exists(beside))
            return beside;
        var inArchitecture = Path.Combine(baseDirectory, HostArchitectureFolder, HostExecutable);
        return File.Exists(inArchitecture) ? inArchitecture : null;
    }

    /// <summary>Legt die Pseudokonsole an (Flags aus <see cref="CreateFlags"/>). Liefert das HRESULT (0 = S_OK).
    /// Die übergebenen Pipe-Enden darf der Aufrufer danach schließen (die ConPTY hält eigene Kopien).</summary>
    internal int CreatePseudoConsole(short cols, short rows, SafeFileHandle input, SafeFileHandle output,
        out nint pseudoConsole)
    {
        bool inputAdded = false, outputAdded = false;
        try
        {
            input.DangerousAddRef(ref inputAdded);
            output.DangerousAddRef(ref outputAdded);
            nint handle = 0;
            var hr = _create(new Coord(cols, rows), input.DangerousGetHandle(), output.DangerousGetHandle(),
                CreateFlags, &handle);
            pseudoConsole = handle;
            return hr;
        }
        finally
        {
            if (outputAdded) output.DangerousRelease();
            if (inputAdded) input.DangerousRelease();
        }
    }

    /// <summary>Ändert die Größe; liefert das HRESULT.</summary>
    internal int ResizePseudoConsole(nint pseudoConsole, short cols, short rows) =>
        _resize(pseudoConsole, new Coord(cols, rows));

    /// <summary>Gibt die Pseudokonsole frei, damit sie mit dem letzten Client endet (direkt nach CreateProcessW).
    /// hPC bleibt für Resize und Close gültig. Liefert das HRESULT.</summary>
    /// <exception cref="InvalidOperationException">ohne Release-Export (<see cref="HasRelease"/> false).</exception>
    internal int ReleasePseudoConsole(nint pseudoConsole)
    {
        if (_release == null)
            throw new InvalidOperationException("Diese ConPTY hat keinen Release-Export (HasRelease ist false).");
        return _release(pseudoConsole);
    }

    /// <summary>Schließt die Pseudokonsole. Kann blockieren: nie auf dem UI-Thread, und nur, während die Ausgabe
    /// weiter gelesen wird oder ihr Leseende schon geschlossen ist.</summary>
    internal void ClosePseudoConsole(nint pseudoConsole) => _close(pseudoConsole);

    private static ConPtyApi? TryLoadBundled(string baseDirectory, bool useRelease)
    {
        var host = FindHost(baseDirectory);
        if (host is null)
            return null;
        if (!NativeLibrary.TryLoad(Path.Combine(baseDirectory, BundledLibrary), out var library))
            return null;

        var create = Export(library, "CreatePseudoConsole", BundledPrefix);
        var resize = Export(library, "ResizePseudoConsole", BundledPrefix);
        var close = Export(library, "ClosePseudoConsole", BundledPrefix);
        if (create == 0 || resize == 0 || close == 0)
        {
            NativeLibrary.Free(library);
            return null;
        }
        var release = useRelease ? Export(library, "ReleasePseudoConsole", BundledPrefix) : 0;

        var version = HostVersionOf(host);
        var description = version is null ? "ConPTY gebündelt" : "ConPTY gebündelt " + version;
        return new ConPtyApi(new ConPtyVariant(true, version, description), create, resize, close, release);
    }

    private static ConPtyApi LoadSystem(bool useRelease)
    {
        var library = NativeLibrary.Load(SystemLibrary, typeof(ConPtyApi).Assembly, DllImportSearchPath.System32);
        var create = Export(library, "CreatePseudoConsole", prefix: null);
        var resize = Export(library, "ResizePseudoConsole", prefix: null);
        var close = Export(library, "ClosePseudoConsole", prefix: null);
        if (create == 0 || resize == 0 || close == 0)
            throw new EntryPointNotFoundException(
                "kernel32.dll kennt keine Pseudokonsole (CreatePseudoConsole fehlt); nötig ist Windows 10 1809 oder neuer.");
        var release = useRelease ? Export(library, "ReleasePseudoConsole", prefix: null) : 0;
        return new ConPtyApi(new ConPtyVariant(false, null, "ConPTY des Systems"), create, resize, close, release);
    }

    /// <summary>Adresse des Exports, zuerst mit Präfix (falls angegeben), dann ohne; 0, wenn beide fehlen.</summary>
    private static nint Export(nint library, string name, string? prefix)
    {
        if (prefix is not null && NativeLibrary.TryGetExport(library, prefix + name, out var prefixed))
            return prefixed;
        return NativeLibrary.TryGetExport(library, name, out var plain) ? plain : 0;
    }

    private static string? HostVersionOf(string host)
    {
        var version = FileVersionInfo.GetVersionInfo(host).FileVersion?.Trim();
        return string.IsNullOrEmpty(version) ? null : version;
    }
}
