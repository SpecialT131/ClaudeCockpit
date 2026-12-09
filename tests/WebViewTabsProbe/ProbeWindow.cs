// ProbeWindow.cs
// Zweck: ShowActivated false, Lage in physischen Pixeln über Native.MoveOwnWindow auf dem
//        ersten Nicht-Hauptbildschirm, sonst auf dem Hauptbildschirm (Auswahl im ProbeRunner). Keine Host-Objekte, keine
//        Eingaben, nichts wird getippt. Alles auf dem UI-Thread.
// Stand: 2026-11-25
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace WebViewTabsProbe;

internal sealed class ProbeWindow : Window
{
    private readonly ScreenRect _bounds;

    public ProbeWindow(ScreenRect bounds)
    {
        _bounds = bounds;
        Title = "M9 Prüfung – WebView2-Reiter";
        ShowActivated = false;
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left;
        Top = bounds.Top;
        Width = Math.Max(400, bounds.Width);
        Height = Math.Max(300, bounds.Height);
        Background = Brushes.Black;
        Content = Root;
        SourceInitialized += (_, _) => Native.MoveOwnWindow(Hwnd, _bounds);
    }

    public Grid Root { get; } = new();

    public nint Hwnd => new WindowInteropHelper(this).Handle;
}
