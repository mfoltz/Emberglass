#nullable enable

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed record OwnerStamp(string Nonce, uint Pid, long CreationFileTime, string Image);
internal sealed record ArmReceipt(OwnerStamp Owner, long Entry, long Trampoline, string Contract);
internal sealed record SaveGrant(ArmReceipt Arm, string SaveSHA256);
internal sealed record RemapReturn(SaveGrant Grant, int NormalReturns);
internal static partial class Probe
{
    internal const string Schema = "emberglass.stone-config-reload.p1";
    internal const string OwnerVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_OWNER";
    internal const string NonceVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_NONCE";
    internal const string ArmVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_ARM";
    internal const string ClientActivationVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_CLIENT_ACTIVATION";
    internal const string ClientKeyVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_CLIENT_KEY";
    internal const string ServerImage = @"C:\Program Files (x86)\Steam\steamapps\common\VRisingDedicatedServerCodex\VRisingServer.exe";
    internal const string ServerHash = "7D0FEA00D454AFBB9FEF16C5D2AAD023EA07D41EB38A860D6072142B18F6F2F1";
    internal const string ClientImage = @"C:\Program Files (x86)\Steam\steamapps\common\VRisingCodex\VRising.exe";
    internal const string ClientHash = "3DE8B0D2DF0AEE1669B04CB149F7183CBCEA25266208D3DBDBC06B613A300E53";
    internal static string Run { get; private set; } = "offline-fixture";
    private const string SlotName = "stone-stock-reload";
    internal const string WorkspaceVariable = ProtectedStartupProcess.WorkspaceVariable;
    internal const string AttemptVariable = "EMBERGLASS_MANAGED_PREFAB_ATTEMPT";
    internal const string ConfigDigestVariable = "EMBERGLASS_MANAGED_PREFAB_CONFIG_SHA256";
    internal static string Repository { get; private set; } = "";
    internal static void BindWorkspace(string path)
    {
        Require(Repository.Length == 0 && Path.IsPathFullyQualified(path)
            && Path.GetFullPath(path) == path && SaveHandoff.Physical(path), "stone-reload-workspace");
        Repository = path;
    }
    internal static void BindManagedAttempt(string root, string? attempt)
    {
        Require(attempt is { Length: 32 } &&
            attempt.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'), "managed-prefab-attempt");
        BindWorkspace(root);
        Require(SaveHandoff.Physical(Path.Combine(root, "attempts")), "managed-prefab-attempt-root");
        Run = attempt!;
    }
    internal static string AttemptRoot => Path.Combine(Repository, "attempts", Run);
    internal static string Evidence => Path.Combine(AttemptRoot, "evidence");
    internal static string Persistence => Path.Combine(AttemptRoot, "persistence");
    internal static string NativeLog => Path.Combine(Evidence, "native.log");
    internal static string Slot => Path.Combine(Persistence, "Saves", "v4", SlotName);
    internal static string Save => Path.Combine(Slot, "AutoSave_0.save.gz");
    internal static string Withheld => Path.Combine(Persistence, "withheld.input");
    internal static string GrantFile => Path.Combine(Evidence, "grant.json");
    internal static string ReturnFile => Path.Combine(Evidence, "remap-return.json");
    internal static string IndexFile => Path.Combine(Evidence, "stone-index.json");
    internal static string FaultFile => Path.Combine(Evidence, "stone-refusal.json");
    internal static string ClientActivationFile => Path.Combine(Evidence, "client-activation.json");
    internal static string ClientInstalledFile => Path.Combine(Evidence, "client-installed.json");
    internal static string ClientReadyFile => Path.Combine(Evidence, "client-ready.json");
    internal static string ClientFaultFile => Path.Combine(Evidence, "client-refusal.json");
    internal const string SeedHash = "D36D65F7FC92CCACEFC81A1F3A5D2B7BFD887BC95C9090372B69556D48A823BC";
    internal const long SeedLength = 7272554;
    internal const string InventoryReadKeyVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_INVENTORY_READ_KEY";
    internal static string PresentationFile => Path.Combine(Evidence, "stone-presentation.json");
    internal static string InventoryReadPermitFile => Path.Combine(Evidence, "stone-inventory-read-permit.json");
    internal static string LoadedStackFile => Path.Combine(Evidence, "stone-loaded-stack.json");
    internal const uint RefusalCode = ProtectedStartupProcess.RefusalCode;
    internal const int DeadlineMilliseconds = 300_000;
    internal const int ShutdownMilliseconds = 30_000;

    internal static void Require(bool condition, string reason)
    {
        if (!condition) throw new StoneCheckFailure(reason);
    }

    internal static bool IsNonce(string? value) => value is { Length: 64 }
        && value.All(c => c is >= 'A' and <= 'F' or >= '0' and <= '9');

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        using var digest = SHA256.Create();
        return Convert.ToHexString(digest.ComputeHash(stream));
    }

    internal static T Read<T>(string path, int maximum) where T : class => Decode<T>(ReadBytes(path,maximum));

    internal static T Read<T>(string path,int maximum,out string digest) where T : class
    {
        byte[] bytes=ReadBytes(path,maximum);
        digest=Convert.ToHexString(SHA256.HashData(bytes));
        return Decode<T>(bytes);
    }

    private static T Decode<T>(byte[] bytes) where T : class
        => JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException("null-evidence");

    private static byte[] ReadBytes(string path,int maximum)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(stream.Length > 0 && stream.Length <= maximum, "invalid-evidence-length");
        byte[] bytes = new byte[checked((int)stream.Length)];
        int offset = 0;
        while (offset < bytes.Length)
        {
            int count = stream.Read(bytes, offset, bytes.Length - offset);
            Require(count > 0, "truncated-evidence");
            offset += count;
        }
        Require(stream.ReadByte() == -1, "evidence-length-changed");
        return bytes;
    }

    internal static void Write<T>(string path, T value)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        Require(bytes.Length is > 0 and <= 4096, "invalid-evidence-length");
        string temporary = path + ".pending";
        using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: false);
    }

    internal static bool Matches(OwnerStamp stamp, string nonce, uint pid, long created, string? image)
        => IsNonce(nonce) && nonce == stamp.Nonce && pid > 0 && pid == stamp.Pid
            && created > 0 && created == stamp.CreationFileTime
            && string.Equals(stamp.Image, image, StringComparison.OrdinalIgnoreCase);

    internal static bool ExactServer(string? image) => string.Equals(image, ServerImage, StringComparison.OrdinalIgnoreCase);

    internal static bool ValidReceipt(ArmReceipt? receipt, OwnerStamp stamp) =>
        receipt is { Contract: Schema, Entry: > 0, Trampoline: > 0 } && receipt.Owner == stamp
        && receipt.Entry != receipt.Trampoline;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void Refuse() => ProtectedStartupProcess.Refuse();

}
