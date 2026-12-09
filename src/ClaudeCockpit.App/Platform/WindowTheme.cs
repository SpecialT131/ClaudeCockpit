// WindowTheme.cs – Titelleiste, Fensterhintergrund und Hintergrund des WebView2 nach der Einstellung theme
// Zweck: dunkles Fensterdesign) und 6 (theme);
//        aus MainWindow.ApplyTheme herausgelöst, damit Hauptfenster und Agentenfenster
//        dieselbe Regel nutzen. Die
//        Entscheidung hell/dunkel trifft CockpitTheme (Core, getestet), die Titelleiste setzt DarkTitleBar.
// Stand: 2026-11-27
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App.Platform;

/// <summary>Hintergrund und Schrift eines Fensters vor der Seite, je für dunkel und hell (Kopf von <see cref="WindowTheme"/>).</summary>
internal sealed record WindowBackdrop(Color DarkBackground, Color DarkForeground, Color LightBackground, Color LightForeground)
{
    /// <summary><c>--wb-bg</c> und <c>--wb-text</c> aus
    /// <see cref="CockpitPalette"/> (Core), je Thema; keine eigenen Hexwerte.</summary>
    public static WindowBackdrop Cockpit { get; } = new(
        ColorOf(CockpitPalette.Dark.Bg), ColorOf(CockpitPalette.Dark.Text),
        ColorOf(CockpitPalette.Light.Bg), ColorOf(CockpitPalette.Light.Text));

    /// <summary>Terminalfläche im Schema „windows“ (Hauptfenster): „Campbell“ dunkel, Weiß/Schwarz hell, wie Windows Terminal.</summary>
    public static WindowBackdrop Campbell { get; } =
        new(Color.FromRgb(0x0C, 0x0C, 0x0C), Color.FromRgb(0xCC, 0xCC, 0xCC), Colors.White, Colors.Black);

    /// <summary>Schema „werkbank“: dunkel <see cref="TerminalPalette"/> (Grund
    /// <c>#0f1a20</c>, Schrift <c>#e3eef0</c>), hell wie <see cref="Campbell"/> (Weiß).</summary>
    public static WindowBackdrop Werkbank { get; } = new(
        ColorOf(TerminalPalette.WerkbankDarkBackground), ColorOf(TerminalPalette.WerkbankDarkForeground),
        Campbell.LightBackground, Campbell.LightForeground);

    /// <summary>Farben vor dem Handschlag für <paramref name="scheme"/> (<c>terminal.colorScheme</c>): <see cref="Werkbank"/> bei
    /// <c>werkbank</c>, sonst <see cref="Campbell"/> (wie Windows Terminal).</summary>
    public static WindowBackdrop For(string? scheme) => TerminalPalette.HasOwnDarkBackdrop(scheme) ? Werkbank : Campbell;

    /// <summary>Zentrale: <c>--wb-bg</c> und <c>--wb-text</c> aus <see cref="CentralPalette"/>.</summary>
    public static WindowBackdrop Central { get; } = new(
        ColorOf(CentralPalette.Dark.Bg), ColorOf(CentralPalette.Dark.Text),
        ColorOf(CentralPalette.Light.Bg), ColorOf(CentralPalette.Light.Text));

    /// <summary>WPF-Farbe aus <c>#rrggbb</c> (<see cref="CentralPalette.Rgb"/>).</summary>
    public static Color ColorOf(string hex)
    {
        var (r, g, b) = CentralPalette.Rgb(hex);
        return Color.FromRgb(r, g, b);
    }
}

internal static class WindowTheme
{
    private const int WmSettingChange = 0x001A;
    private const string ImmersiveColorSet = "ImmersiveColorSet";

    /// <summary>Titelleiste (nur mit <paramref name="hwnd"/> ≠ 0) und Hintergründe nach <paramref name="theme"/> im Standard
    /// <see cref="WindowBackdrop.Cockpit"/>.</summary>
    public static void Apply(Window window, WebView2 webView, nint hwnd, string theme, FileLog log) =>
        Apply(window, webView, hwnd, theme, log, WindowBackdrop.Cockpit);

    /// <summary>Titelleiste (nur mit <paramref name="hwnd"/> ≠ 0) und Hintergründe nach <paramref name="theme"/> mit den Farben
    /// <paramref name="backdrop"/>; true = dunkel.</summary>
    public static bool Apply(Window window, WebView2 webView, nint hwnd, string theme, FileLog log, WindowBackdrop backdrop)
    {
        var dark = CockpitTheme.IsDark(theme, DarkTitleBar.ReadAppsUseLightTheme());
        if (hwnd != 0)
            DarkTitleBar.Apply(hwnd, dark, log);
        var background = dark ? backdrop.DarkBackground : backdrop.LightBackground;
        window.Background = new SolidColorBrush(background);
        window.Foreground = new SolidColorBrush(dark ? backdrop.DarkForeground : backdrop.LightForeground);
        webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(background.R, background.G, background.B);
        return dark;
    }

    /// <summary>Nur der Hintergrund eines WebView2 nach <paramref name="theme"/>. Immer <see cref="WindowBackdrop.Campbell"/>,
    /// nie die Werkbank-Farben der Nebenfenster: claude.ai zeichnet hell fast weiß.</summary>
    public static void ApplyBackground(WebView2 webView, string theme)
    {
        var dark = CockpitTheme.IsDark(theme, DarkTitleBar.ReadAppsUseLightTheme());
        var backdrop = WindowBackdrop.Campbell;
        var background = dark ? backdrop.DarkBackground : backdrop.LightBackground;
        webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(background.R, background.G, background.B);
    }

    /// <summary>WM_SETTINGCHANGE mit „ImmersiveColorSet“: Der Windows-App-Modus (hell/dunkel) hat sich geändert.</summary>
    public static bool IsImmersiveColorSetChange(int msg, nint lParam) =>
        msg == WmSettingChange && lParam != 0 && Marshal.PtrToStringUni(lParam) == ImmersiveColorSet;
}
