#nullable enable
using ProjectM;
using ProjectM.Terrain;
using System.Runtime.CompilerServices;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private enum DelayPhase { Unused, OriginalOpen, RequestsPosted, RegistrationOpen, Registered, WaitingForChunkDatabase }
    private const int MaxPendingReturns = 4;
    private static int pendingReturns;
    private static void FinishVerifiedWait(StoneBudget.Credit returnCredit)
    {
        delayPhase = DelayPhase.Registered;
        delayIdentityCredit = returnCredit;
    }
    private static bool FirstRetirementVerified => preLoadIndex is not null;
    private static DelayPhase delayPhase;
    private static bool delayAttempted;
    private static nint delayLoader, delayPrefabSystem;
    private static ulong delayWorld;
    private static int delayCounter;
    private static DelayObservation delayEntryObservation;
    private static bool delayReadEntry, verifyingDelay;
    // Only managed accounting credits cross callbacks. No map, component view or native wrapper does.
    private static StoneBudget.Credit? delayIdentityCredit, delayReadbackCredit;

    private static void BindOrdinaryLoader(LoadPersistenceSystemV2 loader)
    {
        var identity = Budget.Begin(StoneWork.Source);
        var world = identity.Read(() => loader.World);
        Probe.Require(world != null && identity.Read(() => world.IsCreated) && identity.Read(() => world.IsServerWorld())
            && identity.Read(() => world.SequenceNumber) == delayWorld, "stone-delay-loader-world");
        var system = identity.Read(() => loader._PrefabCollectionSystem);
        Probe.Require(system != null && identity.Read(() => system.Pointer) == delayPrefabSystem, "stone-delay-prefab-system");
        delayLoader = identity.Read(() => loader.Pointer);
        delayCounter = identity.Read(() => loader._WaitSomeFramesBeforeInitOnStartup);
        Probe.Require(delayLoader != 0 && delayCounter is >= 0 and <= 5, "stone-delay-entry");
        delayIdentityCredit = identity;
    }

    private static StoneBudget.Credit EnterDelay(LoadPersistenceSystemV2 loader)
    {
        bool resuming = delayPhase == DelayPhase.WaitingForChunkDatabase;
        delayAttempted = true;
        var credit = Budget.Begin(StoneWork.Source);
        delayPhase = DelayPhase.OriginalOpen;
        var world = credit.Read(() => loader.World);
        Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.IsServerWorld()),
            "stone-delay-world");
        var worldNumber = credit.Read(() => world!.SequenceNumber);
        nint loaderPointer = credit.Read(() => loader.Pointer);
        var system = credit.Read(() => loader._PrefabCollectionSystem);
        Probe.Require(system != null, "stone-delay-prefab-system");
        nint systemPointer = credit.Read(() => system!.Pointer);
        int count = credit.Read(() => loader._WaitSomeFramesBeforeInitOnStartup);
        Probe.Require(loaderPointer != 0 && systemPointer != 0 && IsPositiveDelay(count), "stone-delay-entry");
        if (resuming)
        {
            Probe.Require(worldNumber == delayWorld && loaderPointer == delayLoader && systemPointer == delayPrefabSystem,
                "stone-delay-wait-owner");
            Probe.Require(count == 5, "stone-delay-wait-count");
        }
        else
        {
            delayWorld = worldNumber;
            delayLoader = loaderPointer;
            delayPrefabSystem = systemPointer;
        }
        delayCounter = count;
        if (delayCounter == 5)
            delayEntryObservation = ObserveDelay(credit, loader);
        return credit;
    }

    private enum DelayCondition { Unavailable, Initialized, NoSelectedSave, NoTerrainSingleton, ChunkDatabasePending, StartupChunksPending, Ready }
    private readonly record struct DelayObservation(DelayCondition Condition, int Pending = 0)
    {
        internal bool CanWaitWith(DelayObservation atReturn) =>
            Condition == atReturn.Condition &&
            (Condition == DelayCondition.ChunkDatabasePending ||
             (Condition == DelayCondition.StartupChunksPending && Pending > 0 && Pending == atReturn.Pending));

        internal string Label() => Condition == DelayCondition.StartupChunksPending
            ? FormattableString.Invariant($"StartupChunksPending({Pending})") : Condition.ToString();
    }

    // Measure field addresses on managed locals. The stock copies are 1,076 and
    // 32 bytes; the pinned server CLR omits their trailing padding.
    private static bool HasDelayScalarLayout()
    {
        if (Unsafe.SizeOf<EntityQuery>() != 16 || Unsafe.SizeOf<ServerRuntimeSettings>() != 1074 ||
            Unsafe.SizeOf<TerrainManager.SystemData>() != 28)
            return false;

        ServerRuntimeSettings settings = default;
        TerrainManager.SystemData terrain = default;
        return MatchesScalar(ref settings, in settings.SaveToLoad.hasValue, 516, 1) &&
            MatchesScalar(ref terrain, in terrain._ChunkDatabaseInitialized, 16, 1) &&
            MatchesScalar(ref terrain, in terrain._WaitingForChunksToLoadOnStartupCount, 24, 4);
    }

    private static bool MatchesScalar<T, TField>(ref T value, in TField field, int offset, int width)
        where T : struct where TField : struct
    {
        ref byte start = ref Unsafe.As<T, byte>(ref value);
        ref byte member = ref Unsafe.As<TField, byte>(ref Unsafe.AsRef(in field));
        return Unsafe.SizeOf<TField>() == width && offset >= 0 && offset <= Unsafe.SizeOf<T>() - width &&
            Unsafe.ByteOffset(ref start, ref member).ToInt64() == offset;
    }

    // Snapshot the same queries in stock order. Keep only scalars across the original.
    private static DelayObservation ObserveDelay(StoneBudget.Credit credit, LoadPersistenceSystemV2 loader)
    {
        if (!HasDelayScalarLayout())
            return new(DelayCondition.Unavailable);
        try
        {
            if (credit.Read(() => loader._Initialized)) return new(DelayCondition.Initialized);
            var settingsQuery = credit.Read(() => loader.__query_1555833558_1);
            var settings = credit.Read(() => settingsQuery.GetSingleton<ServerRuntimeSettings>());
            if (!settings.SaveToLoad.hasValue) return new(DelayCondition.NoSelectedSave);
            var terrainQuery = credit.Read(() => loader.__query_1555833558_2);
            if (!credit.Read(() => terrainQuery.HasSingleton<TerrainManager.SystemData>()))
                return new(DelayCondition.NoTerrainSingleton);
            var terrain = credit.Read(() => terrainQuery.GetSingleton<TerrainManager.SystemData>());
            if (!terrain._ChunkDatabaseInitialized) return new(DelayCondition.ChunkDatabasePending);
            int pending = terrain._WaitingForChunksToLoadOnStartupCount;
            return pending == 0 ? new(DelayCondition.Ready) : new(DelayCondition.StartupChunksPending, pending);
        }
        catch (StoneCallFailure) { return new(DelayCondition.Unavailable); }
    }

    private static bool IsPositiveDelay(int count) => count is >= 1 and <= 5;
    private static bool ConfirmedDelay(int before, int after) => IsPositiveDelay(before) && after == before - 1;

    private static void CompleteDelay(LoadPersistenceSystemV2 loader, StoneBudget.Credit credit)
    {
        Probe.Require(credit.Read(() => loader.Pointer) == delayLoader, "stone-delay-return-loader");
        int before = delayCounter;
        int after = credit.Read(() => loader._WaitSomeFramesBeforeInitOnStartup);
        if (!ConfirmedDelay(before, after))
        {
            string samples = "";
            if (before == 5 && after == 5)
            {
                var atReturn = ObserveDelay(credit, loader);
                if (FirstRetirementVerified && posted && registered && delayEntryObservation.CanWaitWith(atReturn))
                {
                    FinishVerifiedWait(credit);
                    return;
                }
                if (pendingReturns < MaxPendingReturns && delayEntryObservation.CanWaitWith(atReturn))
                {
                    pendingReturns++;
                    if (posted)
                        delayPhase = DelayPhase.Registered;
                    else if (delayEntryObservation.Condition == DelayCondition.StartupChunksPending)
                    {
                        PostAfterReadFreeReturn(loader, Budget.Begin(StoneWork.Source), after);
                    }
                    else
                        delayPhase = DelayPhase.WaitingForChunkDatabase;
                    return;
                }
                samples = $" entry={delayEntryObservation.Label()} return={atReturn.Label()}";
            }
            throw new StoneCheckFailure($"stone-delay-return-counter {before}->{after}{samples}");
        }
        if (posted)
        {
            delayCounter = after;
            if (FirstRetirementVerified && registered)
                FinishVerifiedWait(credit);
            else
                delayPhase = DelayPhase.Registered;
            return;
        }
        PostAfterReadFreeReturn(loader, Budget.Begin(StoneWork.Source), after);
    }

    private static void PostAfterReadFreeReturn(LoadPersistenceSystemV2 loader, StoneBudget.Credit credit, int after)
    {
        var system = credit.Read(() => loader._PrefabCollectionSystem);
        Probe.Require(system != null && credit.Read(() => system.Pointer) == delayPrefabSystem, "stone-delay-prefab-system");
        var stage = StoneStage.Source;
        string site = "";
        try
        {
            TryPostFromSource(credit, system!, ref stage, ref site);
            Probe.Require(posted, "stone-delay-source-unavailable");
            delayCounter = after;
            delayPhase = DelayPhase.RequestsPosted;
        }
        catch (Exception error) { RefuseStone(stage, error, site); }
    }

    private static void MatchDelayRegistration(StoneBudget.Credit credit, PrefabCollectionSystem system)
    {
        Probe.Require(ordinaryArmed && credit.Read(() => system.Pointer) == delayPrefabSystem,
            "stone-delay-registration-owner");
        var world = credit.Read(() => system.World);
        Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.IsServerWorld())
            && credit.Read(() => world.SequenceNumber) == delayWorld, "stone-delay-registration-world");
        delayIdentityCredit = credit;
    }

    private static int ReadDelayCounter(StoneBudget.Credit identity, LoadPersistenceSystemV2 loader)
    {
        Probe.Require(identity.Read(() => loader.Pointer) == delayLoader, "stone-delay-loader-owner");
        var world = identity.Read(() => loader.World);
        Probe.Require(world != null && identity.Read(() => world.SequenceNumber) == delayWorld, "stone-delay-loader-world");
        return identity.Read(() => loader._WaitSomeFramesBeforeInitOnStartup);
    }

    private static void VerifyFirstRetirement(LoadPersistenceSystemV2 loader)
    {
        Probe.Require(!verifyingDelay && preLoadIndex == null && !delayReadEntry && ordinaryArmed,
            "stone-delay-loader-order");
        verifyingDelay = true;
        try
        {
            int count = ReadDelayCounter(delayIdentityCredit!, loader);
            Probe.Require(count >= 0 && count <= delayCounter, "stone-delay-counter-drift");
            delayCounter = count;
            delayReadbackCredit = Budget.Begin(StoneWork.PreLoadReadback);
            selectedPath = ReadStockSelection(loader, pathCredit!);
            preLoadIndex = Readback(delayReadbackCredit, loader);
        }
        finally { verifyingDelay = false; }
    }
}
