// Forwarder.cs – die Schritte des Weiterleiters cockpit-statusline.exe: Eingabe, Konfiguration, Anfrage an den HookServer,
//                Befehl des Nutzers
// Zweck: Aus Program.cs herausgelöst.
//        PostAsync schickt Claudes Eingabe als rohes HTTP an POST /statusline des HookServers (Token, X-Cockpit-Job immer,
//        leer ohne CLAUDE_JOB_DIR; Verbindungsaufbau ≤ 200 ms, alles ≤ 500 ms; jeder Fehler still). RunUserCommand führt
//        den Befehl des Nutzers in derselben Shell aus, aus der Claude ihn aufrief (ShellProcess).
//        PostAsync hört auf, sobald die Statuszeile der Antwort gelesen ist (StatusLineForwarding.HasResponseLine), bei
//        Verbindungsende oder an der Frist – nicht erst, wenn der HookServer nach seiner Verarbeitung schließt.
// Stand: 2026-11-10
using System.Net;
using System.Net.Sockets;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.StatusLine;

internal static class Forwarder
{
    private const int SioTcpInitialRto = unchecked((int)0x98000011);

    /// <summary>TCP_INITIAL_RTO_PARAMETERS: Rtt = 0xFFFF (vom System), MaxSynRetransmissions = 0xFE (keine
    /// Wiederholung), ein Byte Füllung (Kopf der Datei).</summary>
    private static readonly byte[] NoSynRetransmissions = [0xFF, 0xFF, 0xFE, 0x00];

    internal static byte[] ReadInput()
    {
        try
        {
            using var stdin = Console.OpenStandardInput();
            using var buffer = new MemoryStream();
            stdin.CopyTo(buffer);
            return buffer.ToArray();
        }
        catch (IOException)
        {
            return [];
        }
    }

    internal static ForwarderConfig? LoadConfig(string path)
    {
        try
        {
            return StatusLineForwarding.FromJson(File.ReadAllText(path));
        }
        catch (Exception)
        {
            return null;   // fehlt, gesperrt oder kein gültiger Pfad: wie ohne Konfiguration
        }
    }

    /// <summary>Schickt die Eingabe an den HookServer und wartet, bis die Statuszeile seiner Antwort da ist (dann ist sie
    /// gelesen), die Verbindung endet oder <see cref="StatusLineForwarding.RequestTimeout"/> abläuft. Jeder Fehler bleibt
    /// still.</summary>
    internal static async Task PostAsync(ForwarderConfig config, string? jobDir, byte[] input)
    {
        try
        {
            if (StatusLineForwarding.BuildRequest(config, jobDir, input, out var port) is not { } request) return;
            using var total = new CancellationTokenSource(StatusLineForwarding.RequestTimeout);
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { socket.IOControl(SioTcpInitialRto, NoSynRetransmissions, null); }
            catch (SocketException) { }   // ohne die Einstellung greift nur die Grenze für den Verbindungsaufbau
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(total.Token))
            {
                connect.CancelAfter(StatusLineForwarding.ConnectTimeout);
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), connect.Token).ConfigureAwait(false);
            }
            for (var sent = 0; sent < request.Length;)
                sent += await socket.SendAsync(request.AsMemory(sent), SocketFlags.None, total.Token).ConfigureAwait(false);
            var answer = new byte[512];
            for (var filled = 0; filled < answer.Length;)
            {
                var n = await socket.ReceiveAsync(answer.AsMemory(filled), SocketFlags.None, total.Token).ConfigureAwait(false);
                if (n == 0) break;   // Verbindung zu
                filled += n;
                if (StatusLineForwarding.HasResponseLine(answer.AsSpan(0, filled))) break;   // beantwortet: nicht auf das Schließen warten
            }
        }
        catch (Exception)
        {
            // still: Cockpit beendet, falsches Token, Zeit abgelaufen – die Statuszeile des Nutzers geht vor
        }
    }

    internal static int RunUserCommand(string command, byte[] input)
    {
        var (fileName, arguments) = StatusLineForwarding.ShellCommand(ShellProcess.ParentImagePath() ?? "", command);
        return ShellProcess.Run(fileName, CommandLine(fileName, arguments), input);
    }

    /// <summary>Befehlszeile für CreateProcessW: Argumente nach den Regeln von CommandLineToArgvW
    /// (WindowsCommandLine), so wie Claude die Shell aufruft. Für
    /// cmd.exe bleibt der Befehl Zeichen für Zeichen in einem äußeren Paar Anführungszeichen, das /s entfernt (cmd.exe
    /// zerlegt die Zeile hinter /c nicht nach den argv-Regeln, <c>cmd /?</c>); so startet auch Node.js eine Shell über
    /// cmd.exe (child_process, <c>shell</c> mit <c>windowsVerbatimArguments</c>).</summary>
    private static string CommandLine(string fileName, IReadOnlyList<string> arguments) =>
        Path.GetFileName(fileName).Equals("cmd.exe", StringComparison.OrdinalIgnoreCase) && arguments is ["/d", "/s", "/c", var command]
            ? WindowsCommandLine.Quote(fileName) + " /d /s /c \"" + command + "\""
            : WindowsCommandLine.Build(fileName, arguments);
}
