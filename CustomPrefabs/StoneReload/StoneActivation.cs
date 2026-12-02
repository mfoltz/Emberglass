#nullable enable

using System.Security.Cryptography;
using System.Text.Json;

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed record ClientActivation(string Contract, string Policy, string Attempt, OwnerStamp Client,
    StoneIndexReceipt Server, string ServerEvidenceHash, long DeadlineTicks)
{
    internal bool Valid(OwnerStamp client, long now)
    {
        var grant = Server?.Grant;
        var owner = grant?.Arm.Owner;
        return Contract == Probe.Schema && Policy == ExperimentalPolicy.Digest && Attempt == Probe.Run
            && Client == client && client.Pid > 0 && client.CreationFileTime > 0 && Probe.IsNonce(client.Nonce)
            && client.Image == Probe.ClientImage && owner != null && owner.Image == Probe.ServerImage
            && owner.Pid > 0 && owner.Pid != client.Pid && owner.CreationFileTime > 0 && owner.Nonce == client.Nonce
            && Probe.ValidReceipt(grant?.Arm, owner) && grant?.SaveSHA256 == Probe.SeedHash
            && Probe.IsNonce(ServerEvidenceHash) && StoneIdentity.Verify(Server, grant)
            && DeadlineTicks > now && DeadlineTicks - now <= TimeSpan.FromMinutes(5).Ticks;
    }

    internal bool MatchesIndex(int index, int reverseGuid)
        => index == Server.Index && reverseGuid == Server.Guid;
}

internal sealed record SealedActivation(ClientActivation Body, string MAC)
{
    internal static SealedActivation Seal(ClientActivation body, byte[] key)
        => new(body, Convert.ToHexString(HMACSHA256.HashData(key, JsonSerializer.SerializeToUtf8Bytes(body))));

    internal bool Authentic(byte[] key)
        => Body != null && key.Length == 32 && Probe.IsNonce(MAC)
        && CryptographicOperations.FixedTimeEquals(Convert.FromHexString(MAC), Convert.FromHexString(Seal(Body, key).MAC));
}

internal sealed record ClientInstalled(OwnerStamp Client, string ActivationSHA256)
{
    internal bool Matches(ClientActivation expected, string activationHash)
        => Client == expected.Client && ActivationSHA256 == activationHash;
}

internal sealed record ClientReady(string ActivationSHA256, OwnerStamp Client, ulong World, int Guid,
    int Index, int ReverseGuid, bool RequestAbsent, bool ItemMapVerified, bool NormalReceive)
{
    internal bool Matches(ClientActivation activation, string hash)
        => Client == activation.Client && ActivationSHA256 == hash && World > 0 && Guid == activation.Server.Guid
        && activation.MatchesIndex(Index, ReverseGuid) && RequestAbsent && ItemMapVerified && NormalReceive;
}
