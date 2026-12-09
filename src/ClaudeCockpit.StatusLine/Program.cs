// Program.cs – Weiterleiter der Statuszeile cockpit-statusline.exe
// Stand: 2026-11-10
using ClaudeCockpit.Core.Usage;
using ClaudeCockpit.StatusLine;

var input = Forwarder.ReadInput();
var config = args.Length > 0 ? Forwarder.LoadConfig(args[0]) : null;
var post = config is null
    ? Task.CompletedTask
    : Task.Run(() => Forwarder.PostAsync(config, Environment.GetEnvironmentVariable(StatusLineForwarding.JobDirVariable), input));
var exitCode = config?.UserCommand is { } command ? Forwarder.RunUserCommand(command, input) : 0;
try { post.Wait(StatusLineForwarding.FinalWait); }
catch (AggregateException) { }
return exitCode;
