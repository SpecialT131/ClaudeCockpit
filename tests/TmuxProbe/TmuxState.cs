// TmuxState.cs – Zustand des Ersatzes tmux.exe zwischen den Aufrufen: state.json
// Stand: 2026-11-15
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TmuxProbe;

internal sealed class TmuxState
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public int Version { get; set; } = 1;
    public Dictionary<string, TmuxServer> Servers { get; set; } = new(StringComparer.Ordinal);
    public List<TeammateRecord> Started { get; set; } = [];

    internal static TmuxState Load(string path)
    {
        if (!File.Exists(path)) return new TmuxState();
        var text = File.ReadAllText(path);
        try
        {
            return JsonSerializer.Deserialize<TmuxState>(text, Options) ?? throw new InvalidDataException("state.json ist leer.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"state.json ist kein gültiger Zustand ({ex.Message}).", ex);
        }
    }

    internal void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

internal sealed class TmuxServer
{
    public int NextPane { get; set; }
    public int NextWindow { get; set; }
    public List<TmuxSession> Sessions { get; set; } = [];
}

internal sealed class TmuxSession
{
    public string Name { get; set; } = "";
    public List<TmuxWindow> Windows { get; set; } = [];
}

internal sealed class TmuxWindow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Layout { get; set; }
    public Dictionary<string, string> Options { get; set; } = new(StringComparer.Ordinal);
    public List<TmuxPane> Panes { get; set; } = [];
}

internal sealed class TmuxPane
{
    public string Id { get; set; } = "";
    public string Command { get; set; } = "";
    public string? Title { get; set; }
    public Dictionary<string, string> Options { get; set; } = new(StringComparer.Ordinal);
    public int Respawns { get; set; }
    /// <summary>Index in <see cref="TmuxState.Started"/> des Teammates, der gerade in dieser Pane läuft (Lauf B).</summary>
    public int? Teammate { get; set; }
}

internal sealed class TeammateRecord
{
    public string Socket { get; set; } = "";
    public string Pane { get; set; } = "";
    public int Pid { get; set; }
    public long CreationFileTimeUtc { get; set; }
    public string StartedAt { get; set; } = "";
    public string? AgentName { get; set; }
    public string? AgentId { get; set; }
    public string Program { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string? EndedAt { get; set; }
    public string? EndedBy { get; set; }
}
