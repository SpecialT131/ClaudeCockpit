// ToolProcess.cs – Start eines Werkzeugs (Editor, git, Claude-CLI) an einer Stelle: ohne Shell, Umgebung nur aus
//                  ChildEnvironment.ForTool; dazu die Beschreibung eines Startfehlers fürs Protokoll
// Stand: 2026-11-07
using System.ComponentModel;
using System.Diagnostics;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Platform;

internal static class ToolProcess
{
    /// <summary>Bereitet <paramref name="psi"/> für ein Werkzeug der Art <paramref name="kind"/> vor (Kopf) und gibt es
    /// zurück; alles Übrige setzt der Aufrufer.</summary>
    public static ProcessStartInfo Prepare(ProcessStartInfo psi, ToolKind kind)
    {
        ArgumentNullException.ThrowIfNull(psi);
        psi.UseShellExecute = false;
        psi.Environment.Clear();
        foreach (var (name, value) in ChildEnvironment.ForTool(ChildEnvironment.FromCurrentProcess(), kind))
            psi.Environment[name] = value;
        return psi;
    }

    /// <summary>Typ und Fehlercode einer Ausnahme (Win32Exception: „Win32-Fehler n“, sonst „HRESULT 0x…“), ohne ihre
    /// Meldung (sie kann Programm, Pfad oder Adresse enthalten); für Startfehler und die Fehler von ShellActions.</summary>
    public static string DescribeStartError(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex is Win32Exception win32
            ? $"{ex.GetType().Name}, Win32-Fehler {win32.NativeErrorCode}"
            : $"{ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}";
    }
}
