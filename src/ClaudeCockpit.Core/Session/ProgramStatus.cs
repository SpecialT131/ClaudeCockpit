// ProgramStatus.cs – Claudes Statusmeldung über OSC 7501 („Program Status Protocol“): Zustand, Art des Wartens,
//                    Fortschritt und Text einer Meldung, gelesen aus den Daten nach „7501;“
// Zweck: Die Seite beantwortet die Abfrage „?“ selbst und schickt jede
//        andere Meldung roh als program-status an den Host; hier prüft ein Parser Form und Grenzen, ausgewertet wird im
//        MainStatusTracker.
// Stand: 2026-11-02
using System.Buffers;
using System.Text.Unicode;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Session;

/// <summary>Zustand einer Meldung (Schlüssel <c>state</c>); <see cref="Clear"/> entfernt den gemeldeten Zustand.</summary>
public enum ProgramState { Idle, Working, Blocked, Done, Error, Clear }

/// <summary>Eine gültige Statusmeldung von Claude über OSC 7501 (Regeln im Kopf der Datei).</summary>
/// <param name="State">Zustand.</param>
/// <param name="Kind"><c>permission</c>, <c>question</c> oder <c>auth</c>; sonst null.</param>
/// <param name="Progress">0–100; null = nicht angegeben oder ungültig.</param>
/// <param name="HasId">Die Meldung trägt <c>id</c> (Hintergrundaufgabe, nicht die Hauptsitzung).</param>
/// <param name="Message">Text aus <c>msg</c>, ohne Steuerzeichen, höchstens 200 Zeichen; null = keiner oder ungültig.</param>
public sealed record ProgramStatus(ProgramState State, string? Kind, int? Progress, bool HasId, string? Message)
{
    /// <summary>Längere Daten verwirft <see cref="Parse"/>.</summary>
    public const int MaxDataLength = 4096;

    /// <summary>Höchstlänge von <see cref="Message"/> in Zeichen (mit „…“).</summary>
    public const int MaxMessageLength = 200;

    /// <summary>Liest die Daten einer Meldung (ohne „7501;“); ungültig → null, wirft nie.</summary>
    public static ProgramStatus? Parse(string? data)
    {
        if (string.IsNullOrEmpty(data) || data.Length > MaxDataLength) return null;

        ReadOnlySpan<char> state = default, kind = default, progress = default, msg = default;
        bool hasState = false, hasKind = false, hasProgress = false, hasMsg = false, hasId = false;
        var rest = data.AsSpan();
        while (true)
        {
            var end = rest.IndexOf(':');
            var field = end < 0 ? rest : rest[..end];
            var eq = field.IndexOf('=');
            if (eq > 0)
            {
                var value = field[(eq + 1)..];
                switch (field[..eq])
                {
                    case "state" when !hasState: state = value; hasState = true; break;
                    case "kind" when !hasKind: kind = value; hasKind = true; break;
                    case "progress" when !hasProgress: progress = value; hasProgress = true; break;
                    case "msg" when !hasMsg: msg = value; hasMsg = true; break;
                    case "id": hasId = true; break;
                }
            }
            if (end < 0) break;
            rest = rest[(end + 1)..];
        }

        ProgramState? parsed = state switch
        {
            "idle" => ProgramState.Idle,
            "working" => ProgramState.Working,
            "blocked" => ProgramState.Blocked,
            "done" => ProgramState.Done,
            "error" => ProgramState.Error,
            "clear" => ProgramState.Clear,
            _ => null,
        };
        if (parsed is not { } s) return null;

        string? k = kind switch
        {
            "permission" => "permission",
            "question" => "question",
            "auth" => "auth",
            _ => null,
        };
        return new ProgramStatus(s, k, ReadProgress(progress), hasId, ReadMessage(msg));
    }

    /// <summary>Nur ASCII-Ziffern mit einem Wert von 0 bis 100, sonst null.</summary>
    private static int? ReadProgress(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return null;
        var value = 0;
        foreach (var c in text)
        {
            if (c is < '0' or > '9') return null;
            value = value * 10 + (c - '0');
            if (value > 100) return null;
        }
        return value;
    }

    /// <summary>Base64 (Auffüllung optional) → strenges UTF-8 → eine Zeile ohne Steuerzeichen; ungültig oder leer → null.</summary>
    private static string? ReadMessage(ReadOnlySpan<char> base64)
    {
        if (base64.IsEmpty || base64.Length % 4 == 1) return null;
        var padding = (4 - base64.Length % 4) % 4;
        var chars = new char[base64.Length + padding];
        base64.CopyTo(chars);
        chars.AsSpan(base64.Length).Fill('=');

        var bytes = new byte[chars.Length / 4 * 3];
        if (!Convert.TryFromBase64Chars(chars, bytes, out var byteCount)) return null;

        var text = new char[byteCount];
        if (Utf8.ToUtf16(bytes.AsSpan(0, byteCount), text, out _, out var charCount, replaceInvalidSequences: false)
            != OperationStatus.Done)
            return null;

        var line = TextUtil.CleanLine(new string(text, 0, charCount), MaxMessageLength);
        return line.Length == 0 ? null : line;
    }
}
