// KeyboardLayoutTable.cs – Strg-Tabelle eines Tastaturlayouts (HKL) für die Nachricht keymap
// Stand: 2026-10-21
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Terminal;
using Microsoft.Win32;

namespace ClaudeCockpit.App.Platform;

/// <summary>Kennung des Layouts (KLID) und seine Strg-Tabellen.</summary>
internal sealed record KeyboardLayout(string Name, CtrlKeyTables Tables);

internal static partial class KeyboardLayoutTable
{
    private const uint MapvkVkToVsc = 0;
    private const uint DoNotChangeKeyboardState = 4;
    private const int KlNameLength = 9; // KL_NAMELENGTH: 8 Hexziffern + NUL
    private const int VkShift = 0x10, VkControl = 0x11, VkLShift = 0xA0, VkLControl = 0xA2;
    private const byte Pressed = 0x80;
    private const string KeyboardLayoutsKey = @"SYSTEM\CurrentControlSet\Control\Keyboard Layouts";

    private static readonly Lazy<IReadOnlyDictionary<int, string>> Variants = new(ReadVariants);

    /// <summary>Aktives Layout des aufrufenden Threads (UI-Thread).</summary>
    public static nint ThreadLayout() => GetKeyboardLayout(0);

    /// <summary>
    /// Tabelle für das Layout <paramref name="hkl"/>. Ein Fehler beim Namen hält sie nicht auf: dann die Sprachkennung
    /// und ein Hinweis an <paramref name="log"/>.
    /// </summary>
    public static KeyboardLayout ForLayout(nint hkl, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var state = new byte[256];
        var buffer = new char[4];
        var tables = CtrlKeyTable.Build((vk, shift) =>
        {
            Array.Clear(state);
            state[VkControl] = Pressed;
            state[VkLControl] = Pressed;
            if (shift)
            {
                state[VkShift] = Pressed;
                state[VkLShift] = Pressed;
            }
            var scanCode = MapVirtualKeyExW((uint)vk, MapvkVkToVsc, hkl);
            var result = ToUnicodeEx((uint)vk, scanCode, state, buffer, buffer.Length, DoNotChangeKeyboardState, hkl);
            return (result, result >= 1 ? buffer[0] : '\0');
        });
        var name = KeyboardLayoutId.NameOrLanguage(
            hkl,
            () => LayoutName(hkl),
            ex => log.Warn(
                $"Kennung des Tastaturlayouts nicht bestimmt ({ex.GetType().Name}); keymap trägt die Sprachkennung."));
        return new KeyboardLayout(name, tables);
    }

    private static string LayoutName(nint hkl)
    {
        if (hkl == GetKeyboardLayout(0))
        {
            var name = new char[KlNameLength];
            if (GetKeyboardLayoutNameW(name))
            {
                var length = Array.IndexOf(name, '\0');
                return new string(name, 0, length < 0 ? name.Length : length);
            }
        }
        return KeyboardLayoutId.FromHkl(hkl, id => Variants.Value.GetValueOrDefault(id));
    }

    /// <summary>„Layout Id“ → KLID aller Varianten in der Registry (nur lesend).</summary>
    private static IReadOnlyDictionary<int, string> ReadVariants()
    {
        try
        {
            using var layouts = Registry.LocalMachine.OpenSubKey(KeyboardLayoutsKey);
            if (layouts is null)
                return new Dictionary<int, string>();
            var entries = new List<(string Klid, string? LayoutId)>();
            foreach (var klid in layouts.GetSubKeyNames())
            {
                using var layout = layouts.OpenSubKey(klid);
                entries.Add((klid, layout?.GetValue("Layout Id") as string));
            }
            return KeyboardLayoutId.VariantMap(entries);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            return new Dictionary<int, string>();
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint idThread);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetKeyboardLayoutNameW([Out] char[] pwszKlid);

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyExW(uint uCode, uint uMapType, nint dwhkl);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ToUnicodeEx(uint wVirtKey, uint wScanCode, [In] byte[] lpKeyState, [Out] char[] pwszBuff, int cchBuff, uint wFlags, nint dwhkl);
}
