// StarterCommandLine.cs – schneidet aus der Befehlszeile des Starters den Rest nach dem Programm-Argument (argv[0]).
// Zweck: Der Starter reicht den Rest unverändert an ClaudeCockpit.exe weiter. Regeln für argv[0] wie bei
//        CommandLineToArgvW: beginnt es mit ", endet es am nächsten " (ohne Maskierung), sonst am ersten Leerzeichen
//        oder Tab; danach werden Leerzeichen und Tabs übersprungen. Der Rest bleibt Zeichen für Zeichen.
// Stand: 2026-11-09
namespace ClaudeCockpit.Starter;

internal static class StarterCommandLine
{
    public static string Rest(string commandLine)
    {
        int i = 0;
        if (commandLine.Length > 0 && commandLine[0] == '"')
        {
            int close = commandLine.IndexOf('"', 1);
            i = close < 0 ? commandLine.Length : close + 1;
        }
        else
        {
            while (i < commandLine.Length && commandLine[i] != ' ' && commandLine[i] != '\t') i++;
        }
        while (i < commandLine.Length && (commandLine[i] == ' ' || commandLine[i] == '\t')) i++;
        return commandLine.Substring(i);
    }
}
