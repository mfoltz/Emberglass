#nullable enable

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BepInEx.Unity.IL2CPP.Hook;

namespace Emberglass.CustomPrefabs.StoneReload;

// Historical launcher source for the server implementation at 32d240e.
// Use that revision's source together when reconstructing the proof.
internal static partial class StoneServer
{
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
}
