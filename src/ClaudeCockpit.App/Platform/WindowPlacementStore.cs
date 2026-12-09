// WindowPlacementStore.cs – merkt Position und Größe von Fenstern in %LOCALAPPDATA%\ClaudeCockpit\
// Stand: 2026-11-24
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App.Platform;

internal static unsafe partial class WindowPlacementStore
{
    private const int SwShowNormal = 1;
    private const int SwShowMinimized = 2;
    private const int SwShowMaximized = 3;
    private const uint WpfRestoreToMaximized = 0x2;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\window.json</c>.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\agent-window.json</c>: Position des Agentenfensters.</summary>
    public static string DefaultAgentWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "agent-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\archive-window.json</c>: Position des Archivfensters.</summary>
    public static string DefaultArchiveWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "archive-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\preview-window.json</c>: Lage der Vorschaufenster.</summary>
    public static string DefaultPreviewWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "preview-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\usage-window.json</c>: Lage des Nutzungsfensters.</summary>
    public static string DefaultUsageWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "usage-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\artifact-window.json</c>: Lage des Fensters der abgedockten Anzeige claude.ai.</summary>
    public static string DefaultArtifactWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "artifact-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\tasks-window.json</c>: Lage des Fensters „Aufgaben“.</summary>
    public static string DefaultTasksWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "tasks-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\central-window.json</c>: Lage des Fensters der Zentrale.</summary>
    public static string DefaultCentralWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "central-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\central-artifact-window.json</c>: Lage des Fensters der Anzeige claude.ai in der
    /// Zentrale.</summary>
    public static string DefaultCentralArtifactWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "central-artifact-window.json");

    /// <summary><c>%LOCALAPPDATA%\ClaudeCockpit\central-archive-window.json</c>: Lage des Archivfensters der Zentrale.</summary>
    public static string DefaultCentralArchiveWindowPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "central-archive-window.json");

    /// <summary>
    /// Hauptfenster: stellt die gespeicherte Position wieder her (<see cref="Load"/>, Sichtbarkeit über die Bildschirme
    /// aus <see cref="ScreenList"/>, <see cref="Apply"/>); ohne gültige Datei oder abseits aller Bildschirme nichts.
    /// </summary>
    /// <returns>ob das Fenster maximiert wiederhergestellt wurde.</returns>
    public static bool Restore(nint hwnd, string path, FileLog log)
    {
        if (Load(path, log) is not { } placement)
            return false;
        if (!placement.IsOnAnyScreen(ScreenList.Query().Select(s => s.Bounds)))
        {
            log.Info("Gespeicherte Fensterposition liegt auf keinem vorhandenen Bildschirm; Standardposition.");
            return false;
        }
        return Apply(hwnd, placement, log) && placement.Maximized;
    }

    /// <summary>Liest eine gespeicherte Position; ohne Datei (erster Start), unlesbar oder ungültig <c>null</c> (Fehler
    /// ins Protokoll).</summary>
    public static WindowPlacement? Load(string path, FileLog log)
    {
        string json;
        try
        {
            json = File.ReadAllText(path, Utf8);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null; // erster Start
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Warn($"Fensterposition nicht lesbar ({ex.GetType().Name}); Standardposition.");
            return null;
        }

        if (WindowPlacement.FromJson(json) is not { } placement)
        {
            log.Warn($"Fensterposition in „{path}“ ungültig; Standardposition.");
            return null;
        }
        return placement;
    }

    /// <summary>Setzt Position, Größe und „maximiert“ (zweimal SetWindowPlacement, Kopf); prüft keine Sichtbarkeit.</summary>
    /// <returns>ob Windows die Position übernommen hat (sonst Warnung im Protokoll).</returns>
    public static bool Apply(nint hwnd, WindowPlacement placement, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var wp = new WindowPlacementNative
        {
            length = sizeof(WindowPlacementNative),
            flags = 0,
            showCmd = placement.Maximized ? SwShowMaximized : SwShowNormal,
            rcNormalPosition = new RectNative
            {
                left = placement.Left,
                top = placement.Top,
                right = placement.Left + placement.Width,
                bottom = placement.Top + placement.Height,
            },
        };
        if (!SetWindowPlacement(hwnd, &wp) || !SetWindowPlacement(hwnd, &wp))
        {
            log.Warn($"Fensterposition nicht gesetzt (Win32-Fehler {Marshal.GetLastPInvokeError()}).");
            return false;
        }
        return true;
    }

    /// <summary>Speichert die aktuelle Position (Rechteck des nicht maximierten Fensters und „maximiert“): <see cref="Read"/>
    /// und <see cref="Write"/>.</summary>
    public static void Save(nint hwnd, string path, FileLog log)
    {
        if (Read(hwnd, log) is { } placement)
            Write(placement, path, log);
    }

    public static WindowPlacement? Read(nint hwnd, FileLog log)
    {
        var wp = new WindowPlacementNative { length = sizeof(WindowPlacementNative) };
        if (!GetWindowPlacement(hwnd, &wp))
        {
            log.Warn($"Fensterposition nicht lesbar (Win32-Fehler {Marshal.GetLastPInvokeError()}); nicht gespeichert.");
            return null;
        }
        var r = wp.rcNormalPosition;
        var maximized = wp.showCmd == SwShowMaximized
            || (wp.showCmd == SwShowMinimized && (wp.flags & WpfRestoreToMaximized) != 0);
        return new WindowPlacement(r.left, r.top, r.right - r.left, r.bottom - r.top, maximized);
    }

    /// <summary>Speichert eine gegebene Position (Format wie <see cref="Save"/>; Rechteck in Arbeitsbereichs-Koordinaten
    /// wie rcNormalPosition). Beim Beenden während „neben dem Cockpit“ schreibt das
    /// Hauptfenster die Lage von vorher, nicht das schmale Rechteck.</summary>
    public static void Write(WindowPlacement placement, string path, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(placement);
        var temp = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, placement.ToJson(), Utf8);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Warn($"Fensterposition nicht gespeichert ({ex.GetType().Name}: {ex.Message}).");
            try { File.Delete(temp); }
            catch (Exception) { /* bleibt liegen; harmlos */ }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacementNative
    {
        public int length;
        public uint flags;
        public int showCmd;
        public PointNative ptMinPosition;
        public PointNative ptMaxPosition;
        public RectNative rcNormalPosition;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hWnd, WindowPlacementNative* lpwndpl);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint hWnd, WindowPlacementNative* lpwndpl);
}
