// ExplorerArgument.cs – Befehlszeilen-Argument für explorer.exe aus einem geprüften Ordnerpfad
// Stand: 2026-11-25
namespace ClaudeCockpit.Core.Files;

public static class ExplorerArgument
{
    /// <summary>Das Argument für <paramref name="checkedFolder"/> (Pfad nach der Pfadregel): in Anführungszeichen, ohne
    /// Schrägstrich am Ende außer bei <c>X:\</c>. Enthält der Pfad ein Anführungszeichen oder ist er leer → null.</summary>
    public static string? For(string? checkedFolder)
    {
        if (string.IsNullOrEmpty(checkedFolder) || checkedFolder.Contains('"')) return null;
        var folder = checkedFolder;
        while (folder.Length > 3 && folder.EndsWith('\\')) folder = folder[..^1];
        return "\"" + folder + "\"";
    }
}
