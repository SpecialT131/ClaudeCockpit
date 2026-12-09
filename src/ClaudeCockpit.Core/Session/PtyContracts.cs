// PtyContracts.cs – Schnittstellen zwischen Sitzungssteuerung, Pseudokonsole und Oberfläche
// Stand: 2026-10-20
namespace ClaudeCockpit.Core.Session;

/// <summary>Ein Prozess in einer Pseudokonsole (Vertrag im Kopf der Datei).</summary>
public interface IPtyProcess : IAsyncDisposable
{
    /// <summary>Ausgabe (UTF-8) auf dem Lese-Thread; der Puffer gilt nur während des Aufrufs.</summary>
    event Action<ReadOnlyMemory<byte>>? Output;

    /// <summary>Ende mit Exit-Code: genau einmal, nach der letzten <see cref="Output"/>, nie auf dem UI-Thread.</summary>
    event Action<int>? Exited;

    /// <summary>Startet Lesen und Warten auf das Prozessende; erst danach feuern die Ereignisse.</summary>
    void Run();

    void Write(string text);

    void WriteBytes(ReadOnlySpan<byte> data);

    void Resize(int cols, int rows);

    Task CloseAsync(TimeSpan wait);
}

/// <summary>Startet einen <see cref="IPtyProcess"/> nach Plan.</summary>
public interface IPtyLauncher
{
    /// <summary>Startet den Prozess mit der Größe <paramref name="cols"/> × <paramref name="rows"/>; liest noch nicht.</summary>
    /// <exception cref="Exception">wenn der Prozess nicht startet (z. B. <c>Win32Exception</c> aus <c>PtySession.Start</c>).</exception>
    IPtyProcess Start(LaunchPlan plan, int cols, int rows);
}

/// <summary>Nachrichten an die Oberfläche (JSON aus <c>HostMessages</c>).</summary>
public interface IBridgeSink
{
    /// <summary>Nur auf dem UI-Thread aufrufen.</summary>
    void Send(string json);
}
