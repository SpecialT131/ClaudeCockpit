// WindowsCommandLine.cs – baut eine Befehlszeile für CreateProcessW (Regeln von CommandLineToArgvW)
// Zweck: Argumente des Nutzers (z. B. „--continue“, Pfade mit Leerzeichen, Prompts mit
//        Anführungszeichen) unverändert an claude.exe durchreichen; beim Rückfall über cmd.exe (BuildViaCmd) so,
//        dass cmd.exe die Zeile unverändert an den Starter gibt.
// Stand: 2026-10-20
using System.Text;

namespace ClaudeCockpit.Core.Launch;

public static class WindowsCommandLine
{
    public static string Build(string executable, IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        sb.Append(Quote(executable));
        foreach (var a in args)
        {
            sb.Append(' ');
            sb.Append(Quote(a));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Befehlszeile für den Rückfall über cmd.exe: <c>cmd.exe /d /s /c ""starter" args"</c>. cmd.exe zerlegt die Zeile
    /// hinter /c nicht nach den argv-Regeln: Ohne /s entfernt es das erste und das letzte Anführungszeichen, sobald
    /// es mehr als zwei sind oder zwischen ihnen eines von <c>&amp;&lt;&gt;()@^|</c> steht (<c>cmd /?</c>, Regeln 1
    /// und 2) – ein Starter mit Leerzeichen im Pfad scheiterte dann an einem Argument in Anführungszeichen. Mit /s
    /// entfernt es genau das äußere Paar, der Rest geht unverändert an den Starter. Der Starter steht immer in
    /// Anführungszeichen (ein Pfad enthält keine), die Argumente wie bei <see cref="Build"/>; %, ^ und &amp; außerhalb
    /// von Anführungszeichen kann cmd.exe trotzdem verändern.
    /// </summary>
    public static string BuildViaCmd(string comSpec, string script, IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        sb.Append(Quote(comSpec));
        sb.Append(" /d /s /c \"\"");
        sb.Append(script);
        sb.Append('"');
        foreach (var a in args)
        {
            sb.Append(' ');
            sb.Append(Quote(a));
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Setzt ein einzelnes Argument so, dass CommandLineToArgvW es exakt zurückliefert.</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '\n', '\v', '"']) < 0) return arg;

        var sb = new StringBuilder();
        sb.Append('"');
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
            }
            else
            {
                sb.Append('\\', backslashes);
                sb.Append(c);
            }
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>Gegenstück zum Testen: zerlegt nach den CommandLineToArgvW-Regeln (vereinfachte Fassung).</summary>
    internal static List<string> Split(string commandLine)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (c == '\\')
            {
                var start = i;
                while (i < commandLine.Length && commandLine[i] == '\\') i++;
                var count = i - start;
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    current.Append('\\', count / 2);
                    if (count % 2 == 1) { current.Append('"'); }
                    else { inQuotes = !inQuotes; }
                    hasToken = true;
                }
                else
                {
                    current.Append('\\', count);
                    i--;
                    hasToken = true;
                }
                continue;
            }
            if (c == '"') { inQuotes = !inQuotes; hasToken = true; continue; }
            if (!inQuotes && (c == ' ' || c == '\t'))
            {
                if (hasToken) { result.Add(current.ToString()); current.Clear(); hasToken = false; }
                continue;
            }
            current.Append(c);
            hasToken = true;
        }
        if (hasToken) result.Add(current.ToString());
        return result;
    }
}
