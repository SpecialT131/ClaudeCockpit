// SessionSwitchPrompt.cs – Regeln für den Folge-Prompt der Wechsel-Automatik
// Zweck: Ein Prompt (sessionSwitch.prompt) ist gültig bei 1–200 Zeichen, einer Zeile ohne Steuerzeichen (auch nicht
//        U+2028/U+2029) und einem Buchstaben oder einer Ziffer als erstem Zeichen; so wird er nie als Befehl (/, !, #, @)
//        oder mit Leerraum getippt. Der Text geht nie ins Protokoll.
// Stand: 2026-12-10
using System.Globalization;

namespace ClaudeCockpit.Core.SessionSwitch;

public static class SessionSwitchPrompt
{
    /// <summary>Größte erlaubte Länge in Zeichen.</summary>
    public const int MaxLength = 200;

    /// <summary>Ob <paramref name="text"/> als Folge-Prompt erlaubt ist.</summary>
    public static bool IsValid(string? text)
    {
        if (text is null || text.Length is 0 or > MaxLength) return false;
        if (!char.IsLetterOrDigit(text[0])) return false;
        foreach (var ch in text)
        {
            if (char.IsControl(ch)) return false;
            if (CharUnicodeInfo.GetUnicodeCategory(ch) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return false;
        }
        return true;
    }
}
