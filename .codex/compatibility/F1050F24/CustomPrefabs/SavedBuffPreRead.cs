using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Emberglass.API.Shared;
using HarmonyLib;
using ProjectM;
using Stunlock.Core;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

internal sealed partial class SavedBuffUninstall
{
    readonly int ownerThread = Environment.CurrentManagedThreadId;
    Entity verifiedClone;
    ulong cloneWorld;
    RootOperation[] verifiedPlan;
    string verifiedDigest;
    bool readAdmitted;
    [ThreadStatic] static LoadPersistenceSystemV2 loading;

    static void InstallReadGuard()
    {
        var load = AccessTools.DeclaredMethod(typeof(LoadPersistenceSystemV2), "OnUpdate");
        var read = AccessTools.DeclaredMethod(typeof(RawPersistentSaveData), "LoadSaveDataAtPath", new[] { typeof(string) });
        if (load?.MetadataToken != 100680371 || read?.MetadataToken != 100680465 ||
            !read.IsStatic || read.ReturnType != typeof(RawPersistentSaveData) ||
            Harmony.GetPatchInfo(load)?.Owners.Count > 0 || Harmony.GetPatchInfo(read)?.Owners.Count > 0)
            throw new InvalidDataException("unexpected loader or save reader");

        using var process = Process.GetCurrentProcess();
        var image = process.Modules.Cast<ProcessModule>().Single(m =>
            string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        string Bytes(int offset, int length)
        {
            if (offset + length > image.ModuleMemorySize) throw new InvalidDataException("save reader outside image");
            var bytes = new byte[length];
            Marshal.Copy(image.BaseAddress + offset, bytes, 0, length);
            return Convert.ToHexString(bytes);
        }
        const string entry = "48895C241048894C2408565741564883EC60488BF9";
        const string caller = "33D2498BCEE8789101004C8BE8";
        if (Bytes(0x7F1E320, entry.Length/2) != entry || Bytes(0x7F0519E, caller.Length/2) != caller)
            throw new InvalidDataException("save read pin mismatch");
        patches.Patch(load, prefix: new HarmonyMethod(typeof(SavedBuffUninstall), nameof(EnterLoader)),
            finalizer: new HarmonyMethod(typeof(SavedBuffUninstall), nameof(LeaveLoader)));
        patches.Patch(read, prefix: new HarmonyMethod(typeof(SavedBuffUninstall), nameof(BeforeRead)));
        if (Bytes(0x7F1E320, entry.Length/2) == entry || Bytes(0x7F0519E, caller.Length/2) != caller)
            throw new InvalidDataException("save read guard did not arm");
    }

    static void EnterLoader(LoadPersistenceSystemV2 __instance)
    {
        if (loading != null) OwnedPrefabStartup.StopProtectedServer(new InvalidOperationException("recursive loader"));
        loading = __instance;
    }

    static Exception LeaveLoader(Exception __exception)
    {
        loading = null;
        return __exception;
    }

    internal static bool TryReplay(World world)
    {
        var run = active;
        if (run == null || run.verifiedClone != Entity.Null) return true;
        try
        {
            if (Environment.CurrentManagedThreadId != run.ownerThread || world.SequenceNumber != VWorld.Server.SequenceNumber)
                throw new InvalidOperationException("unexpected registration world or thread");
            var entry = VerifyDeclaration();
            var reg = CustomPrefabRegistration.Create(new(entry.ProviderId, entry.SourcePrefabGuid, entry.GeneratedAssetName,
                entry.ClientSyncRequired, entry.CleanupPolicy));
            if (reg.GeneratedPrefabGuid != entry.GeneratedPrefabGuid || reg.GeneratedAssetGuid != entry.GeneratedAssetGuid ||
                !RootRecipeWire.TryDecode(Convert.FromBase64String(entry.PlannedRecipe.ServerPlan), out var plan))
                throw new InvalidDataException("retained registration identity");
            var registrar = new CustomPrefabRegistrar(CustomPrefabManifestStore.Default, offeredPlan: plan);
            if (!registrar.TryRegister(reg, recordManifest: false, logMissingSources: false, out string reason))
            {
                if (reason is "source prefab missing" or "converted asset data missing") return false;
                throw new InvalidDataException(reason);
            }
            if (registrar.ReadbackEntity == Entity.Null || registrar.ReadbackDigest == null)
                throw new InvalidDataException("missing verified root");
            run.verifiedClone = registrar.ReadbackEntity;
            run.cloneWorld = world.SequenceNumber;
            run.verifiedPlan = plan;
            run.verifiedDigest = registrar.ReadbackDigest;
            return true;
        }
        catch (Exception failure) { OwnedPrefabStartup.StopProtectedServer(failure); throw; }
    }

    static void BeforeRead()
    {
        try
        {
            var run = active ?? throw new InvalidOperationException("inactive uninstall");
            if (run.readAdmitted || loading == null || Environment.CurrentManagedThreadId != run.ownerThread ||
                run.verifiedClone == Entity.Null || loading.World.SequenceNumber != run.cloneWorld ||
                VWorld.Server.SequenceNumber != run.cloneWorld)
                throw new InvalidOperationException("missing current-world uninstall registration");
            var generated = VerifyDeclaration().GeneratedPrefabGuid;
            var collection = loading._PrefabCollectionSystem;
            if (collection == null || collection.World.SequenceNumber != run.cloneWorld)
                throw new InvalidOperationException("loader prefab collection changed");
            var key = new PrefabGUID(generated);
            var lookup = collection._PrefabLookupMap;
            bool found = lookup.TryGetConvertedPrefab(key, PrefabLookupMap.ErrorFeedbackType.None, false, out var entity);
            var lookupWorld = collection.World.SequenceNumber;
            if (!found)
                throw new InvalidDataException($"Buff pre-read refused: lookup-miss prefab={generated}.");
            if (lookupWorld != run.cloneWorld)
                throw new InvalidDataException($"Buff pre-read refused: world-mismatch expected={run.cloneWorld} actual={lookupWorld}.");
            if (entity.Index != run.verifiedClone.Index || entity.Version != run.verifiedClone.Version)
                throw new InvalidDataException($"Buff pre-read refused: entity-mismatch expected={run.verifiedClone.Index}:{run.verifiedClone.Version} actual={entity.Index}:{entity.Version}.");
            if (!loading.World.EntityManager.Exists(entity))
                throw new InvalidDataException($"Buff pre-read refused: entity-missing entity={entity.Index}:{entity.Version}.");
            if (!entity.Has<Prefab>())
                throw new InvalidDataException($"Buff pre-read refused: prefab-tag-missing entity={entity.Index}:{entity.Version}.");
            if (!entity.TryGetComponent(out PrefabGUID actual))
                throw new InvalidDataException($"Buff pre-read refused: guid-missing entity={entity.Index}:{entity.Version}.");
            if (actual._Value != generated)
                throw new InvalidDataException($"Buff pre-read refused: guid-mismatch expected={generated} actual={actual._Value}.");
            var digest = RootRecipeWire.Readback(run.verifiedPlan, new EntityRootEditTarget(entity));
            if (digest != run.verifiedDigest)
                throw new InvalidDataException($"Buff pre-read refused: root-mismatch expected={run.verifiedDigest} actual={digest}.");
            run.readAdmitted = true;
            Plugin.Logger.LogInfo($"Disposable buff uninstall pre-read verified: world={run.cloneWorld}, prefab={generated}, entity={entity.Index}:{entity.Version}, root={run.verifiedDigest}.");
        }
        catch (Exception failure) { OwnedPrefabStartup.StopProtectedServer(failure); }
    }
}
