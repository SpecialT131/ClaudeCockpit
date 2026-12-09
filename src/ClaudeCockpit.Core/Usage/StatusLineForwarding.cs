// StatusLineForwarding.cs – Konfiguration, Aufrufform, Shell-Wahl und Anfrage des Weiterleiters der Statuszeile
// Zweck: Das Cockpit trägt in der Sitzungsdatei als statusLine.command den Weiterleiter ein und
//        schreibt daneben statusline.json (ForwarderConfig: Basis-URL des HookServers, Token, Befehl des Nutzers). Der
//        Weiterleiter liest sie, schickt Claudes Eingabe an POST /statusline (BuildRequest) und führt den Befehl des
//        Nutzers in derselben Shell aus, aus der Claude ihn aufrief (ShellCommand mit dem Abbild seines Elternprozesses).
//        Die Datei hängt von keinem anderen Typ aus Core ab: Das Projekt src/ClaudeCockpit.StatusLine bindet sie als
//        Verknüpfung ein (NativeAOT, ohne Core); deshalb nur JsonDocument und Utf8JsonWriter (AOT-tauglich) und die
//        Namen der Kopfzeilen als eigene Konstanten (ein Test hält sie gleich mit HookServer).
// Stand: 2026-11-10
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ClaudeCockpit.Core.Usage;

/// <summary>Inhalt von <see cref="StatusLineForwarding.ConfigFileName"/>: Basis-URL des HookServers
/// (<c>http://127.0.0.1:‹port›</c>), sein Token und der Befehl der wirksamen <c>statusLine</c> des Nutzers; null = kein
/// eigener Befehl (Einstellung <c>on</c> ohne Statuszeile des Nutzers), der Weiterleiter gibt dann nichts aus.</summary>
public sealed record ForwarderConfig(string BaseUrl, string Token, string? UserCommand);

public static class StatusLineForwarding
{
    public const string ConfigFileName = "statusline.json";
    public const string ExeName = "cockpit-statusline.exe";

    /// <summary>Pfad im HookServer (<c>"/" + HookPeerRules.StatusLineRoute</c>, Test).</summary>
    public const string RequestPath = "/statusline";

    /// <summary>Wie <c>HookServer.TokenHeader</c> (Test).</summary>
    public const string TokenHeader = "X-Cockpit-Token";

    /// <summary>Wie <c>HookServer.JobHeader</c> (Test).</summary>
    public const string JobHeader = "X-Cockpit-Job";

    /// <summary>Umgebungsvariable mit dem Ordner der Hintergrund-Sitzung (Wert der Kopfzeile <see cref="JobHeader"/>).</summary>
    public const string JobDirVariable = "CLAUDE_JOB_DIR";

    /// <summary>Höchstdauer des Verbindungsaufbaus zum HookServer.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>Höchstdauer der ganzen Anfrage (Verbinden, Senden, Antwort abwarten).</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>So lange wartet der Weiterleiter nach dem Ende des Nutzerbefehls höchstens noch auf die Anfrage.</summary>
    public static readonly TimeSpan FinalWait = TimeSpan.FromMilliseconds(300);

    /// <summary>true, sobald die Statuszeile der Antwort (bis zum ersten Zeilenende, etwa „HTTP/1.1 200 OK“) da ist: Der
    /// HookServer hat die Anfrage dann ganz gelesen. Er schreibt die 200 vor seiner Verarbeitung und schließt erst danach;
    /// auf das Ende der Verbindung zu warten, verzögerte die Statuszeile. Welcher Status
    /// kommt, ist gleich (jeder Fehler bleibt still).</summary>
    public static bool HasResponseLine(ReadOnlySpan<byte> received) => received.IndexOf((byte)'\n') >= 0;

    private static readonly string[] PowerShellArguments = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command"];

    public static string ToJson(ForwarderConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("baseUrl", config.BaseUrl);
            writer.WriteString("token", config.Token);
            if (config.UserCommand is { } command) writer.WriteString("userCommand", command);
            else writer.WriteNull("userCommand");
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Liest <see cref="ConfigFileName"/> streng: null bei leerem oder ungültigem Text, fehlender oder leerer
    /// Basis-URL bzw. fehlendem oder leerem Token, einem Befehl, der weder Text noch null ist, und bei einem einsamen
    /// Ersatzzeichen (System.Text.Json wirft erst beim Lesen; Regel wie Text/Json.cs).</summary>
    public static ForwarderConfig? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (ReadText(root, "baseUrl") is not { Length: > 0 } baseUrl) return null;
            if (ReadText(root, "token") is not { Length: > 0 } token) return null;
            string? command = null;
            if (root.TryGetProperty("userCommand", out var value))
            {
                if (value.ValueKind == JsonValueKind.String) command = value.GetString();
                else if (value.ValueKind != JsonValueKind.Null) return null;
            }
            return new ForwarderConfig(baseUrl, token, command);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static string? ReadText(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary><c>statusLine.command</c> der Sitzungsdatei: beide Pfade mit „/“; bestehen
    /// beide nur aus <c>[A-Za-z0-9._:/~+-]</c>, ohne Anführungszeichen (läuft in bash, PowerShell und cmd); sonst mit
    /// <paramref name="gitBash"/> in einfachen Anführungszeichen für bash (ein „'“ wird zu <c>'\''</c>), ohne Git Bash
    /// null – dann ist keine Weiterleitung möglich.</summary>
    /// <param name="gitBash">Git Bash ist vorhanden, Claude ruft die Statuszeile also über bash auf.</param>
    public static string? CommandFor(string forwarderExe, string configPath, bool gitBash)
    {
        var exe = forwarderExe.Replace('\\', '/');
        var config = configPath.Replace('\\', '/');
        if (IsBareWord(exe) && IsBareWord(config)) return exe + " " + config;
        return gitBash ? BashQuote(exe) + " " + BashQuote(config) : null;
    }

    private static bool IsBareWord(string path)
    {
        if (path.Length == 0) return false;
        foreach (var c in path)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '/' or '~' or '+' or '-')) return false;
        }
        return true;
    }

    private static string BashQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>Programm und Argumente, mit denen der Weiterleiter <paramref name="userCommand"/> ausführt; Regeln im
    /// Kopf der Datei. <paramref name="shellImagePath"/> = Abbild des Elternprozesses, "" = unbekannt.</summary>
    public static (string FileName, IReadOnlyList<string> Arguments) ShellCommand(string shellImagePath, string userCommand) =>
        ShellCommand(shellImagePath, userCommand, FindGitBash);

    internal static (string FileName, IReadOnlyList<string> Arguments) ShellCommand(string shellImagePath, string userCommand,
        Func<string?> findGitBash)
    {
        switch (Path.GetFileName(shellImagePath).ToUpperInvariant())
        {
            case "BASH.EXE":
            case "SH.EXE":
                return (shellImagePath, ["-c", userCommand]);
            case "PWSH.EXE":
            case "POWERSHELL.EXE":
                return (shellImagePath, [.. PowerShellArguments, userCommand]);
            case "CMD.EXE":
                return (shellImagePath, ["/d", "/s", "/c", userCommand]);
        }
        if (findGitBash() is { } gitBash) return (gitBash, ["-c", userCommand]);
        return (Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            [.. PowerShellArguments, userCommand]);
    }

    /// <summary>Git Bash für den Rückfall von <see cref="ShellCommand(string, string)"/> (Reihenfolge im Kopf der Datei);
    /// null = keins gefunden.</summary>
    public static string? FindGitBash() => FindGitBash(Environment.GetEnvironmentVariable);

    internal static string? FindGitBash(Func<string, string?> environment)
    {
        if (environment("CLAUDE_CODE_GIT_BASH_PATH") is { Length: > 0 } configured && File.Exists(configured)) return configured;
        foreach (var (variable, relative) in new[] { ("ProgramFiles", @"Git\bin\bash.exe"), ("LOCALAPPDATA", @"Programs\Git\bin\bash.exe") })
        {
            if (environment(variable) is not { Length: > 0 } root) continue;
            var candidate = Path.Combine(root, relative);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Rohe HTTP-Anfrage <c>POST /statusline</c> mit <paramref name="body"/> (Claudes Eingabe, unverändert);
    /// <paramref name="port"/> = Port des HookServers. null (und Port 0), wenn die Basis-URL nicht
    /// <c>http://127.0.0.1:‹port›</c> ist oder das Token nicht in eine Kopfzeile passt (Kopf der Datei).</summary>
    public static byte[]? BuildRequest(ForwarderConfig config, string? jobDir, ReadOnlySpan<byte> body, out int port)
    {
        ArgumentNullException.ThrowIfNull(config);
        port = 0;
        if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme != Uri.UriSchemeHttp ||
            baseUri.Host != "127.0.0.1" || !IsHeaderValue(config.Token))
        {
            return null;
        }

        var job = new StringBuilder(jobDir?.Length ?? 0);
        foreach (var c in jobDir ?? "")
        {
            if (!char.IsControl(c)) job.Append(c);
        }
        var path = baseUri.AbsolutePath.TrimEnd('/') + RequestPath;
        var head = string.Create(CultureInfo.InvariantCulture,
            $"POST {path} HTTP/1.1\r\nHost: 127.0.0.1:{baseUri.Port}\r\n{TokenHeader}: {config.Token}\r\n{JobHeader}: {job}\r\n" +
            $"Content-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        var headBytes = Encoding.UTF8.GetBytes(head);
        var request = new byte[headBytes.Length + body.Length];
        headBytes.CopyTo(request, 0);
        body.CopyTo(request.AsSpan(headBytes.Length));
        port = baseUri.Port;
        return request;
    }

    private static bool IsHeaderValue(string value)
    {
        foreach (var c in value)
        {
            if (c < 0x20 || c > 0x7E) return false;
        }
        return true;
    }
}
