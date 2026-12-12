using BepInEx;
using BepInEx.Unity.IL2CPP;
using Emberglass.API.Shared;
using HarmonyLib;
using ProjectM;
using ProjectM.Network;
using ProjectM.Scripting;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

// Bounded server-only planned-uninstall proof for the retained revision-5 fixture.
internal sealed partial class SavedBuffUninstall
{
    const string Provider = "example.plainclone";
    const ulong Mitch = 76561198004949073;
    const int Generated = BuffRemovalGate.Generated;
    const string Plan = "7AMDAAEAABZEAgAAAAEBAAIAAA==";
    static SavedBuffUninstall active;
    static Harmony patches;
    readonly BuffRemovalGate gate = new();
    Entity owner, character, instance;
    ulong worldSequence;
    string retainedDigest;
    RetainedBuffOwner retainedOwner;
    CustomPrefabManifestEntry declaration;

    internal static void Initialize()
    {
        if (!Plugin.Instance.Config.Bind("DisposableBuffUninstall", "Enabled", false,
            "Remove Mitch's single saved revision-5 example buff on this disposable server and allow one later autosave.").Value)
            return;
        try
        {
            patches = new Harmony("io.zfolmt.Emberglass.DisposableBuffUninstall");
            patches.Patch(AccessTools.Method(typeof(TriggerPersistenceSaveSystem), "TriggerSave"),
                prefix: new HarmonyMethod(typeof(SavedBuffUninstall), nameof(BeforeSaveRequest)));
            patches.Patch(AccessTools.Method(typeof(SerializePersistenceSystemV2), "TriggerSave"),
                prefix: new HarmonyMethod(typeof(SavedBuffUninstall), nameof(BeforeSerialization)));
            active = new();
            active.retainedDigest = Plugin.Instance.Config.Bind("DisposableBuffUninstall", "Revision2Digest", "",
                "Exact retained revision-2 buff declaration digest. Empty selects the legacy revision-5 fixture.").Value;
            InstallReadGuard();
        }
        catch (Exception error) { OwnedPrefabStartup.StopProtectedServer(error); }
    }

    internal static void Stop()
    {
        patches?.UnpatchSelf();
        patches = null;
        active = null;
    }

    static bool BeforeSaveRequest(SaveReason __0) => CheckSave(__0, false);

    static bool BeforeSerialization(SavePersistentDataEvent __0) => CheckSave(__0.Reason, true);

    static bool CheckSave(SaveReason reason, bool serialization)
    {
        if (active == null) return true;
        if (active.gate.State == BuffRemovalGate.Step.Refused) return false;
        try
        {
            if (active.gate.State is BuffRemovalGate.Step.Cleared or BuffRemovalGate.Step.SaveRequested)
            {
                VerifyDeclaration();
                active.Observe(VWorld.Server);
            }
            active.gate.AdmitSave(reason == SaveReason.AutoSave, serialization);
            return true;
        }
        catch (Exception error)
        {
            active.Fail(error);
            return false;
        }
    }

    static CustomPrefabManifestEntry VerifyDeclaration()
    {
        var entries = CustomPrefabManifestStore.Default.Load().Entries;
        if (!string.IsNullOrEmpty(active.retainedDigest))
        {
            var selected = RetainedRootRecipe.SelectBuffForRemoval(entries, active.retainedDigest, e =>
                IL2CPPChainloader.Instance.Plugins.ContainsKey(e.ProviderId) ||
                CustomPrefabRegistry.ActiveRegistrations.Any(r => r.ProviderId == e.ProviderId || r.GeneratedPrefabGuid == e.GeneratedPrefabGuid),
                Paths.PluginPath, typeof(Plugin).Assembly.Location);
            if (active.declaration != null && active.declaration != selected)
                throw new InvalidDataException("Retained buff declaration changed");
            active.declaration = selected;
            return selected;
        }
        var entry = entries.Single(e => e.GeneratedPrefabGuid == Generated);
        if (entry.ProviderId != Provider || entry.SourcePrefabGuid != -491593410 ||
            entry.GeneratedAssetName != "Example_RemovableBloodRage" || !entry.ClientSyncRequired ||
            entry.CleanupPolicy != CustomPrefabCleanupPolicy.PlannedRemoval ||
            entry.PlannedRecipe?.Revision != 5 || entry.PlannedRecipe.ServerPlan != Plan || entry.PlannedRecipe.ClientPlan != Plan)
            throw new InvalidDataException("unexpected removal declaration");
        bool present = IL2CPPChainloader.Instance.Plugins.ContainsKey(Provider) ||
            CustomPrefabRegistry.ActiveRegistrations.Any(r => r.ProviderId == Provider || r.GeneratedPrefabGuid == Generated);
        RetainedRootRecipe.VerifyRemovalEligibility(entry, present, Paths.PluginPath, typeof(Plugin).Assembly.Location);
        return entry;
    }

    internal static void Tick(World world)
    {
        var run = active;
        if (run == null || run.gate.State is not (BuffRemovalGate.Step.Waiting or BuffRemovalGate.Step.Requested)) return;
        try
        {
            if (world.SequenceNumber != VWorld.Server.SequenceNumber) throw new InvalidOperationException("unexpected world");
            if (!VWorld.GetSystem<ServerBootstrapSystem>().ServerIsInitialized) return;
            if (!run.readAdmitted || world.SequenceNumber != run.cloneWorld)
                throw new InvalidOperationException("uninstall save read was not admitted in this world");
            run.Observe(world);
        }
        catch (Exception error) { run.Fail(error); }
    }

    void Fail(Exception error)
    {
        gate.Refuse(error.Message);
        Plugin.Logger.LogError("Disposable buff uninstall refused: " + error.Message);
    }

    void Observe(World world)
    {
        if (declaration != null)
        {
            ObserveRetained(world);
            return;
        }
        var em = world.EntityManager;
        if (gate.State == BuffRemovalGate.Step.Waiting)
        {
            VerifyDeclaration();
            var query = em.CreateEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<User>() }, Options = EntityQueryOptions.IncludeDisabled
            });
            NativeArray<Entity> users = default;
            try
            {
                users = query.ToEntityArray(Allocator.Temp);
                int count = 0;
                for (int i = 0; i < users.Length; i++)
                {
                    var entity = users[i];
                    if (em.GetComponentData<User>(entity).PlatformId != Mitch) continue;
                    owner = entity;
                    count++;
                }
                if (count != 1) throw new InvalidOperationException("expected exactly one saved Mitch user");
            }
            finally
            {
                if (users.IsCreated) users.Dispose();
                query.Dispose();
            }
            worldSequence = world.SequenceNumber;
            character = em.GetComponentData<User>(owner).LocalCharacter.GetEntityOnServer();
        }

        bool sameOwner = world.SequenceNumber == worldSequence && owner.TryGetComponent(out User user) &&
            character != Entity.Null && character.TryGetComponent(out PlayerCharacter pc) &&
            BuffRemovalGate.IsOfflineOwner(user.PlatformId, user.CharacterName.Value, user.IsConnected,
                owner, pc.UserEntity, character, user.LocalCharacter.GetEntityOnServer());
        if (!sameOwner || !character.TryGetBuffer(out DynamicBuffer<BuffBuffer> buffer))
            throw new InvalidOperationException("offline owner or buff buffer unavailable");
        var game = VWorld.GetSystem<ServerScriptMapper>().GetServerGameManager();
        var id = new PrefabGUID(Generated).ToIdentifier();
        var matches = new BuffRemovalGate.MatchingRows<Entity>();
        for (int i = 0; i < buffer.Length; i++)
        {
            var item = buffer[i];
            matches.Visit(item.PrefabGuid._Value, item.Entity);
        }
        bool found = game.TryGetBuff(character, id, out Entity stock);
        bool first = gate.State == BuffRemovalGate.Step.Waiting;
        if (first) instance = matches.Instance;
        bool exists = instance != Entity.Null && em.Exists(instance);
        bool exact = (!found || stock == instance) && (matches.Count == 0 || matches.Instance == instance);
        if (first)
            exact &= exists && instance != character && instance != owner && instance.TryGetComponent(out PrefabGUID guid) &&
                guid._Value == Generated && instance.TryGetComponent(out Buff buff) && buff.Target == character;
        if (gate.State is BuffRemovalGate.Step.Cleared or BuffRemovalGate.Step.SaveRequested)
        {
            if (matches.Count != 0 || found || exists) throw new InvalidOperationException("buff absence changed before save");
            return;
        }
        gate.Observe(sameOwner, matches.Count, found, exact, exists, () => {
            var spawner = BuffUtility.BuffSpawner.Create(game);
            try { return BuffUtility.TryRemoveBuff(ref spawner, spawner.CommandBuffer, id, character); }
            finally { spawner.PlaybackAndDisposeWithoutSystemData(); }
        });
        if (first || gate.State == BuffRemovalGate.Step.Cleared)
            Plugin.Logger.LogInfo($"Disposable buff uninstall {gate.State}: player={Mitch}, prefab={Generated}, revision=5, character={character.Index}:{character.Version}, instance={instance.Index}:{instance.Version}.");
    }
    void ObserveRetained(World world)
    {
        var entry = VerifyDeclaration();
        var em = world.EntityManager;
        var game = VWorld.GetSystem<ServerScriptMapper>().GetServerGameManager();
        var id = entry.GeneratedPrefabGuid;
        var snapshot = BuffOwnerSnapshot.Collect(new PinnedBuffOwnerSource(em, game), id, retainedOwner?.Instance);
        static Entity Native(BuffOwnerSnapshot.Entity key) => new() { Index = key.Index, Version = key.Version };
        if (gate.State == BuffRemovalGate.Step.Waiting)
        {
            retainedOwner = RetainedBuffOwner.Request(entry, snapshot, gate, (owner, prefab) => {
                var spawner = BuffUtility.BuffSpawner.Create(game);
                try { return BuffUtility.TryRemoveBuff(ref spawner, spawner.CommandBuffer,
                    new PrefabGUID(prefab).ToIdentifier(), Native(owner.Character)); }
                finally { spawner.PlaybackAndDisposeWithoutSystemData(); }
            });
            worldSequence = world.SequenceNumber;
            LogRetainedTransition();
            return;
        }

        var witness = retainedOwner;
        var user = snapshot.Users.Single(u => u.User == witness.User || u.LocalCharacter == witness.Character);
        var character = snapshot.Characters.Single(c => c.Entity == witness.Character || c.User == witness.User);
        bool ownerSame = world.SequenceNumber == worldSequence && !snapshot.Users.Any(u => u.Connected) &&
            user.User == witness.User && user.LocalCharacter == witness.Character &&
            character.Entity == witness.Character && character.User == witness.User &&
            !snapshot.Transitional.Contains(witness.Character) && !snapshot.Transitional.Contains(witness.User);
        bool found = game.TryGetBuff(Native(witness.Character), new PrefabGUID(id).ToIdentifier(), out Entity stock);
        bool exists = em.Exists(Native(witness.Instance));
        bool exact = snapshot.Buffs.Count <= 1 && snapshot.Buffs.All(b => b.Instance == witness.Instance && b.Target == witness.Character) &&
            snapshot.Slots.All(s => s.Instance == witness.Instance && s.Character == witness.Character && s.Prefab == id) &&
            (!found || stock == Native(witness.Instance));
        if (!ownerSame || !exact || snapshot.Slots.Count > 1 || (snapshot.Buffs.Count != 0 && !exists))
            throw gate.Refuse("Retained buff or owner changed during removal");
        if (gate.State == BuffRemovalGate.Step.Requested)
        {
            gate.Observe(true, snapshot.Slots.Count, found, exact, exists, () => throw gate.Refuse("Repeated removal"));
            if (gate.State == BuffRemovalGate.Step.Cleared)
                LogRetainedTransition();
        }
        else if (exists || found || snapshot.Slots.Count != 0 || snapshot.Buffs.Count != 0)
            throw gate.Refuse("Retained buff absence changed before save");
    }

    void LogRetainedTransition()
    {
        static string Pair(BuffOwnerSnapshot.Entity e) => $"{e.Index}:{e.Version}";
        Plugin.Logger.LogInfo($"Retained buff uninstall {gate.State}: digest={declaration.PlannedRecipe.Digest}, world={worldSequence}, owner={Pair(retainedOwner.User)}, character={Pair(retainedOwner.Character)}, instance={Pair(retainedOwner.Instance)}.");
    }

}
