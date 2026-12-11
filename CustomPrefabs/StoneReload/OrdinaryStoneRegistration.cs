#nullable enable
using ProjectM;
using Emberglass.Network;
using Il2CppInterop.Runtime;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static bool ordinaryArmed;
    private static byte[]? ordinarySigningKey;
    private static StoneBudget.Credit? pathCredit;
    // Reserve seven of the twelve source admissions for last-batch registration.
    private const int MaxOrdinarySourceAttempts = 5;
    private static int ordinarySourceAttempts;
    private static bool scanningOrdinarySource;

    private static void BeforeOrdinaryRegistration(PrefabCollectionSystem __instance, out Original __state)
    {
        __state = default;
        if (posting || scanningOrdinarySource) RefuseStone(StoneStage.Post, new StoneCheckFailure("stone-registration-reentry"));
        if ((loaderOpen && delayCounter == 5 && FirstRetirementVerified) || delayPhase is DelayPhase.OriginalOpen or DelayPhase.RegistrationOpen)
            RefuseStone(StoneStage.Source, new StoneCheckFailure("stone-delay-registration-reentry"));
        if (delayPhase == DelayPhase.RequestsPosted)
        {
            try
            {
                MatchThread();
                Probe.Require(!OwnedPrefabStartup.ExplicitRegistration && posted && !registered, "stone-delay-natural-registration");
                delayPhase = DelayPhase.RegistrationOpen;
                MatchDelayRegistration(Budget.Begin(StoneWork.Source), __instance);
                __state.Entered = true;
            }
            catch (Exception failure) { RefuseStone(StoneStage.Source, failure); }
            return;
        }
        if (OwnedPrefabStartup.ExplicitRegistration || posted) return;
        if (!ordinaryArmed) RefuseStone(StoneStage.Install, new StoneCheckFailure("stone-not-armed"));
        if (delayPhase != DelayPhase.Unused || ordinarySourceAttempts == MaxOrdinarySourceAttempts) return;
        var stage = StoneStage.Source;
        string site = "";
        try
        {
            MatchThread();
            ordinarySourceAttempts++;
            scanningOrdinarySource = true;
            var scan = Budget.Begin(StoneWork.Source);
            nint systemPointer = scan.Read(() => __instance.Pointer);
            Probe.Require(systemPointer != 0, "stone-registration-system");
            TryPostFromSource(scan, __instance, ref stage, ref site);
            if (!posted) return;
            delayWorld = serverWorld;
            delayPrefabSystem = systemPointer;
            delayPhase = DelayPhase.RegistrationOpen;
            __state.Entered = true;
        }
        catch (Exception failure) { RefuseStone(stage, failure, site); }
        finally { scanningOrdinarySource = false; }
    }

    private static void BeforeOrdinaryLoader(LoadPersistenceSystemV2 __instance, out Original __state)
    {
        __state = default;
        if (observed) return;
        try
        {
            MatchThread();
            Probe.Require(ordinaryArmed && !loaderOpen && delayPhase is not (DelayPhase.OriginalOpen or DelayPhase.RegistrationOpen), "stone-loader-reentry");
            if (delayAttempted && registered && posted && delayPhase == DelayPhase.Registered && delayCounter == 5 && !FirstRetirementVerified)
            {
                // Continue counting pending originals against the original wait after stock registration.
                delayPhase = DelayPhase.WaitingForChunkDatabase;
                __state.DelayCredit = EnterDelay(__instance);
                if (preLoadIndex == null)
                {
                    VerifyFirstRetirement(__instance);
                    Probe.Require(delayCounter == 5, "stone-delay-wait-count");
                }
                __state.Delay = true;
                __state.Entered = true;
                return;
            }
            if (!registered && !posted && (delayPhase == DelayPhase.WaitingForChunkDatabase ||
                delayPhase == DelayPhase.Unused))
            {
                __state.DelayCredit = EnterDelay(__instance);
                __state.Delay = true;
                __state.Entered = true;
                return;
            }
            Probe.Require(registered, "stone-registration-incomplete");
            Probe.Require(delayPhase == DelayPhase.Registered
                && activeFileLoader == null && !fileReadConsumed, "stone-delay-loader-order");
            if (!FirstRetirementVerified)
            {
                if (!delayAttempted) BindOrdinaryLoader(__instance);
                VerifyFirstRetirement(__instance);
            }
            activeFileLoader = __instance;
            loaderOpen = true;
            __state.Entered = true;
        }
        catch (Exception failure)
        {
            RefuseStone(StoneStage.LoaderEnter, failure);
        }
    }

    private static Exception? AfterOrdinaryLoader(LoadPersistenceSystemV2 __instance, Original __state, Exception? __exception)
    {
        if (!__state.Entered) return __exception;
        var stage = StoneStage.LoaderReturn;
        try
        {
            MatchThread();
            if (__state.Delay)
            {
                Probe.Require(delayPhase == DelayPhase.OriginalOpen && __state.Normal(__exception), "stone-delay-original");
                CompleteDelay(__instance, __state.DelayCredit!);
                return __exception;
            }
            Probe.Require(__state.Normal(__exception) && loaderOpen, "stone-loader-original");
            Probe.Require(!fileReadConsumed || (fileReadReturned && remapReturned), "stone-file-incomplete-return");
            if (remapReturned)
            {
                Probe.Require(registered, "stone-loader-before-registration");
                stage = StoneStage.Readback;
                var credit = removalMode
                    ? Interlocked.Exchange(ref removalOwnerCredit, null) ?? throw new StoneCheckFailure("stone-removal-stream-credit")
                    : Budget.Begin(StoneWork.Readback);
                var readback = Readback(credit, __instance, captureOwner: removalMode);
                Probe.Require(readback == preLoadIndex, "stone-loader-registration-drift");
                if (removalMode)
                    WaitForStockStartup(credit, savedRemovalOwner ?? throw new StoneCheckFailure("stone-removal-owner-missing"));
                else PublishOrdinaryIndex(credit, __instance, readback);
                observed = true;
                delayReadbackCredit = null;
                delayIdentityCredit = null;
                pathCredit = null;
            }
        }
        catch (Exception failure) { RefuseStone(stage, failure); }
        finally { activeFileLoader = null; loaderOpen = false; }
        return __exception;
    }

    private static void PublishOrdinaryIndex(StoneBudget.Credit credit, LoadPersistenceSystemV2 loader, StoneIndexReadback readback)
    {
        var world = credit.Read(() => loader.World);
        var type = credit.Read(Il2CppType.Of<ServerBootstrapSystem>);
        var system = credit.Read(() => world.GetExistingSystemManaged(type));
        var bootstrap = credit.Read(() => system.TryCast<ServerBootstrapSystem>());
        Probe.Require(bootstrap != null && credit.Read(() => bootstrap!.World.SequenceNumber) == readback.World, "stone-session-world");
        var session = credit.Read(() => bootstrap!.SessionGuid);
        var proof = new LocalIndexProof(StockSession.Copy(session), readback.Guid, readback.Index,
            readback.Count, readback.ReverseGuid, readback.StockMaxAmount);
        byte[] key = Interlocked.Exchange(ref ordinarySigningKey, null) ?? throw new InvalidOperationException("stone-signing-key-missing");
        LocalIndexExchange.Serve(StoneIdentity.Profile, proof, key, error => Plugin.Logger.LogError($"Stone index exchange refused ({error.Message})."));
        Plugin.Logger.LogInfo($"Stone registration verified before file read and at loader return. Local Stone index {proof.Index} is ready for one client.");
    }
}
