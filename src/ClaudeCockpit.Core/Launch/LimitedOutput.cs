// LimitedOutput.cs – liest die Ausgabe eines Werkzeugs (git, Claude-CLI) bis zu einer Bytegrenze
// Zweck: der Teil des gemeinsamen Läufers für Werkzeugprozesse, der ohne Prozess testbar ist.
//        Vorher stand dieselbe Schleife zweimal, in GitService (32 MiB, Blöcke zu 80 KiB) und ClaudeCliRunner (1 MiB,
//        Blöcke zu 16 KiB).
// Stand: 2026-11-07
namespace ClaudeCockpit.Core.Launch;

public static class LimitedOutput
{
    /// <summary>Alles aus <paramref name="stream"/> bis zu <paramref name="maxBytes"/> Bytes; darüber
    /// <paramref name="overflow"/> und null (Kopf).</summary>
    public static async Task<MemoryStream?> ReadAsync(Stream stream, int maxBytes, int bufferSize, Action overflow)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(overflow);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        var buffer = new MemoryStream();
        var chunk = new byte[bufferSize];
        int read;
        while ((read = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                overflow();
                return null;
            }
            buffer.Write(chunk, 0, read);
        }
        return buffer;
    }
}
