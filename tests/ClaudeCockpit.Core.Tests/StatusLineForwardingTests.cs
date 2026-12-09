// StatusLineForwardingTests.cs – Tests der Konfiguration, Aufrufform und Anfrage des Weiterleiters der Statuszeile
// Stand: 2026-12-09
using System.Text;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatusLineForwardingTests
{
    private const string UserCommand = "echo \"a b\" ~ $HOME";

    [Theory]
    [InlineData("echo \"a b\" ~ $HOME ä \\ 'x'")]
    [InlineData(null)]
    public void Config_Rundreise(string? command)
    {
        var config = new ForwarderConfig("http://127.0.0.1:51234", "tok-123", command);

        var back = StatusLineForwarding.FromJson(StatusLineForwarding.ToJson(config));

        Assert.Equal(config, back);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"token\":\"t\"}")]
    [InlineData("{\"baseUrl\":\"http://127.0.0.1:1\"}")]
    [InlineData("{\"baseUrl\":1,\"token\":\"t\"}")]
    [InlineData("{\"baseUrl\":\"\",\"token\":\"t\"}")]
    [InlineData("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"\"}")]
    [InlineData("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"t\",\"userCommand\":5}")]
    [InlineData("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"\\ud800\"}")]
    [InlineData("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"t\",\"userCommand\":\"a\\udc00\"}")]
    public void FromJson_kaputt_null(string? json)
    {
        Assert.Null(StatusLineForwarding.FromJson(json));
    }

    [Fact]
    public void FromJson_mit_einsamem_Ersatzzeichen_im_Text_null()
    {
        // Ein einsames Ersatzzeichen direkt in der Zeichenkette (kein JSON-Escape) als eigener Fall: In Theory-Daten
        // übernimmt xUnit es nicht sauber in den Testnamen.
        Assert.Null(StatusLineForwarding.FromJson("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"\ud800\"}"));
    }

    [Fact]
    public void FromJson_ohne_oder_mit_null_Befehl_hat_keinen_Befehl()
    {
        Assert.Equal(new ForwarderConfig("http://127.0.0.1:1", "t", null),
            StatusLineForwarding.FromJson("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"t\"}"));
        Assert.Equal(new ForwarderConfig("http://127.0.0.1:1", "t", null),
            StatusLineForwarding.FromJson("{\"baseUrl\":\"http://127.0.0.1:1\",\"token\":\"t\",\"userCommand\":null}"));
    }

    [Fact]
    public void CommandFor_mit_Schraegstrichen_und_Anfuehrungszeichen()
    {
        var command = StatusLineForwarding.CommandFor(@"C:\Users\a b\x.exe", @"C:\Users\a b\Sitzung ü\statusline.json", gitBash: true);

        Assert.Equal("'C:/Users/a b/x.exe' 'C:/Users/a b/Sitzung ü/statusline.json'", command);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CommandFor_sichere_Pfade_ohne_Anfuehrungszeichen(bool gitBash)
    {
        var command = StatusLineForwarding.CommandFor(@"C:\Users\NUTZER~1\AppData\Local\Programs\Claude-Cockpit_1.0+x\cockpit-statusline.exe",
            @"C:\Users\NUTZER~1\AppData\Local\ClaudeCockpit\sessions\a.b-c\statusline.json", gitBash);

        Assert.Equal("C:/Users/NUTZER~1/AppData/Local/Programs/Claude-Cockpit_1.0+x/cockpit-statusline.exe " +
                     "C:/Users/NUTZER~1/AppData/Local/ClaudeCockpit/sessions/a.b-c/statusline.json", command);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Claude Cockpit\x.exe", @"C:\s\statusline.json")]
    [InlineData(@"C:\x\x.exe", @"C:\Users\Jörg\statusline.json")]
    [InlineData(@"C:\x\x.exe", @"C:\a$b\statusline.json")]
    public void CommandFor_ohne_Git_Bash_und_unsicherem_Pfad_null(string exe, string config)
    {
        Assert.Null(StatusLineForwarding.CommandFor(exe, config, gitBash: false));
    }

    [Fact]
    public void CommandFor_Dollar_Backtick_und_Hochkomma_in_einfachen_Anfuehrungszeichen()
    {
        var command = StatusLineForwarding.CommandFor(@"C:\Users\a$HOME\x.exe", @"C:\s\`id` it's\statusline.json", gitBash: true);

        Assert.Equal("'C:/Users/a$HOME/x.exe' 'C:/s/`id` it'\\''s/statusline.json'", command);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Git\usr\bin\bash.exe")]
    [InlineData(@"C:\Program Files\Git\bin\BASH.EXE")]
    [InlineData(@"C:\msys64\usr\bin\sh.exe")]
    public void ShellCommand_bash(string shell)
    {
        var (fileName, arguments) = StatusLineForwarding.ShellCommand(shell, UserCommand);

        Assert.Equal(shell, fileName);
        Assert.Equal(["-c", UserCommand], arguments);
    }

    [Fact]
    public void ShellCommand_cmd()
    {
        var (fileName, arguments) = StatusLineForwarding.ShellCommand(@"C:\WINDOWS\system32\cmd.exe", UserCommand);

        Assert.Equal(@"C:\WINDOWS\system32\cmd.exe", fileName);
        Assert.Equal(["/d", "/s", "/c", UserCommand], arguments);
    }

    [Theory]
    [InlineData(@"C:\Program Files\PowerShell\7\pwsh.exe")]
    [InlineData(@"C:\WINDOWS\System32\WindowsPowerShell\v1.0\powershell.exe")]
    public void ShellCommand_PowerShell(string shell)
    {
        var (fileName, arguments) = StatusLineForwarding.ShellCommand(shell, UserCommand);

        Assert.Equal(shell, fileName);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", UserCommand], arguments);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Claude\claude.exe")]
    [InlineData("")]
    public void ShellCommand_unbekannt_mit_Git_Bash_wie_bash(string shell)
    {
        const string gitBash = @"D:\Werkzeuge\Git\bin\bash.exe";

        var (fileName, arguments) = StatusLineForwarding.ShellCommand(shell, UserCommand, () => gitBash);

        Assert.Equal(gitBash, fileName);
        Assert.Equal(["-c", UserCommand], arguments);
    }

    [Fact]
    public void ShellCommand_unbekannt_ohne_Git_Bash_mit_Windows_PowerShell()
    {
        var (fileName, arguments) = StatusLineForwarding.ShellCommand(@"C:\x\node.exe", UserCommand, () => null);

        Assert.Equal(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), fileName);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", UserCommand], arguments);
    }

    [Fact]
    public void FindGitBash_nimmt_CLAUDE_CODE_GIT_BASH_PATH_nur_wenn_die_Datei_da_ist()
    {
        using var dir = new TempDir();
        var bash = dir.Combine("bash.exe");
        File.WriteAllBytes(bash, []);

        Assert.Equal(bash, StatusLineForwarding.FindGitBash(name => name == "CLAUDE_CODE_GIT_BASH_PATH" ? bash : null));
        Assert.Null(StatusLineForwarding.FindGitBash(name => name switch
        {
            "CLAUDE_CODE_GIT_BASH_PATH" => dir.Combine("fehlt.exe"),
            "ProgramFiles" => dir.Combine("nirgends"),
            "LOCALAPPDATA" => dir.Combine("nirgends"),
            _ => null,
        }));
    }

    [Fact]
    public void FindGitBash_sucht_unter_ProgramFiles_und_LOCALAPPDATA()
    {
        using var dir = new TempDir();
        var perUser = dir.Combine("lokal", "Programs", "Git", "bin", "bash.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(perUser)!);
        File.WriteAllBytes(perUser, []);

        Assert.Equal(perUser, StatusLineForwarding.FindGitBash(name => name switch
        {
            "ProgramFiles" => dir.Combine("pf"),
            "LOCALAPPDATA" => dir.Combine("lokal"),
            _ => null,
        }));

        var machine = dir.Combine("pf", "Git", "bin", "bash.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(machine)!);
        File.WriteAllBytes(machine, []);
        Assert.Equal(machine, StatusLineForwarding.FindGitBash(name => name switch
        {
            "ProgramFiles" => dir.Combine("pf"),
            "LOCALAPPDATA" => dir.Combine("lokal"),
            _ => null,
        }));
    }

    [Fact]
    public void Kopfzeilen_und_Pfad_wie_im_HookServer()
    {
        Assert.Equal(HookServer.TokenHeader, StatusLineForwarding.TokenHeader);
        Assert.Equal(HookServer.JobHeader, StatusLineForwarding.JobHeader);
        Assert.Equal("/" + HookPeerRules.StatusLineRoute, StatusLineForwarding.RequestPath);
    }

    [Fact]
    public void BuildRequest_mit_Token_Job_und_Body()
    {
        var body = Encoding.UTF8.GetBytes("{\"a\":\"ä\"}");
        var config = new ForwarderConfig("http://127.0.0.1:51234", "tok-123", "x");

        var request = StatusLineForwarding.BuildRequest(config, @"C:\Users\Jörg\.claude\jobs\abc123", body, out var port);

        Assert.Equal(51234, port);
        var text = Encoding.UTF8.GetString(request!);
        var head = text[..(text.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)];
        Assert.StartsWith("POST /statusline HTTP/1.1\r\n", head);
        Assert.Contains("\r\nHost: 127.0.0.1:51234\r\n", head);
        Assert.Contains("\r\nX-Cockpit-Token: tok-123\r\n", head);
        Assert.Contains("\r\nX-Cockpit-Job: C:\\Users\\Jörg\\.claude\\jobs\\abc123\r\n", head);
        Assert.Contains($"\r\nContent-Length: {body.Length}\r\n", head);
        Assert.Contains("\r\nConnection: close\r\n", head);
        Assert.Equal(body, request![Encoding.UTF8.GetByteCount(head)..]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void BuildRequest_ohne_Job_mit_leerer_Kopfzeile(string? jobDir)
    {
        var request = StatusLineForwarding.BuildRequest(new ForwarderConfig("http://127.0.0.1:1", "t", null), jobDir, [], out _);

        Assert.Contains("\r\nX-Cockpit-Job: \r\n", Encoding.UTF8.GetString(request!));
    }

    [Fact]
    public void BuildRequest_Steuerzeichen_im_Job_brechen_keine_Kopfzeile_auf()
    {
        var request = StatusLineForwarding.BuildRequest(new ForwarderConfig("http://127.0.0.1:1", "t", null),
            "C:\\jobs\\a\r\nX-Evil: 1", [], out _);

        var text = Encoding.UTF8.GetString(request!);
        Assert.Contains("\r\nX-Cockpit-Job: C:\\jobs\\aX-Evil: 1\r\n", text);
        Assert.DoesNotContain("\r\nX-Evil", text);
    }

    [Theory]
    [InlineData("http://example.com:80")]
    [InlineData("http://localhost:51234")]
    [InlineData("http://10.0.0.1:51234")]
    [InlineData("https://127.0.0.1:51234")]
    [InlineData("http://[::1]:51234")]
    [InlineData("kein Link")]
    [InlineData("")]
    public void BuildRequest_nur_an_127_0_0_1(string baseUrl)
    {
        Assert.Null(StatusLineForwarding.BuildRequest(new ForwarderConfig(baseUrl, "t", null), null, [], out _));
    }

    [Fact]
    public void BuildRequest_Token_mit_Steuerzeichen_oder_ausserhalb_ASCII_sendet_nichts()
    {
        foreach (var token in new[] { "t\r\nX-Evil: 1", "t\u0000", "t\u007f", "tö" })
            Assert.Null(StatusLineForwarding.BuildRequest(new ForwarderConfig("http://127.0.0.1:1", token, null), null, [], out _));
    }

    [Fact]
    public void Statuszeile_der_Antwort_ist_da_ab_dem_ersten_Zeilenende()
    {
        // Der HookServer schreibt die 200 und verarbeitet danach; der Weiterleiter hört auf,
        // sobald die Statuszeile ganz da ist, statt auf das Ende der Verbindung zu warten.
        Assert.True(StatusLineForwarding.HasResponseLine("HTTP/1.1 200 OK\r\n"u8));
        Assert.True(StatusLineForwarding.HasResponseLine("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"u8));
        Assert.True(StatusLineForwarding.HasResponseLine("HTTP/1.1 401 Unauthorized\n"u8));
        Assert.False(StatusLineForwarding.HasResponseLine("HTTP/1.1 200 O"u8));
        Assert.False(StatusLineForwarding.HasResponseLine([]));
    }
}