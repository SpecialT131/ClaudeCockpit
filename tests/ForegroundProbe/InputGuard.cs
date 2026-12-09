// InputGuard.cs – Eingabewächter und einziger Weg zu SendInput im Prüfprogramm X1 (ForegroundProbe)
// Zweck: (1) Wächter: systemweite Hooks WH_MOUSE_LL und WH_KEYBOARD_LL auf dem UI-Thread des Senders zählen jede
//        Eingabe, die nicht vom Sender selbst kommt – jede Taste (der Sender tippt nie) und jedes Mausereignis ohne
//        LLMHF_INJECTED oder ohne die eigene Kennung in dwExtraInfo (Learn „MSLLHOOKSTRUCT“). Der echte Lauf bricht bei
//        der ersten fremden Eingabe ab; im Trockenlauf wird nur gezählt. Die Rückrufe merken sich
//        nur Zähler, nie Tasten, Positionen oder Fenster.
//        (2) SendInput nur über MoveTo und ClickLeft, und nur nach AllowSend() – das ruft der Sender allein mit
//        „--send-input“ auf. Ohne diese Freigabe wirft jeder Versuch (Trockenlauf: nie eine Mausbewegung, nie ein Klick).
//        Mausbewegungen absolut über den ganzen virtuellen Bildschirm (MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
//        0–65535, Pixelmitte), Klick = linke Taste ab und auf an der Stelle des Zeigers. Keine Tasten.
// Stand: 2026-11-20
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ForegroundProbe;

internal static unsafe class InputGuard
{
    /// <summary>Kennung in dwExtraInfo der eigenen Ereignisse.</summary>
    public const uint Magic = 0x5A455831;

    private static nint s_mouseHook;
    private static nint s_keyboardHook;
    private static int s_foreign;
    private static int s_own;
    private static volatile bool s_sendAllowed;

    public static bool Installed => s_mouseHook != 0 && s_keyboardHook != 0;

    /// <summary>Fremde Eingaben seit dem Einrichten.</summary>
    public static int ForeignCount => Volatile.Read(ref s_foreign);

    /// <summary>Eigene Mausereignisse, die der Wächter gesehen hat (Selbsttest vor dem ersten Klick).</summary>
    public static int OwnCount => Volatile.Read(ref s_own);

    public static bool SendAllowed => s_sendAllowed;

    /// <summary>Hooks einrichten (UI-Thread mit Nachrichtenschleife). Rückgabe: beide eingerichtet.</summary>
    public static bool Install()
    {
        if (s_mouseHook == 0) s_mouseHook = Native.InstallHook(Native.WhMouseLl, &MouseProc);
        if (s_keyboardHook == 0) s_keyboardHook = Native.InstallHook(Native.WhKeyboardLl, &KeyboardProc);
        return Installed;
    }

    public static void Uninstall()
    {
        if (Native.RemoveHook(s_mouseHook)) s_mouseHook = 0;
        if (Native.RemoveHook(s_keyboardHook)) s_keyboardHook = 0;
    }

    /// <summary>Gibt SendInput frei; nur der echte Lauf („--send-input“) ruft das auf.</summary>
    public static void AllowSend() => s_sendAllowed = true;

    /// <summary>Zeiger absolut auf den Bildschirmpunkt (physische Pixel) bewegen; ein Eingabeereignis.</summary>
    public static (bool Ok, int Error) MoveTo(int x, int y)
    {
        Guard();
        var vs = Native.VirtualScreen();
        var nx = (int)Math.Clamp((x - vs.Left + 0.5) * 65536.0 / Math.Max(1, vs.Width), 0, 65535);
        var ny = (int)Math.Clamp((y - vs.Top + 0.5) * 65536.0 / Math.Max(1, vs.Height), 0, 65535);
        Span<Native.Input> inputs = stackalloc Native.Input[1];
        inputs[0] = Mouse(nx, ny, Native.MouseeventfMove | Native.MouseeventfAbsolute | Native.MouseeventfVirtualDesk);
        var (sent, error) = Native.Send(inputs);
        return (sent == 1, error);
    }

    /// <summary>Linke Maustaste ab und auf an der Stelle des Zeigers; zwei Eingabeereignisse.</summary>
    public static (bool Ok, int Error) ClickLeft()
    {
        Guard();
        Span<Native.Input> inputs = stackalloc Native.Input[2];
        inputs[0] = Mouse(0, 0, Native.MouseeventfLeftDown);
        inputs[1] = Mouse(0, 0, Native.MouseeventfLeftUp);
        var (sent, error) = Native.Send(inputs);
        return (sent == 2, error);
    }

    private static void Guard()
    {
        if (!s_sendAllowed) throw new InvalidOperationException("SendInput ist nicht freigegeben (Trockenlauf).");
    }

    private static Native.Input Mouse(int dx, int dy, uint flags) => new()
    {
        type = 0,   // INPUT_MOUSE
        mi = new Native.MouseInput { dx = dx, dy = dy, dwFlags = flags, dwExtraInfo = Magic },
    };

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint MouseProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && lParam != 0)
        {
            var info = (Native.MsllHookStruct*)lParam;
            if ((info->flags & Native.LlmhfInjected) != 0 && info->dwExtraInfo == Magic)
                Interlocked.Increment(ref s_own);
            else
                Interlocked.Increment(ref s_foreign);
        }
        return Native.NextHook(code, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint KeyboardProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0) Interlocked.Increment(ref s_foreign);   // der Sender tippt nie: jede Taste ist fremd
        return Native.NextHook(code, wParam, lParam);
    }
}
