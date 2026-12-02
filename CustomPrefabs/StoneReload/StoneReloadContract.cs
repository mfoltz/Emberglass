#nullable enable

using System.Security.Cryptography;
using System.Text.Json;

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed record StonePresentation(ClientReady Ready, int RequestIndex, int RequestVersion, bool StockBound)
{
    internal bool Matches(ClientReady expected) =>
        Ready == expected && RequestIndex > 0 && RequestVersion > 0 && StockBound;
}

internal sealed record InventoryReadPermit(StoneIndexReceipt Server, string ClientReadyHash, string PresentationHash, long DeadlineTicks)
{
    internal bool Matches(StoneIndexReceipt expected, long now) =>
        Server == expected && Probe.IsNonce(ClientReadyHash) && Probe.IsNonce(PresentationHash)
        && DeadlineTicks > now && DeadlineTicks - now <= TimeSpan.FromMinutes(5).Ticks;
}

internal sealed record SealedInventoryReadPermit(InventoryReadPermit Body, string MAC)
{
    internal static SealedInventoryReadPermit Create(InventoryReadPermit permit, byte[] key) =>
        new(permit, Convert.ToHexString(HMACSHA256.HashData(key, JsonSerializer.SerializeToUtf8Bytes(permit))));

    internal bool Authentic(byte[] key) => Body != null && key.Length == 32 && Probe.IsNonce(MAC)
        && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(MAC), Convert.FromHexString(Create(Body, key).MAC));
}

internal sealed record LoadedStoneStack(InventoryReadPermit Permit, string Platform, int UserIndex, int UserVersion,
    int CharacterIndex, int CharacterVersion, int InventoryIndex, int InventoryVersion, int Slot, int Guid, int Amount)
{
    internal const ulong ExpectedPlatform = 76561198004949073;
    internal const int InventoryLimit = 64;

    internal bool Matches(InventoryReadPermit expected) =>
        Permit == expected && Platform == ExpectedPlatform.ToString(System.Globalization.CultureInfo.InvariantCulture)
        && UserIndex > 0 && UserVersion > 0 && CharacterIndex > 0 && CharacterVersion > 0
        && InventoryIndex > 0 && InventoryVersion > 0 && Slot is >=0 and < InventoryLimit
        && Guid == expected.Server.Guid && Amount == 1;
}
