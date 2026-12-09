// PtyStartInfo.cs – was PtySession.Start in der Pseudokonsole startet
// Stand: 2026-10-20

namespace ClaudeCockpit.Pty;

public sealed record PtyStartInfo(
    string CommandLine,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    short Cols,
    short Rows);
