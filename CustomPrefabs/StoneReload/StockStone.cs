#nullable enable

using System.Reflection;
using System.Runtime.InteropServices;
using Emberglass.CustomPrefabs;
using HarmonyLib;
using Il2CppInterop.Runtime;
using ProjectM;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static PrefabGUID Key => new() { _Value = StoneIdentity.Ids.GeneratedPrefabGuid };
    private static StoneBudget Budget = new();
    private static ulong serverWorld;
    private static Entity root, prefabRequest, itemRequest;
    private static ItemData expectedStock;
    private static StoneIndexReceipt? preLoadIndex;
    private static bool posting, posted, registered, loaderOpen, remapReturned, observed;

    private struct Original
    {
        internal bool Entered, Returned, Ran, Delay;
        internal StoneBudget.Credit? DelayCredit;
        internal bool Normal(Exception? exception) => Entered && Returned && Ran && exception == null;
    }

    private static void InstallStock(StoneBudget.Credit credit, bool ordinary = false)
    {
        var harmony = new Harmony("io.zfolmt.emberglass.stone-ordinary-reload-server");
        Install(typeof(PrefabCollectionSystem), "RegisterPrefabs", 100672254, ordinary ? nameof(BeforeOrdinaryRegistration) : nameof(BeforeRegistration), nameof(AfterRegistration));
        Install(typeof(LoadPersistenceSystemV2), "OnUpdate", 100680371, ordinary ? nameof(BeforeOrdinaryLoader) : nameof(BeforeLoader), ordinary ? nameof(AfterOrdinaryLoader) : nameof(AfterLoader));
        void Install(Type type, string name, int token, string prefix, string finalizer)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var target = credit.Read(() => type.GetMethods(flags).Single(m => m.Name == name && m.MetadataToken == token));
            Probe.Require(target.ReturnType == typeof(void) && target.GetParameters().Length == 0
                && credit.Read(() => Harmony.GetPatchInfo(target))?.Owners.Count is null or 0, "stone-hook-pin");
            HarmonyMethod Callback(string method, int priority) =>
                new(typeof(StoneServer).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!) { priority = priority };
            credit.Charge();
            harmony.Patch(target, Callback(prefix, Priority.First), Callback(nameof(OriginalReturned), Priority.Last),
                finalizer: Callback(finalizer, Priority.Last));
            var installed = credit.Read(() => Harmony.GetPatchInfo(target));
            Probe.Require(installed?.Owners.SequenceEqual(new[] { harmony.Id }) == true
                && installed.Prefixes.Count == 1 && installed.Postfixes.Count == 1 && installed.Finalizers.Count == 1
                && installed.Transpilers.Count == 0, "stone-hook-chain");
        }
    }

    private static void OriginalReturned(bool __runOriginal, ref Original __state)
    {
        if (__state.Entered) { __state.Returned = true; __state.Ran = __runOriginal; }
    }

    private static void BeforeRegistration(PrefabCollectionSystem __instance, out Original __state)
    {
        __state = default;
        if (posting) RefuseStone(StoneStage.Post, new StoneCheckFailure("stone-registration-reentry"));
        if (OwnedPrefabStartup.ExplicitRegistration || posted || Volatile.Read(ref permission) == null) return;
        var stage = StoneStage.Source;
        string directSite = "";
        try
        {
            MatchThread();
            var scan = Budget.Begin(StoneWork.Source);
            TryPostFromSource(scan, __instance, ref stage, ref directSite);
            __state.Entered = posted;
        }
        catch (Exception failure) { RefuseStone(stage, failure, directSite); }
    }

    private static void TryPostFromSource(StoneBudget.Credit scan, PrefabCollectionSystem __instance,
        ref StoneStage stage, ref string directSite)
    {
        VerifyConsumerBeforeRegistration();
        var world = scan.Read(() => __instance.World);
        if (world == null || !scan.Read(() => world.IsCreated) || !scan.Read(() => world.IsServerWorld())) return;
        var manager = scan.Read(() => world.EntityManager);
        var prefabs = scan.Read(() => __instance._PrefabGuidToEntityMap);
        if (!scan.Read(() => prefabs.IsCreated)) return;
        Probe.Require(scan.Read(() => prefabs.Capacity) is > 0 and <= 65536, "stone-prefab-map-bound");
        var sourceKey = new PrefabGUID { _Value = StoneIdentity.SourceGuid };
        Entity source = default;
        if (!scan.Read(() => prefabs.TryGetValue(sourceKey, out source))) return;
        var dataIndex = scan.Read(() => TypeManager.GetTypeIndex(Il2CppType.Of<ItemData>()));
        var item = ReadItem(scan, manager, source, dataIndex);
        var stock = ReadStockMap(scan, world);
        ItemData registeredSource = default;
        if (!scan.Read(() => StoneItemAbi.TryLookup(stock, sourceKey, out registeredSource))) return;
        Probe.Require(SameItem(item, registeredSource) && item.ItemTypeGUID._Value == StoneIdentity.SourceGuid
            && item.Entity.Equals(Entity.Null) && item.MaxAmount is > 1 and <= 10000, "stone-source-values");
        var assetMap = scan.Read(() => __instance._PrefabDataLookup);
        Probe.Require(scan.Read(() => assetMap.IsCreated) && scan.Read(() => assetMap.Capacity) is > 0 and <= 65536
            && scan.Read(() => assetMap.TryGetValue(sourceKey, out _))
            && !scan.Read(() => assetMap.TryGetValue(Key, out _))
            && !scan.Read(() => prefabs.TryGetValue(Key, out _))
            && !scan.Read(() => StoneItemAbi.TryLookup(stock, Key, out _)), "stone-source-asset-or-collision");
        serverWorld = scan.Read(() => world.SequenceNumber);
        if (delayPhase == DelayPhase.OriginalOpen)
            Probe.Require(serverWorld == delayWorld, "stone-delay-source-world");
        expectedStock = registeredSource;
        stage = StoneStage.Post;
        var write = Budget.Begin(StoneWork.Post);
        posting = true;
        try { Post(write, manager, source, dataIndex, item, ref directSite); }
        finally { posting = false; }
        posted = true;
    }

    private static unsafe void Post(StoneBudget.Credit credit, EntityManager manager, Entity source, TypeIndex dataIndex, ItemData item,
        ref string directSite)
    {
        var prefab = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<Prefab>()));
        var links = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<LinkedEntityGroup>()));
        var eventType = credit.Read(() => ComponentType.ReadWrite(Il2CppType.Of<RegisterPrefabEvent>()));
        var register = credit.Read(() => ComponentType.ReadWrite(Il2CppType.Of<RegisterPrefab>()));
        var itemType = credit.Read(() => ComponentType.ReadWrite(dataIndex));
        Probe.Require(credit.Read(() => manager.HasComponent(source, prefab))
            && !credit.Read(() => manager.HasComponent(source, links))
            && !credit.Read(() => manager.HasComponent(source, eventType))
            && !credit.Read(() => manager.HasComponent(source, register)), "stone-source-shape");
        root = credit.Read(() => manager.Instantiate(source));
        Probe.Require(Live(root) && root != source && credit.Read(() => manager.Exists(root))
            && credit.Read(() => manager.AddComponent(root, prefab)), "stone-clone-prefab");
        credit.Charge();
        directSite = "clone-prefab-guid-write";
        manager.SetComponentData(root, Key);
        directSite = "";
        item.ItemTypeGUID = Key;
        StoneItemAbi.Encode(in item, out var nativeRow);
        credit.Charge();
        directSite = "clone-item-data-write";
        manager.SetComponentDataRaw(root, dataIndex, &nativeRow, StoneItemAbi.NativeBytes);
        directSite = "";
        prefabRequest = credit.Read(() => manager.CreateEntity(register, eventType, prefab));
        itemRequest = credit.Read(() => manager.CreateEntity(itemType, eventType, prefab));
        Probe.Require(Live(prefabRequest) && Live(itemRequest) && prefabRequest != itemRequest
            && prefabRequest != root && itemRequest != root, "stone-request-identity");
        var asset = credit.Read(StoneIdentity.Ids.ToAssetGuid);
        var name = credit.Read(() => new FixedString128Bytes(StoneIdentity.AssetName));
        var caller = credit.Read(() => new FixedString512Bytes("Emberglass Stone server check"));
        credit.Charge();
        directSite = "prefab-request-fields-write";
        manager.SetComponentData(prefabRequest, new RegisterPrefab { AssetGuid = asset, Name = name, PrefabEntity = root, Caller = caller });
        credit.Charge();
        directSite = "prefab-request-event-write";
        manager.SetComponentData(prefabRequest, new RegisterPrefabEvent { PrefabGUID = Key });
        credit.Charge();
        directSite = "item-request-event-write";
        manager.SetComponentData(itemRequest, new RegisterPrefabEvent { PrefabGUID = Key });
        credit.Charge();
        directSite = "item-request-data-write";
        manager.SetComponentDataRaw(itemRequest, dataIndex, &nativeRow, StoneItemAbi.NativeBytes);
    }

    private static Exception? AfterRegistration(Original __state, Exception? __exception)
    {
        if (!__state.Entered) return __exception;
        try
        {
            MatchThread();
            Probe.Require(__state.Normal(__exception) && posted && !registered, "stone-registration-return");
            if (ordinaryArmed) delayPhase = DelayPhase.Registered;
            registered = true;
        }
        catch (Exception failure) { RefuseStone(StoneStage.RegistrationReturn, failure); }
        return __exception;
    }

    private static void BeforeLoader(LoadPersistenceSystemV2 __instance, out Original __state)
    {
        __state = default;
        if (observed || Volatile.Read(ref permission) == null) return;
        try
        {
            MatchThread();
            Probe.Require(!loaderOpen && registered, "stone-loader-before-stock-registration");
            if (preLoadIndex == null)
                preLoadIndex = Readback(Budget.Begin(StoneWork.PreLoadReadback), __instance);
            loaderOpen = true;
            __state.Entered = true;
        }
        catch (Exception failure) { RefuseStone(StoneStage.LoaderEnter, failure); }
    }

    private static Exception? AfterLoader(LoadPersistenceSystemV2 __instance, Original __state, Exception? __exception)
    {
        if (!__state.Entered) return __exception;
        var stage = StoneStage.LoaderReturn;
        try
        {
            MatchThread();
            Probe.Require(__state.Normal(__exception) && loaderOpen, "stone-loader-original");
            if (remapReturned)
            {
                Probe.Require(registered, "stone-loader-before-registration");
                stage = StoneStage.Readback;
                var receipt = Readback(Budget.Begin(StoneWork.Readback), __instance);
                Probe.Require(receipt == preLoadIndex, "stone-loader-registration-drift");
                stage = StoneStage.IndexReceipt;
                _ = Budget.Begin(StoneWork.Record);
                Probe.Write(Probe.IndexFile, receipt);
                observed = true;
                _ = AwaitInventoryReadPermit(receipt);
            }
        }
        catch (Exception failure) { RefuseStone(stage, failure); }
        finally { loaderOpen = false; }
        return __exception;
    }

    private static unsafe StoneIndexReceipt Readback(StoneBudget.Credit credit, LoadPersistenceSystemV2 receiver, bool captureOwner = false)
    {
        var world = credit.Read(() => receiver.World);
        Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.IsServerWorld())
            && credit.Read(() => world.SequenceNumber) == serverWorld, "stone-loader-world");
        var manager = credit.Read(() => world!.EntityManager);
        Probe.Require(!credit.Read(() => manager.Exists(prefabRequest)) && !credit.Read(() => manager.Exists(itemRequest))
            && credit.Read(() => manager.Exists(root)), "stone-request-retirement");
        var pcType = credit.Read(() => Il2CppType.Of<PrefabCollectionSystem>());
        var pc = credit.Read(() => world!.GetExistingSystemManaged(pcType).TryCast<PrefabCollectionSystem>());
        Probe.Require(pc != null && credit.Read(() => pc.World.SequenceNumber) == serverWorld, "stone-prefab-owner");
        var prefabs = credit.Read(() => pc!._PrefabGuidToEntityMap);
        Entity clone = default;
        Probe.Require(credit.Read(() => prefabs.IsCreated) && credit.Read(() => prefabs.Capacity) is > 0 and <= 65536
            && credit.Read(() => prefabs.TryGetValue(Key, out clone)) && clone == root, "stone-prefab-readback");
        var dataIndex = credit.Read(() => TypeManager.GetTypeIndex(Il2CppType.Of<ItemData>()));
        var cloneRow = ReadItem(credit, manager, root, dataIndex);
        var map = ReadStockMap(credit, world!);
        ItemData stock = default, inserted = default;
        Probe.Require(credit.Read(() => StoneItemAbi.TryLookup(map, new PrefabGUID { _Value = StoneIdentity.SourceGuid }, out stock))
            && credit.Read(() => StoneItemAbi.TryLookup(map, Key, out inserted))
            && stock.ItemTypeGUID._Value == StoneIdentity.SourceGuid && inserted.ItemTypeGUID._Value == Key._Value
            && cloneRow.ItemTypeGUID._Value == Key._Value && SameItem(stock, expectedStock)
            && SameItem(inserted, cloneRow) && SameItem(inserted, stock), "stone-item-map-readback");

        var type = credit.Read(() => Il2CppType.Of<BuildItemKeyLookupSystem>());
        var unmanaged = credit.Read(() => world!.Unmanaged);
        var handle = credit.Read(() => unmanaged.GetExistingUnmanagedSystem(type));
        Probe.Require(!handle.Equals(default(SystemHandle)) && Live(handle.m_Entity)
            && credit.Read(() => manager.Exists(handle.m_Entity)), "stone-item-key-owner");
        var keyIndex = credit.Read(() => TypeManager.GetTypeIndex(Il2CppType.Of<ItemKeyLookup>()));
        var raw = (ItemKeyLookup*)credit.Read(() => (nint)manager.GetComponentDataRawRO(handle.m_Entity, keyIndex));
        Probe.Require(raw != null && sizeof(ItemKeyLookup) == 16, "stone-item-key-layout");
        credit.Charge();
        var key = *raw;
        Probe.Require(credit.Read(() => key.Items.IsCreated) && credit.Read(() => key.ItemToIndex.IsCreated)
            && credit.Read(() => key.ItemToIndex.Capacity) is > 0 and <= 65536, "stone-item-key-container");
        int index = -1;
        int count = credit.Read(() => key.Items.Length);
        Probe.Require(credit.Read(() => key.ItemToIndex.TryGetValue(Key, out index))
            && count is > 0 and <= 65536 && index >= 0 && index < count, "stone-item-key-index");
        int reverse = credit.Read(() => key.Items[index]._Value);
        Probe.Require(reverse == Key._Value, "stone-item-key-reverse");
        var receipt = new StoneIndexReceipt(permission, serverWorld, Key._Value, index, count, reverse, stock.MaxAmount, inserted.MaxAmount,
            cloneRow.MaxAmount, prefabRequest.Index, prefabRequest.Version, itemRequest.Index, itemRequest.Version, true, true);
        if (captureOwner) savedRemovalOwner = CaptureSavedOwner(credit, world!, manager, receipt);
        return receipt;
    }

    private static NativeParallelHashMap<PrefabGUID, ItemData> ReadStockMap(StoneBudget.Credit credit, World world)
    {
        var type = credit.Read(() => Il2CppType.Of<GameDataSystem>());
        var system = credit.Read(() => world.GetExistingSystemManaged(type).TryCast<GameDataSystem>());
        Probe.Require(system != null, "stone-game-data-owner");
        var map = credit.Read(() => system!.ItemHashLookupMap);
        Probe.Require(credit.Read(() => map.IsCreated) && credit.Read(() => map.Capacity) is > 0 and <= 65536, "stone-item-map-bound");
        return map;
    }

    private static unsafe ItemData ReadItem(StoneBudget.Credit credit, EntityManager manager, Entity entity, TypeIndex index)
    {
        Probe.Require(Live(entity), "stone-item-identity");
        StoneItemAbi.RequireLayout();
        var component = credit.Read(() => ComponentType.ReadOnly(index));
        Probe.Require(credit.Read(() => manager.HasComponent(entity, component)), "stone-item-component-missing");
        var raw = (ItemData*)credit.Read(() => (nint)manager.GetComponentDataRawRO(entity, index));
        Probe.Require(raw != null, "stone-item-component");
        credit.Charge();
        return *raw;
    }

    private static bool Live(Entity e) => e.Index > 0 && e.Version > 0;
    private static bool SameItem(ItemData a, ItemData b) => a.SilverValue.Equals(b.SilverValue) && a.Entity == b.Entity
        && a.DropItemPrefab._Value == b.DropItemPrefab._Value && a.DropItemArc._Value == b.DropItemArc._Value
        && a.MaxAmount == b.MaxAmount && a.ItemType == b.ItemType && a.ItemCategory == b.ItemCategory
        && a.RemoveOnConsume == b.RemoveOnConsume && a.SortOrder == b.SortOrder;
    private static void MatchThread() => Probe.Require(managedOwnerThread == Environment.CurrentManagedThreadId, "stone-owner-thread");
}
