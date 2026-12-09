// HookToken.cs – Token, das der HookServer in jeder Anfrage von Claudes Hooks prüft (Kopf X-Cockpit-Token)
// Stand: 2026-10-22
using System.Security.Cryptography;

namespace ClaudeCockpit.Core.Hooks;

public static class HookToken
{
    /// <summary>Länge des Tokens in Byte (vor der Hex-Darstellung).</summary>
    public const int ByteLength = 32;

    /// <summary>Neues zufälliges Token: 64 Zeichen <c>[0-9a-f]</c>.</summary>
    public static string Create() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(ByteLength));
}
