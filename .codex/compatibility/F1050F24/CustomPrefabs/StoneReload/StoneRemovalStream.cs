#nullable enable
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using StockStream = Il2CppSystem.IO.Stream;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private const int RemovalOpenRva = 0x1804C00;
    private const int RemovalOpenCallerRva = 0x7F1E48F;
    private const string RemovalOpenBytes = "48895C24084889742410574883EC20";
    // FileMode.Open, original path, SaveFile.Open, returned stream saved in r14.
    private const string RemovalCallerBytes = "BA03000000488BCFE864678EF94C8BF0";
    private enum RemovalOpenPhase { Idle, AwaitingOpen, Opening, Verifying, Verified, Returned }
    [ThreadStatic] private static RemovalOpenPhase removalOpenPhase;
    [ThreadStatic] private static StoneBudget.Credit? removalStreamCredit;
    private static StoneBudget.Credit? removalOwnerCredit;

    private static nint removalOpenEntry, removalOpenCaller;
    private static string? appliedOpenBytes;
    private static MethodInfo? removalOpenTarget;
    private const string OpenOwner = "io.zfolmt.emberglass.stone-removal-save-open";

    private static string ReadOpenBytes(nint entry)
    {
        byte[] data = new byte[RemovalOpenBytes.Length / 2];
        Marshal.Copy(entry, data, 0, data.Length);
        return Convert.ToHexString(data);
    }

    private static bool OwnsOpen(HarmonyLib.Patches? chain) => chain != null && chain.Owners.SequenceEqual(new[] { OpenOwner })
        && chain.Prefixes.Count == 1 && chain.Postfixes.Count == 1 && chain.Finalizers.Count == 1 && chain.Transpilers.Count == 0;

    private static void InstallRemovalOpen(StoneBudget.Credit install, nint image, int size)
    {
        const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public;
        nint entry = image + RemovalOpenRva, caller = image + RemovalOpenCallerRva;
        Probe.Require(size >= RemovalOpenCallerRva + RemovalCallerBytes.Length / 2
            && install.Read(() => BytesAt(entry, RemovalOpenBytes))
            && install.Read(() => BytesAt(caller, RemovalCallerBytes)), "stone-removal-open-native-pin");
        var target = install.Read(() => typeof(SaveFile).GetMethod("Open", flags, null,
            new[] { typeof(string), typeof(Il2CppSystem.IO.FileMode) }, null));
        Probe.Require(target != null && target.MetadataToken == 100663354 && target.ReturnType == typeof(StockStream)
            && install.Read(() => Harmony.GetPatchInfo(target))?.Owners.Count is null or 0, "stone-removal-open-target");
        var harmony = new Harmony(OpenOwner);
        HarmonyMethod Callback(string name, int priority) => new(typeof(StoneServer).GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Static)!) { priority = priority };
        install.Charge();
        harmony.Patch(target, Callback(nameof(BeforeRemovalOpen), Priority.First),
            Callback(nameof(AfterRemovalOpen), Priority.Last), finalizer: Callback(nameof(FinishRemovalOpen), Priority.Last));
        var chain = install.Read(() => Harmony.GetPatchInfo(target));
        string applied = install.Read(() => ReadOpenBytes(entry));
        Probe.Require(OwnsOpen(chain) && applied != RemovalOpenBytes && install.Read(() => BytesAt(caller, RemovalCallerBytes)),
            "stone-removal-open-install");
        removalOpenTarget = target;
        removalOpenEntry = entry;
        removalOpenCaller = caller;
        appliedOpenBytes = applied;
    }

    private static nint ReadRemovalFile(nint path, nint method)
    {
        ValidateRemovalPath(selectedPath!);
        Probe.Require(activeFileLoader != null && removalOpenPhase == RemovalOpenPhase.Idle && removalOwnerCredit == null,
            "stone-removal-file-scope");
        var host = pathCredit!;
        Probe.Require(removalOpenTarget != null && appliedOpenBytes != null
            && OwnsOpen(host.Read(() => Harmony.GetPatchInfo(removalOpenTarget)))
            && host.Read(() => BytesAt(removalOpenEntry, appliedOpenBytes))
            && host.Read(() => BytesAt(removalOpenCaller, RemovalCallerBytes)), "stone-removal-open-disarmed");
        var credit = Budget.Begin(StoneWork.Readback);
        removalStreamCredit = credit;
        removalOpenPhase = RemovalOpenPhase.AwaitingOpen;
        try
        {
            nint result = fileOriginal!(path, method);
            Probe.Require(result != 0 && removalOpenPhase == RemovalOpenPhase.Returned, "stone-removal-open-missing");
            removalOwnerCredit = credit;
            return result;
        }
        finally
        {
            removalOpenPhase = RemovalOpenPhase.Idle;
            removalStreamCredit = null;
        }
    }

    private static void BeforeRemovalOpen(string __0, Il2CppSystem.IO.FileMode __1, out bool __state)
    {
        __state = removalOpenPhase != RemovalOpenPhase.Idle;
        if (!__state) return;
        try
        {
            Probe.Require(removalOpenPhase == RemovalOpenPhase.AwaitingOpen && activeFileLoader != null
                && loaderOpen && delayReadEntry && removalStreamCredit != null && __1 == Il2CppSystem.IO.FileMode.Open
                && string.Equals(__0, selectedPath, StringComparison.Ordinal), "stone-removal-open-binding");
            removalOpenPhase = RemovalOpenPhase.Opening;
            removalStreamCredit!.Charge(); // Interop path argument.
            removalStreamCredit.Charge(); // Stock open dispatch.
        }
        catch (Exception failure) { RefuseStone(StoneStage.Readback, failure); }
    }

    private static void AfterRemovalOpen(bool __state, bool __runOriginal, StockStream __result)
    {
        if (!__state && removalOpenPhase == RemovalOpenPhase.Idle) return;
        try
        {
            Probe.Require(__state && removalOpenPhase == RemovalOpenPhase.Opening && __runOriginal && __result is not null,
                "stone-removal-open-original");
            removalOpenPhase = RemovalOpenPhase.Verifying;
            var credit = removalStreamCredit!;
            credit.Charge(); // Interop stream result. Stock retains ownership.
            var buffer = credit.Read(() => new Il2CppStructArray<byte>(RemovalHashBlock));
            credit.Charge(); // AsSpan reads the data pointer and the array length.
            credit.Charge();
            VerifyRemovalBytes(removalInput!, credit, buffer.AsSpan(), () => __result!.Seek(0, Il2CppSystem.IO.SeekOrigin.Current), () => __result!.Length,
                () => __result!.Position, want => __result!.Read(buffer, 0, want),
                () => __result!.Seek(0, Il2CppSystem.IO.SeekOrigin.Begin));
            GC.KeepAlive(buffer);
            removalOpenPhase = RemovalOpenPhase.Verified;
        }
        catch (Exception failure) { RefuseStone(StoneStage.Readback, failure); }
    }

    private static Exception? FinishRemovalOpen(bool __state, Exception? __exception)
    {
        if (!__state && removalOpenPhase == RemovalOpenPhase.Idle) return __exception;
        if (!__state || __exception != null || removalOpenPhase != RemovalOpenPhase.Verified)
            RefuseStone(StoneStage.Readback, __exception ?? new StoneCheckFailure("stone-removal-open-unverified"));
        removalOpenPhase = RemovalOpenPhase.Returned;
        return null;
    }

    internal const int RemovalHashBlock = RemovalSavePin.BlockBytes;
    internal static void VerifyRemovalBytes(RemovalSavePin pin, StoneBudget.Credit credit, ReadOnlySpan<byte> buffer,
        Func<long> startingPosition, Func<long> length, Func<long> position, Func<int, int> read, Func<long> rewind)
    {
        Probe.Require(buffer.Length == RemovalHashBlock && credit.Read(startingPosition) == 0
            && credit.Read(length) == pin.Length, "stone-removal-stream-shape");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int offset = 0; offset < pin.Length; offset += RemovalHashBlock)
        {
            int want = Math.Min(RemovalHashBlock, pin.Length - offset);
            credit.Charge();
            Probe.Require(read(want) == want, "stone-removal-stream-short");
            hash.AppendData(buffer[..want]);
        }
        Probe.Require(credit.Read(position) == pin.Length
            && Convert.ToHexString(hash.GetHashAndReset()) == pin.SHA256, "stone-removal-stream-bytes");
        Probe.Require(credit.Read(rewind) == 0 && credit.Read(position) == 0, "stone-removal-stream-rewind");
    }
}
