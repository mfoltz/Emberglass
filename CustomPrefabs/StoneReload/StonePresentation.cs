#nullable enable

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using ProjectM;
using Stunlock.Core;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneClient
{
    private static Entity presentationRequest;
    private static nint presentationSystem, sourceObject;
    private static ClientReady? readyForPresentation;
    private static bool presentationPosted, presentationEntered, presentationDone;

    // The stock job walks 16-byte RegisterManagedDataEvent rows.
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PresentationEvent
    {
        [FieldOffset(0)] internal ulong TypeHash;
        [FieldOffset(8)] internal PrefabGUID Prefab;
    }

    private static GameDataSystem TooltipData(World world, StoneBudget.Credit credit)
    {
        var type = credit.Read(Il2CppType.Of<GameDataSystem>);
        var system = credit.Read(() => world.GetExistingSystemManaged(type));
        var data = credit.Read(() => system.TryCast<GameDataSystem>());
        Probe.Require(data != null && credit.Read(() => data!.World.SequenceNumber) == worldSequence,
            "stone-tooltip-world");
        return data!;
    }

    private static ManagedItemData SourcePresentation(ManagedDataRegistry registry, StoneBudget.Credit credit)
    {
        var sourceKey = new PrefabGUID { _Value = StoneIdentity.SourceGuid };
        ManagedItemData source = null!;
        Probe.Require(registry != null && credit.Read(() => registry.TryGetWithoutLogging(sourceKey, out source))
            && source != null && source.Pointer != IntPtr.Zero && credit.Read(() => source.Icon) != null, "stone-stock-presentation-missing");
        return source!;
    }

    private static unsafe void PostPresentation(World world, ClientReady? ready)
    {
        Probe.Require(presentationRequest == Entity.Null && readyForPresentation == null
            && (ready != null ? ready.World == worldSequence : ordinaryProof != null) && InTime, "stone-presentation-post-scope");
        var credit = Budget.Begin(ClientWork.PresentationPost);
        var manager = credit.Read(() => world!.EntityManager);
        var type = credit.Read(Il2CppType.Of<ManagedDataSystem>);
        var system = credit.Read(() => world.GetExistingSystemManaged(type));
        Probe.Require(system != null && credit.Read(() => system.World.SequenceNumber) == worldSequence,
            "stone-presentation-system");
        presentationSystem = system!.Pointer;
        var data = TooltipData(world!, credit);
        var registry = credit.Read(() => data.ManagedDataRegistry);
        var source = SourcePresentation(registry, credit);
        Probe.Require(!credit.Read(() => registry.TryGetWithoutLogging<ManagedItemData>(Key, out _)), "stone-presentation-collision");

        var itemType = credit.Read(Il2CppType.Of<ManagedItemData>);
        var itemIndex = credit.Read(() => TypeManager.GetTypeIndex(itemType));
        Probe.Require(itemIndex.Value != 0, "stone-presentation-type-index");
        credit.Charge();
        ref TypeManager.TypeInfo result = ref TypeManager.GetTypeInfo(itemIndex);
        nint boxed = (nint)Unsafe.AsPointer(ref result);
        Probe.Require(itemIndex.Value != 0 && boxed != 0, "stone-presentation-typeinfo");
        credit.Charge();
        var info = (TypeManager.TypeInfo*)IL2CPP.il2cpp_object_unbox(boxed);
        credit.Charge();
        Probe.Require(info != null && info->TypeIndex.Value == itemIndex.Value && info->StableTypeHash != 0,
            "stone-presentation-typehash");
        ulong typeHash = info->StableTypeHash;
        info = null;
        boxed = 0;

        var eventType = credit.Read(Il2CppType.Of<RegisterManagedDataEvent>);
        var eventIndex = credit.Read(() => TypeManager.GetTypeIndex(eventType));
        Probe.Require(StoneTypeInfo.ReadSize(credit, eventIndex, "stone-presentation-event-size") == sizeof(PresentationEvent),
            "stone-presentation-event-size");
        var descriptor = credit.Read(() => ComponentType.ReadWrite(eventIndex));
        var owned = credit.Read(() => manager.CreateEntity());
        Probe.Require(Live(owned), "stone-presentation-request-identity");
        credit.Charge();
        manager.AddComponentObject(owned, source);
        Probe.Require(credit.Read(() => manager.AddComponent(owned, descriptor)), "stone-presentation-request-component");
        var payload = new PresentationEvent { TypeHash = typeHash, Prefab = Key };
        credit.Charge();
        manager.SetComponentDataRaw(owned, eventIndex, &payload, sizeof(PresentationEvent));
        sourceObject = source.Pointer;
        readyForPresentation = ready;
        presentationRequest = owned;
        presentationPosted = true;
    }

    private static void BeforePresentation(ManagedDataSystem_Base __instance, out Call __state)
    {
        __state = default;
        if (!presentationPosted || presentationDone || __instance.Pointer != presentationSystem) return;
        try
        {
            MatchThread();
            Probe.Require(!presentationEntered && InTime,
                "stone-presentation-entry-scope");
            var credit = Budget.Begin(ClientWork.PresentationEntry);
            var world = credit.Read(() => __instance.World);
            Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.SequenceNumber) == worldSequence,
                "stone-presentation-entry-world");
            var without = credit.Read(() => __instance._RegisterManagedDataWithoutBlobAssetOwnerQuery);
            var with = credit.Read(() => __instance._RegisterManagedDataWithBlobAssetOwnerQuery);
            Probe.Require(credit.Read(() => without.CalculateEntityCount()) == 1
                && Same(credit.Read(() => without.GetSingletonEntity()), presentationRequest)
                && credit.Read(() => with.IsEmpty), "stone-presentation-query-scope");
            var dictionary = credit.Read(() => __instance._ManagedDataLookupMap);
            Probe.Require(dictionary != null, "stone-presentation-dictionary");
            var entries = credit.Read(() => dictionary!._entries);
            int count = credit.Read(() => dictionary!._count);
            int free = credit.Read(() => dictionary!._freeCount);
            Probe.Require(entries != null && credit.Read(() => entries.Length) is > 0 and <= 65536
                && count >= 0 && free >= 0 && free <= count && count < credit.Read(() => entries!.Length),
                "stone-presentation-no-spare-capacity");
            var data = TooltipData(world!, credit);
            var registry = credit.Read(() => data.ManagedDataRegistry);
            Probe.Require(SourcePresentation(registry, credit).Pointer == sourceObject
                && !credit.Read(() => registry.TryGetWithoutLogging<ManagedItemData>(Key, out _)), "stone-presentation-entry-drift");
            presentationEntered = true;
            __state.Witness = true;
        }
        catch (Exception failure) { Refuse(StoneStage.PresentationEntry, failure); }
    }

    private static Exception? AfterPresentation(ManagedDataSystem_Base __instance, Call __state, Exception? __exception)
    {
        if (!__state.Witness) return __exception;
        try
        {
            MatchThread();
            Probe.Require(__state.Normal(__exception) && presentationEntered && !presentationDone
                && __instance.Pointer == presentationSystem && InTime,
                "stone-presentation-original");
            var credit = Budget.Begin(ClientWork.PresentationReturn);
            var world = credit.Read(() => __instance.World);
            Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.SequenceNumber) == worldSequence,
                "stone-presentation-return-world");
            var manager = credit.Read(() => world!.EntityManager);
            var data = TooltipData(world!, credit);
            Probe.Require(itemMapSystem != 0 && credit.Read(() => data.Pointer) == itemMapSystem, "client-item-map-owner-drift");
            var registry = credit.Read(() => data.ManagedDataRegistry);
            var source = SourcePresentation(registry, credit);
            ManagedItemData generated = null!;
            Probe.Require(!credit.Read(() => manager.Exists(presentationRequest))
                && credit.Read(() => registry.TryGetWithoutLogging(Key, out generated))
                && generated != null && generated.Pointer == sourceObject && source.Pointer == sourceObject,
                "stone-presentation-binding-or-request");
            _ = Budget.Begin(ClientWork.Record);
            if (readyForPresentation != null)
                Probe.Write(Probe.PresentationFile, new StonePresentation(readyForPresentation,
                    presentationRequest.Index, presentationRequest.Version, true));
            else Plugin.Logger.LogInfo("Stone stock presentation verified on the client.");
            sourceObject = 0;
            itemMapSystem = 0;
            presentationDone = true;
        }
        catch (Exception failure) { Refuse(StoneStage.PresentationReturn, failure); }
        return __exception;
    }
}
