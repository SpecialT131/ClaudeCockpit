// Program.cs – Einstieg von cockpit-update.exe
// Zweck: Setzt die Priorität auf Normal, liest die Befehlszeile (UpdateHelperArgs.Parse) und führt den Ablauf aus (UpdateHelperRun.Run).
//        Bei falschen Argumenten nur eine Protokollzeile und Exit 2 (der Auslöser übergibt nie falsche Argumente, daher
//        keine MessageBox). Exit-Code = UpdateHelperExit. Die Sprache bleibt Deutsch: Program.cs wählt keine andere (UiText-Voreinstellung).
// Stand: 2026-12-17
using System.Diagnostics;
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Updater;

try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal; }
catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }

var platform = new UpdaterPlatform();
var parsed = UpdateHelperArgs.Parse(args, out var error);
if (parsed is null)
{
    platform.Log("Ungültige Argumente: " + error); // de: Protokoll
    return (int)UpdateHelperExit.BadArguments;
}
return (int)UpdateHelperRun.Run(parsed, platform);
