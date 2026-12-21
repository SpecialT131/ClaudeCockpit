// Stand: 2026-12-21
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ClaudeCockpit.Core.Handover;

/// <summary>Ergebnis einer Entscheidung: Text für Claude (<c>null</c> = stumm), neuer Zustand, Code fürs Protokoll.</summary>
public sealed record HandoverDecision(string? Context, HandoverState State, string Code);

/// <summary>Codes im Protokoll des Programms; nie ein Text, nur Kennungen.</summary>
public static class HandoverCodes
{
    public const string Off = "off";
    public const string Agent = "agent";
    public const string NoSession = "no-session";
    public const string NoFolder = "no-folder";
    public const string NoContext = "no-context";
    public const string Ignored = "ignored";
    public const string None = "none";
    public const string Report = "report";
    public const string Remind = "remind";
    public const string Switch = "switch";
    public const string Line = "line";
    public const string Pointer = "pointer";
    public const string NoReport = "no-report";
    public const string Compact = "compact";
    public const string CockpitGone = "cockpit-gone";
    public const string Busy = "busy";
    public const string TooLarge = "too-large";
    public const string BadArgs = "bad-args";
    public const string Error = "error";
}

public static partial class HandoverRoutine
{
    /// <summary>Höchstzahl der Zeichen je Hinweis.</summary>
    public const int MaxContextChars = 2000;

    /// <summary>Abstand der Erinnerungszeilen über der ersten Wechselstufe.</summary>
    public static readonly TimeSpan LineInterval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Ausgabe des Programms: <c>{"hookSpecificOutput":{"hookEventName":…,"additionalContext":…}}</c>, nie andere Schlüssel;
    /// UTF-8 ohne BOM.
    /// </summary>
    public static byte[] Output(string eventName, string context)
    {
        ArgumentNullException.ThrowIfNull(eventName);
        ArgumentNullException.ThrowIfNull(context);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteStartObject("hookSpecificOutput");
            w.WriteString("hookEventName", eventName);
            w.WriteString("additionalContext", context);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }
}
