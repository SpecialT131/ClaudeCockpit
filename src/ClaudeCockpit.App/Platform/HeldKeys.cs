// HeldKeys.cs – Vor dem Start eines fremden Programms oder dem Nach-vorn-Holen eines Fensters warten, bis die Eingabetaste
//               (beim Toast auch die Leertaste) los ist
// Stand: 2026-12-01
using System.Runtime.InteropServices;
using System.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Platform;

internal static partial class HeldKeys
{
    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkF6 = 0x75;
    private const int VkControl = 0x11;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;

    /// <summary>Wartet, bis die Eingabetaste los ist (höchstens <see cref="KeyRelease.Limit"/>); Protokollzeile nur,
    /// wenn gewartet wurde. <paramref name="what"/> ist ein fester Name (Editor, Explorer, Browser, Agentenfenster), nie
    /// ein Pfad.</summary>
    public static void WaitForEnterRelease(string what, FileLog log) => WaitForRelease(KeyRelease.Enter, what, log);

    /// <summary>Wartet, bis Eingabe- und Leertaste los sind (höchstens <see cref="KeyRelease.Limit"/>); Protokollzeile
    /// nur, wenn gewartet wurde. <paramref name="what"/> ist ein fester Name (Toast-Klick), nie ein Pfad.</summary>
    public static void WaitForEnterAndSpaceRelease(string what, FileLog log) =>
        WaitForRelease(KeyRelease.EnterAndSpace, what, log);

    /// <summary>Wartet, bis <paramref name="keys"/> los ist (<see cref="KeyRelease.Enter"/>, <see cref="KeyRelease.EnterAndSpace"/>,
    /// <see cref="KeyRelease.F6"/>, <see cref="KeyRelease.Ctrl"/> oder <see cref="KeyRelease.Space"/>; höchstens
    /// <see cref="KeyRelease.Limit"/>); Protokollzeile nur, wenn gewartet wurde.
    /// <paramref name="what"/> ist ein fester Name, nie ein Pfad. <paramref name="onHeld"/> läuft einmal auf diesem Thread, wenn
    /// wirklich gewartet wird (Mehrfachklick, 2026-12-01: der Sprung in die Zentrale meldet sein Warten auf Strg).</summary>
    /// <exception cref="ArgumentOutOfRangeException">bei einer anderen Taste (Programmierfehler).</exception>
    public static void WaitForRelease(HeldKeyNames keys, string what, FileLog log, Action? onHeld = null)
    {
        Func<bool> isHeld =
            keys == KeyRelease.Enter ? EnterHeld
            : keys == KeyRelease.EnterAndSpace ? () => EnterHeld() || SpaceHeld()
            : keys == KeyRelease.F6 ? F6Held
            : keys == KeyRelease.Ctrl ? CtrlHeld
            : keys == KeyRelease.Space ? SpaceHeld
            : throw new ArgumentOutOfRangeException(nameof(keys), "Unbekannte Taste.");
        Wait(what, log, isHeld, keys, onHeld);
    }

    private static void Wait(string what, FileLog log, Func<bool> isHeld, HeldKeyNames keys, Action? onHeld)
    {
        var result = KeyRelease.Wait(isHeld, Thread.Sleep, KeyRelease.Poll, KeyRelease.Limit, onHeld);
        if (KeyRelease.Describe(what, result, keys) is not { } line) return;
        if (result.TimedOut) log.Warn(line);
        else log.Info(line);
    }

    private static bool EnterHeld() => GetAsyncKeyState(VkReturn) < 0;

    private static bool SpaceHeld() => GetAsyncKeyState(VkSpace) < 0;

    private static bool F6Held() => GetAsyncKeyState(VkF6) < 0;

    // VK_CONTROL meldet beide Seiten; VK_LCONTROL und VK_RCONTROL zusätzlich, falls eine Seite allein abweicht.
    private static bool CtrlHeld() =>
        GetAsyncKeyState(VkControl) < 0 || GetAsyncKeyState(VkLControl) < 0 || GetAsyncKeyState(VkRControl) < 0;

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);
}
