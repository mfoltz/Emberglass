using Emberglass.API.Shared;
using Il2CppInterop.Runtime;
using ProjectM;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

internal sealed class CustomPrefabRegistrar
{
    static readonly ComponentType[] PrefabGuidComponent =
    [
        ComponentType.ReadOnly(Il2CppType.Of<PrefabGUID>())
    ];

    static readonly ComponentType[] RegisterPrefabComponents =
    [
        ComponentType.ReadOnly(Il2CppType.Of<RegisterPrefab>()),
        ComponentType.ReadOnly(Il2CppType.Of<RegisterPrefabEvent>()),
        ComponentType.ReadOnly(Il2CppType.Of<Prefab>())
    ];

    // An entity index and version are meaningful only in the world that produced them.
    static ulong registeredWorld;
    static readonly Dictionary<int, (CustomPrefabRegistration Recipe, Entity Target, string RootDigest)> verifiedClones = [];

    internal enum CloneMapping { Absent, Conflict, Exact }

    internal static CloneMapping ClassifyMapping(bool hasAsset, bool hasEntity, bool assetMatches, bool entityMatches)
    {
        if (!hasAsset && !hasEntity) return CloneMapping.Absent;
        return hasAsset && hasEntity && assetMatches && entityMatches ? CloneMapping.Exact : CloneMapping.Conflict;
    }

    static CloneMapping ReadMapping(PrefabCollectionSystem system, PrefabGUID key, ConvertedAssetData expectedAsset, Entity expectedEntity)
    {
        bool hasAsset = system._PrefabDataLookup.TryGetValue(key, out var asset);
        bool hasEntity = system._PrefabGuidToEntityMap.TryGetValue(key, out var entity);
        bool assetMatches = hasAsset && asset.AssetGuid.Equals(expectedAsset.AssetGuid)
            && asset.AssetName.Equals(expectedAsset.AssetName) && asset.LabelFlags == expectedAsset.LabelFlags;
        bool entityMatches = hasEntity && expectedEntity != Entity.Null && entity == expectedEntity
            && entity.Exists() && entity.Has<Prefab>() && entity.TryGetComponent(out PrefabGUID actual)
            && actual._Value == key._Value;
        return ClassifyMapping(hasAsset, hasEntity, assetMatches, entityMatches);
    }

    readonly CustomPrefabManifestStore _manifestStore;

    readonly StockRootPlan _offeredStock;
    readonly RootOperation[] _offeredPlan;
    readonly BuffRootValues _offeredRoot;
    internal Entity ReadbackEntity { get; private set; }
    internal string ReadbackDigest { get; private set; }

    public CustomPrefabRegistrar(CustomPrefabManifestStore manifestStore, BuffRootValues offeredRoot = null, RootOperation[] offeredPlan = null, StockRootPlan offeredStock = null)
    {
        _manifestStore = manifestStore;
        _offeredRoot = offeredRoot;
        _offeredPlan = offeredPlan;
        _offeredStock = offeredStock;
    }

    public int RegisterActiveServerPrefabs(bool logMissingSources = true)
    {
        IReadOnlyList<CustomPrefabRegistration> registrations = CustomPrefabRegistry.ActiveRegistrations;
        if (registrations.Count == 0)
        {
            return 0;
        }

        Dictionary<int, Entity> prefabsByGuid = GatherSourcePrefabs(registrations.Select(r => r.SourcePrefabGuid));
        int registeredCount = 0;

        foreach (CustomPrefabRegistration registration in registrations)
        {
            registeredCount += TryRegister(registration, prefabsByGuid, recordManifest: true, logMissingSources, out _) ? 1 : 0;
        }

        return registeredCount;
    }

    public bool TryRegister(
        CustomPrefabRegistration registration,
        bool recordManifest,
        out string reason)
        => TryRegister(registration, recordManifest, logMissingSources: true, out reason);

    public bool TryRegister(
        CustomPrefabRegistration registration,
        bool recordManifest,
        bool logMissingSources,
        out string reason)
    {
        ReadbackEntity = Entity.Null;
        Dictionary<int, Entity> prefabsByGuid = GatherSourcePrefabs(new[] { registration.SourcePrefabGuid });
        return TryRegister(registration, prefabsByGuid, recordManifest, logMissingSources, out reason);
    }

    static Dictionary<int, Entity> GatherSourcePrefabs(IEnumerable<int> sourcePrefabGuids)
    {
        HashSet<int> wanted = sourcePrefabGuids.ToHashSet();
        Dictionary<int, Entity> prefabsByGuid = [];
        EntityQuery prefabQuery = VWorld.EntityManager.CreateEntityQuery(new EntityQueryDesc
        {
            All = PrefabGuidComponent,
            Options = EntityQueryOptions.IncludeAll
        });

        NativeArray<Entity> entities = prefabQuery.ToEntityArray(Allocator.Temp);
        try
        {
            foreach (Entity entity in entities)
            {
                if (entity.TryGetComponent(out PrefabGUID prefabGuid)
                    && wanted.Contains(prefabGuid._Value))
                {
                    prefabsByGuid[prefabGuid._Value] = entity;
                }
            }
        }
        finally
        {
            if (entities.IsCreated)
            {
                entities.Dispose();
            }

            prefabQuery.Dispose();
        }

        return prefabsByGuid;
    }

    bool TryRegister(
        CustomPrefabRegistration registration,
        IReadOnlyDictionary<int, Entity> prefabsByGuid,
        bool recordManifest,
        bool logMissingSources,
        out string reason)
    {
        if (!prefabsByGuid.TryGetValue(registration.SourcePrefabGuid, out Entity sourcePrefab)
            || !sourcePrefab.Exists())
        {
            reason = "source prefab missing";
            if (logMissingSources)
            {
                VWorld.Log.LogWarning($"[CustomPrefabs] Source prefab missing; provider={registration.ProviderId}, sourcePrefabGuid={registration.SourcePrefabGuid}.");
            }

            return false;
        }

        CustomPrefabRegistry.TryGetEditPlan(registration.GeneratedPrefabGuid, out CustomPrefabEditPlan editPlan);
        if (!RegisterClone(registration, sourcePrefab, editPlan ?? CustomPrefabEditPlan.Empty, out reason))
        {
            return false;
        }

        if (recordManifest)
        {
            _manifestStore.RecordRegistration(registration);
        }

        return true;
    }

    bool VerifyRoot(Entity target, BuffRootValues expected, out string reason)
    {
        ReadbackDigest = BuffRootValues.ReadClone(new EntityBuffRoot(target))?.Digest();
        reason = "root readback mismatch";
        return ReadbackDigest == expected.Digest();
    }

    bool RegisterClone(
        CustomPrefabRegistration registration,
        Entity sourcePrefab,
        CustomPrefabEditPlan editPlan,
        out string reason)
    {
        reason = string.Empty;
        PrefabGUID sourcePrefabGuid = new(registration.SourcePrefabGuid);
        if (!PrefabLookupUtility.TryGetConvertedAssetDataForPrefab(sourcePrefabGuid, out ConvertedAssetData sourceAsset))
        {
            reason = "converted asset data missing";
            VWorld.Log.LogWarning($"[CustomPrefabs] ConvertedAssetData not found; provider={registration.ProviderId}, sourcePrefabGuid={registration.SourcePrefabGuid}.");
            return false;
        }

        PrefabGUID generatedPrefabGuid = new(registration.GeneratedPrefabGuid);
        AssetGuid generatedAssetGuid = new CustomPrefabIds(
            registration.GeneratedPrefabGuid,
            registration.GeneratedAssetGuid).ToAssetGuid();
        ConvertedAssetData convertedAssetData = new()
        {
            AssetGuid = generatedAssetGuid,
            AssetName = new FixedString128Bytes(registration.GeneratedAssetName),
            LabelFlags = sourceAsset.LabelFlags
        };

        PrefabCollectionSystem prefabCollectionSystem = VWorld.GetSystem<PrefabCollectionSystem>();
        ulong world = prefabCollectionSystem.World.SequenceNumber;
        if (world != registeredWorld)
        {
            verifiedClones.Clear();
            registeredWorld = world;
        }
        ReadbackDigest = null;
        var author = VWorld.IsServer ? PrefabOffers.Find(registration.GeneratedPrefabGuid) : null;
        var root = _offeredRoot ?? author?.RegisteredValues;
        var plan = _offeredPlan ?? author?.ServerPlan;
        var source = new EntityRootEditTarget(sourcePrefab);
        var desired = plan == null ? null : RootRecipeWire.Digest(plan, RootRecipeWire.Expect(plan, source));
        var stock = _offeredStock ?? author?.StockPlan;
        if (stock != null)
        {
            var nativeSource = stock.Target(VWorld.EntityManager, sourcePrefab);
            // Review-only observation before instantiation or edits. Read the original root.
            foreach (var row in stock.Rows)
            {
                var bytes = nativeSource.Read(row);
                var state = bytes == null ? "absent" : Convert.ToHexString(bytes);
                VWorld.Log.LogInfo($"[CustomPrefabs] Stock source readback; source={registration.SourcePrefabGuid}, prefab={registration.GeneratedPrefabGuid}, row={row.Name}, bytes={state}.");
            }
            desired = stock.Expected(nativeSource.Read);
            if (desired == null || (_offeredStock?.OfferedStateDigest != null && desired != _offeredStock.OfferedStateDigest))
            { reason = "stock source expectation differs"; return false; }
        }
        bool known = verifiedClones.TryGetValue(registration.GeneratedPrefabGuid, out var verified);
        Entity expected = known && verified.Recipe == registration ? verified.Target : Entity.Null;
        var before = ReadMapping(prefabCollectionSystem, generatedPrefabGuid, convertedAssetData, expected);
        if (before == CloneMapping.Exact)
        {
            if (verified.RootDigest != (desired ?? root?.Digest()))
            {
                reason = "existing clone recipe differs";
                return false;
            }
            if (root != null && !VerifyRoot(expected, root, out reason)) return false;
            if (plan != null)
            {
                ReadbackDigest = RootRecipeWire.Readback(plan, new EntityRootEditTarget(expected));
                if (ReadbackDigest != desired) { reason = "existing root readback mismatch"; return false; }
            }
            if (stock != null)
            {
                ReadbackDigest = stock.Readback(stock.Target(VWorld.EntityManager, expected).Read);
                if (ReadbackDigest != desired) { reason = "existing stock root readback mismatch"; return false; }
            }
            if (plan != null || stock != null) ReadbackEntity = expected;
            reason = "verified existing clone";
            return true;
        }
        if (before != CloneMapping.Absent || known)
        {
            reason = "missing, partial or conflicting clone mapping";
            return false;
        }
        Entity prefabTarget = VWorld.EntityManager.Instantiate(sourcePrefab);
        prefabTarget.With((ref PrefabGUID prefabGuid) =>
        {
            prefabGuid = generatedPrefabGuid;
        });
        prefabTarget.Add<Prefab>();

        CustomPrefabEditReceipt editReceipt = editPlan.Apply(registration, prefabTarget);
        if (editReceipt.TotalCount > 0)
        {
            VWorld.Log.LogInfo($"[CustomPrefabs] Applied custom prefab edit plan; provider={registration.ProviderId}, generatedPrefabGuid={registration.GeneratedPrefabGuid}, plan={editReceipt.PlanName}, applied={editReceipt.AppliedCount}, skipped={editReceipt.SkippedCount}, edits={string.Join(",", editReceipt.Messages)}.");
        }

        if (plan != null)
        {
            var clone = new EntityRootEditTarget(prefabTarget);
            try
            {
                foreach (var operation in plan) operation.Apply(clone);
                if (RootRecipeWire.Readback(plan, clone) != desired)
                {
                    VWorld.EntityManager.DestroyEntity(prefabTarget);
                    reason = "required root operation readback mismatch";
                    return false;
                }
            }
            catch
            {
                if (prefabTarget.Exists()) VWorld.EntityManager.DestroyEntity(prefabTarget);
                throw;
            }
        }

        if (stock != null)
        {
            try
            {
                if (stock.Apply(stock.Target(VWorld.EntityManager, prefabTarget)) != desired)
                    throw new InvalidDataException("Stock clone apply/readback failed.");
            }
            catch
            {
                if (prefabTarget.Exists()) VWorld.EntityManager.DestroyEntity(prefabTarget);
                throw;
            }
        }
        if (author?.Edit != null || root != null)
        {
            try
            {
                if (!BuffRootValues.TryApply(new EntityBuffRoot(prefabTarget), author?.Edit, ref root) ||
                    (author?.RegisteredValues != null && author.RegisteredValues.Digest() != root.Digest()))
                {
                    reason = "required root edit failed";
                    VWorld.EntityManager.DestroyEntity(prefabTarget);
                    return false;
                }
            }
            catch
            {
                if (prefabTarget.Exists()) VWorld.EntityManager.DestroyEntity(prefabTarget);
                throw;
            }
        }

        if (!prefabCollectionSystem._PrefabDataLookup.TryAdd(generatedPrefabGuid, convertedAssetData))
        {
            VWorld.EntityManager.DestroyEntity(prefabTarget);
            reason = "asset insertion refused";
            return false;
        }
        if (!prefabCollectionSystem._PrefabGuidToEntityMap.TryAdd(generatedPrefabGuid, prefabTarget))
        {
            // Main-thread insertion: roll back only the asset row inserted above.
            prefabCollectionSystem._PrefabDataLookup.Remove(generatedPrefabGuid);
            VWorld.EntityManager.DestroyEntity(prefabTarget);
            reason = "entity insertion refused";
            return false;
        }

        RegisterPrefab registerPrefab = new()
        {
            AssetGuid = generatedAssetGuid,
            Name = new FixedString128Bytes(registration.GeneratedAssetName),
            PrefabEntity = prefabTarget,
            Caller = new FixedString512Bytes($"Emberglass custom prefab proof: {registration.ProviderId}")
        };
        RegisterPrefabEvent registerPrefabEvent = new()
        {
            PrefabGUID = generatedPrefabGuid
        };

        Entity registerPrefabEntity = VWorld.EntityManager.CreateEntity(RegisterPrefabComponents);
        registerPrefabEntity.Write(registerPrefab);
        registerPrefabEntity.Write(registerPrefabEvent);

        OwnedPrefabStartup.RegisterExplicitly(prefabCollectionSystem);
        if (ReadMapping(prefabCollectionSystem, generatedPrefabGuid, convertedAssetData, prefabTarget) != CloneMapping.Exact)
        {
            reason = "post-registration clone mapping mismatch";
            return false;
        }
        if (root != null && !VerifyRoot(prefabTarget, root, out reason)) return false;
        if (plan != null)
        {
            ReadbackDigest = RootRecipeWire.Readback(plan, new EntityRootEditTarget(prefabTarget));
            if (ReadbackDigest != desired) { reason = "post-registration root readback mismatch"; return false; }
            if (author != null)
                author.ExpectedClientDigest = RootRecipeWire.Digest(author.ClientPlan, RootRecipeWire.Expect(author.ClientPlan, source));
        }
        if (stock != null)
        {
            ReadbackDigest = stock.Readback(stock.Target(VWorld.EntityManager, prefabTarget).Read);
            if (ReadbackDigest != desired) { reason = "registered stock root readback mismatch"; return false; }
            if (author != null) author.ExpectedClientDigest = ReadbackDigest;
            VWorld.Log.LogInfo($"[CustomPrefabs] Registered stock root readback; prefab={registration.GeneratedPrefabGuid} digest={ReadbackDigest}.");
        }
        if (author?.Edit != null) author.RegisteredValues = root;
        verifiedClones.Add(registration.GeneratedPrefabGuid, (registration, prefabTarget, ReadbackDigest));
        if (plan != null || stock != null) ReadbackEntity = prefabTarget;
        reason = "registered";
        string runtimeSide = VWorld.IsClient ? "client mirror" : "server";
        VWorld.Log.LogInfo($"[CustomPrefabs] Registered {runtimeSide} prefab clone; provider={registration.ProviderId}, sourcePrefabGuid={registration.SourcePrefabGuid}, generatedPrefabGuid={registration.GeneratedPrefabGuid}, generatedAssetName={registration.GeneratedAssetName}.");
        return true;
    }
}
