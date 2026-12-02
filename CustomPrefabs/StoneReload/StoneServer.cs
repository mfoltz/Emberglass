#nullable enable

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx.Unity.IL2CPP.Hook;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private const int EntryRva = 0x7F0F1C0;
    private const int CallerRva = 0x7F05B1F;
    private const string GameHash = "FF366577FB0C707C42B8BDE242304653AAA37F6FF0665AB9520150CEB692AED1";
    private const string EntryBytes = "488BC44C894820488950104889480853565741544155415641574881ECA00100";
    private const string CallerBytes = "E89C9600000F28842490000000";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void RawEntry(nint receiver, nint job, int allocator, nint firstMap, nint secondMap, nint method);

    private static readonly RawEntry GuardEntry = Forward;
    private static RawEntry? original;
    private static SaveGrant? permission;
    private static EntryPermit? permit;
    private static INativeDetour? detour;
    private static int managedOwnerThread;
    private static OwnerStamp? verifiedOwner;

    internal static void Activate()
    {
        string? ownerFile = Environment.GetEnvironmentVariable(Probe.OwnerVariable);
        if (ownerFile == null) return;
        var host = Budget.Begin(StoneWork.Host);
        string? nonce = Environment.GetEnvironmentVariable(Probe.NonceVariable);
        string? armFile = Environment.GetEnvironmentVariable(Probe.ArmVariable);
        Probe.Require(Probe.IsNonce(nonce) && armFile != null && Path.IsPathFullyQualified(ownerFile)
            && Path.IsPathFullyQualified(armFile) && Path.GetDirectoryName(ownerFile) == Path.GetDirectoryName(armFile)
            && Probe.ExactServer(Environment.ProcessPath)
            && ownerFile == Path.Combine(Probe.Evidence, "owner.json") && armFile == Path.Combine(Probe.Evidence, "arm.json")
            && RuntimeInformation.ProcessArchitecture == Architecture.X64 && detour == null, "remap-activation-scope");

        using var self = host.Read(Process.GetCurrentProcess);
        var owner = Probe.Read<OwnerStamp>(ownerFile, 4096);
        Probe.Require(Probe.Matches(owner, nonce!, checked((uint)self.Id), host.Read(() => self.StartTime.ToFileTimeUtc()), Environment.ProcessPath),
            "remap-owner-mismatch");
        Volatile.Write(ref verifiedOwner, owner);
        string? inventoryReadKeyText = Environment.GetEnvironmentVariable(Probe.InventoryReadKeyVariable);
        Probe.Require(Probe.IsNonce(inventoryReadKeyText), "stone-inventory-read-host-key");
        inventoryReadKey = Convert.FromHexString(inventoryReadKeyText!);
        Environment.SetEnvironmentVariable(Probe.InventoryReadKeyVariable, null);

        var install = Budget.Begin(StoneWork.Install);
        var (entry, trampoline, _, _) = InstallRemap(self, install, Path.GetDirectoryName(Probe.ServerImage)!);
        var armed = new ArmReceipt(owner, (long)entry, (long)trampoline, Probe.Schema);
        var stage = StoneStage.Install;
        try
        {
            InstallStock(install);
            _ = Budget.Begin(StoneWork.Record);
            Probe.Write(armFile!, armed);
            stage = StoneStage.Handoff;
            var clock = Stopwatch.StartNew();
            for (int poll = 0; poll < 300 && !File.Exists(Probe.GrantFile)
                && clock.ElapsedMilliseconds < Probe.DeadlineMilliseconds; poll++)
            {
                _ = Budget.Begin(StoneWork.Wait);
                Thread.Sleep(1000);
            }
            Probe.Require(clock.ElapsedMilliseconds < Probe.DeadlineMilliseconds, "stone-handoff-deadline");
            var grant = Probe.Read<SaveGrant>(Probe.GrantFile, 4096);
            Probe.Require(grant.Arm == armed && grant.SaveSHA256 == Probe.SeedHash
                && !File.Exists(Probe.Withheld)
                && SaveHandoff.ValidSlot(Probe.Slot, Probe.Save, Probe.SeedHash, Probe.SeedLength),
                "released-save-or-grant-mismatch");
            Volatile.Write(ref permission, grant);
        }
        catch (Exception failure) { RefuseStone(stage, failure); }
    }

    internal static void ArmOrdinary(RemovalSavePin? pin = null)
    {
        bool removal = pin != null;
        if (removal)
        {
            Probe.Require(!ordinaryArmed && !removalMode && detour == null, "stone-removal-reentry");
            Budget = new StoneBudget(true);
            removalInput = pin;
            removalMode = true;
        }
        var host = Budget.Begin(StoneWork.Host);
        if (!removal) ordinarySigningKey = host.Read(() => Emberglass.Network.HandshakeSignatureConfig.ReadLocalIndexKey(true));
        using var self = host.Read(Process.GetCurrentProcess);
        string imagePath = Environment.ProcessPath!;
        Probe.Require(RuntimeInformation.ProcessArchitecture == Architecture.X64 && detour == null
            && host.Read(() => MatchesPinnedImage(imagePath, 140616, Probe.ServerHash)), "stone-server-build");
        var install = Budget.Begin(StoneWork.Install);
        var (_, _, image, imageSize) = InstallRemap(self, install, Path.GetDirectoryName(imagePath)!);
        Probe.Require(install.Read(() => BytesAt(image + 0x7F18C30, "C7413805000000C3"))
            && install.Read(() => BytesAt(image + 0x7F0503B, "3977380F8F45100000"))
            && install.Read(() => BytesAt(image + 0x7F06088, "C3FF4F38EBD5"))
            && install.Read(() => BytesAt(image + 0x7F051A3, "E878910100")), "stone-delay-native-drift");
        InstallStock(install, ordinary: true);
        InstallFileGuard(install, image, imageSize);
        if (removal) InstallRemovalOpen(install, image, imageSize);
        pathCredit = host;
        ordinaryArmed = true;
    }

    private static (nint Entry, nint Trampoline, nint Image, int Size) InstallRemap(
        Process self, StoneBudget.Credit install, string installDirectory)
    {
        var modules = install.Read(() => self.Modules.Cast<ProcessModule>().Where(m => string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase)).ToArray());
        string expected = Path.Combine(installDirectory, "GameAssembly.dll");
        Probe.Require(modules.Length == 1 && string.Equals(modules[0].FileName, expected, StringComparison.OrdinalIgnoreCase)
            && install.Read(() => MatchesPinnedImage(expected, 248599880, GameHash)), "remap-native-image-mismatch");
        int size = install.Read(() => modules[0].ModuleMemorySize);
        Probe.Require(size > EntryRva + 32, "remap-native-image-size");
        nint image = install.Read(() => modules[0].BaseAddress);
        nint entry = image + EntryRva;
        nint caller = image + CallerRva;
        Probe.Require(install.Read(() => BytesAt(entry, EntryBytes)) && install.Read(() => BytesAt(caller, CallerBytes)), "remap-native-entry-drift");

        // Root the replacement, native detour and original trampoline for process lifetime.
        managedOwnerThread = Environment.CurrentManagedThreadId;
        nativeOwnerThread = install.Read(GetCurrentThreadId);
        permit = new EntryPermit(nativeOwnerThread);
        install.Charge();
        detour = INativeDetour.CreateAndApply(entry, GuardEntry, out RawEntry generatedOriginal);
        nint trampoline = detour.TrampolinePtr;
        Probe.Require(detour.IsApplied && trampoline != 0 && trampoline != entry && generatedOriginal != null
            && !install.Read(() => BytesAt(entry, EntryBytes)) && install.Read(() => BytesAt(caller, CallerBytes)), "remap-detour-not-applied");
        original = Marshal.GetDelegateForFunctionPointer<RawEntry>(trampoline);
        return (entry, trampoline, image, size);
    }

    internal static bool MatchesPinnedImage(string path, long length, string digest)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var hash = SHA256.Create();
        return stream.Length == length && Convert.ToHexString(hash.ComputeHash(stream)) == digest;
    }

    private static bool BytesAt(nint address, string expected)
    {
        byte[] bytes = new byte[expected.Length / 2];
        Marshal.Copy(address, bytes, 0, bytes.Length);
        return Convert.ToHexString(bytes) == expected;
    }

    private static void Forward(nint receiver, nint job, int allocator, nint firstMap, nint secondMap, nint method)
    {
        var stage = StoneStage.Remap;
        try
        {
            MatchThread();
            var grant = Volatile.Read(ref permission);
            var target = original;
            bool permitted = ordinaryArmed
                ? fileReadReturned && activeFileLoader != null && delayReadEntry
                : grant != null;
            Probe.Require(permitted && target != null && loaderOpen && preLoadIndex != null && registered
                && !remapReturned, "stone-remap-order");
            var credit = Budget.Begin(StoneWork.Remap);
            Probe.Require(permit?.TryConsume(credit.Read(GetCurrentThreadId), receiver, job, allocator, firstMap, secondMap) == true,
                "stone-remap-permit");
            credit.Charge();
            stage = StoneStage.RemapOriginal;
            target!(receiver, job, allocator, firstMap, secondMap, method);
            remapReturned = true;
            if (ordinaryArmed) return;
            stage = StoneStage.RemapReceipt;
            _ = Budget.Begin(StoneWork.Record);
            Probe.Write(Probe.ReturnFile, new RemapReturn(grant!, 1));
        }
        catch (Exception failure) { RefuseStone(stage, failure); }
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void RefuseStone(StoneStage stage, Exception failure, string directSite = "")
    {
        try
        {
            bool admitted = Budget.AdmitRefusal();
            if (ordinaryArmed) OwnedPrefabStartup.StopProtectedServer(failure);
            if (admitted && Volatile.Read(ref verifiedOwner) is { } owner)
                Probe.Write(Probe.FaultFile, StoneRefusalReceipt.Capture(owner, stage, failure, directSite));
        }
        catch (Exception) { /* Failure reporting never authorizes forwarding or suppresses refusal. */ }
        Probe.Refuse();
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();
}
