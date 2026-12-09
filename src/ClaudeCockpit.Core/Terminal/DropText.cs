// DropText.cs – Text, den das Cockpit für ins Terminal gezogene Dateien einfügt
// Stand: 2026-10-20
namespace ClaudeCockpit.Core.Terminal;

public static class DropText
{
    public static string Format(IReadOnlyList<string> paths) =>
        string.Join(' ', paths.Select(p => p.Contains(' ') ? $"\"{p}\"" : p));
}
