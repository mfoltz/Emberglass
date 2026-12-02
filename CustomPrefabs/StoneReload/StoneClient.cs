#nullable enable

using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Emberglass.Network;
using Il2CppInterop.Runtime;
using ProjectM;
using ProjectM.Network;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneClient
{
    private static readonly ClientStoneBudget Budget=new();
    private static ClientActivation? activation;
    private static LocalIndexProof? ordinaryProof;
    private static ClientBootstrapSystem? bootstrap;
    private static long ordinaryDeadline;
    private static bool InTime => ordinaryProof != null ? Environment.TickCount64 < ordinaryDeadline
        : activation != null && DateTime.UtcNow.Ticks < activation.DeadlineTicks;
    private static int ExpectedMaxAmount => ordinaryProof?.MaxAmount ?? activation!.Server.StockMaxAmount;
    private static string? activationHash;
    private static int thread;
    private static Entity root, prefabRequest, itemRequest;
    private static nint itemMapSystem;
    private static ulong worldSequence;
    private static bool posting, posted, registered, receiveEntered, received;
    private static PrefabGUID Key => new() { _Value=StoneIdentity.Ids.GeneratedPrefabGuid };

    private struct Call
    {
        internal bool Witness, Returned, Ran;
        internal int Index, Reverse;
        internal bool Normal(Exception? fault) => Witness && Returned && Ran && fault==null;
    }

    internal static void Activate()
    {
        string? path=Environment.GetEnvironmentVariable(Probe.ClientActivationVariable);
        if(path==null)return;
        try
        {
            var host=Budget.Begin(ClientWork.Host);
            Probe.Require(path==Probe.ClientActivationFile && Environment.ProcessPath==Probe.ClientImage,"client-activation-path");
            string? nonce=Environment.GetEnvironmentVariable(Probe.NonceVariable);
            string? keyText=Environment.GetEnvironmentVariable(Probe.ClientKeyVariable);
            Probe.Require(Probe.IsNonce(nonce) && Probe.IsNonce(keyText),"client-activation-key");
            byte[] key=Convert.FromHexString(keyText!);
            Environment.SetEnvironmentVariable(Probe.ClientKeyVariable,null);
            SealedActivation envelope;
            string digest;
            try
            {
                envelope=Probe.Read<SealedActivation>(path,4096,out digest);
                Probe.Require(envelope.Authentic(key),"client-activation-mac");
            }
            finally { CryptographicOperations.ZeroMemory(key); }
            using var self=host.Read(Process.GetCurrentProcess);
            var stamp=new OwnerStamp(nonce!,checked((uint)self.Id),host.Read(()=>self.StartTime.ToFileTimeUtc()),Environment.ProcessPath!);
            Probe.Require(envelope.Body.Valid(stamp,DateTime.UtcNow.Ticks)
                && Probe.Read<StoneIndexReceipt>(Probe.IndexFile,4096,out string proofHash)==envelope.Body.Server
                && proofHash==envelope.Body.ServerEvidenceHash,"client-activation-bind");
            activation = envelope.Body;
            activationHash=digest;
            InstallHooks();
            _ = Budget.Begin(ClientWork.Record);
            Probe.Write(Probe.ClientInstalledFile, new ClientInstalled(envelope.Body.Client, digest));
        }
        catch(Exception failure) when (activation != null) { Refuse(StoneStage.Install,failure); }
    }

    internal static void ArmOrdinary()
    {
        var host = Budget.Begin(ClientWork.Host);
        string image = Environment.ProcessPath!;
        string native = Path.Combine(Path.GetDirectoryName(image)!, "GameAssembly.dll");
        Probe.Require(Environment.Is64BitProcess
            && host.Read(() => StoneServer.MatchesPinnedImage(image, 140616, "3DE8B0D2DF0AEE1669B04CB149F7183CBCEA25266208D3DBDBC06B613A300E53"))
            && host.Read(() => StoneServer.MatchesPinnedImage(native, 247473480, "A23F36D5B5B0E393FB77DC0680A9600016173FEA6C0590BF2634F732862B0A56")), "stone-client-build");
        ordinaryDeadline = Environment.TickCount64 + 300000;
        var pin = host.Read(() => HandshakeSignatureConfig.ReadLocalIndexKey(false));
        var proof = LocalIndexExchange.Request(StoneIdentity.Profile, pin);
        Probe.Require(proof.GuidValue == Key._Value, "stone-local-index-profile");
        ordinaryProof = proof;
        InstallHooks();
    }

    private static void InstallHooks()
    {
        thread=Environment.CurrentManagedThreadId;
        var install=Budget.Begin(ClientWork.Install);
        var harmony=new Harmony("io.zfolmt.emberglass.stone-ordinary-reload-client");
        Install(harmony,install,typeof(PrefabCollectionSystem),100672259,nameof(BeforeRegistration),nameof(AfterRegistration));
        Install(harmony,install,typeof(ReceivePacketSystem),100665014,nameof(BeforeReceive),nameof(AfterReceive));
        Install(harmony,install,typeof(ManagedDataSystem_Base),100664023,nameof(BeforePresentation),nameof(AfterPresentation));
    }

    private static void Install(Harmony harmony, StoneBudget.Credit credit, Type type, int token, string prefix, string finalizer)
    {
        var target=credit.Read(()=>type.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|
            BindingFlags.DeclaredOnly).Single(method=>method.MetadataToken==token));
        Probe.Require(target.ReturnType==typeof(void) && target.GetParameters().Length==0
            && credit.Read(()=>Harmony.GetPatchInfo(target))?.Owners.Count is null or 0,"client-hook-pin");
        HarmonyMethod Callback(string name,int priority) =>
            new(typeof(StoneClient).GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic)!){priority=priority};
        credit.Charge();
        harmony.Patch(target,Callback(prefix,Priority.First),Callback(nameof(Returned),Priority.Last),
            finalizer:Callback(finalizer,Priority.Last));
        var info=credit.Read(()=>Harmony.GetPatchInfo(target));
        Probe.Require(info?.Owners.SequenceEqual(new[]{harmony.Id})==true
            && info.Prefixes.Count==1 && info.Postfixes.Count==1 && info.Finalizers.Count==1 && info.Transpilers.Count==0,"client-hook-chain");
    }

    private static void Returned(bool __runOriginal,ref Call __state)
    {
        if(__state.Witness){__state.Returned=true;__state.Ran=__runOriginal;}
    }

    private static unsafe void BeforeRegistration(PrefabCollectionSystem __instance,out Call __state)
    {
        __state=default;
        if(posting)Refuse(StoneStage.Post,new StoneCheckFailure("client-registration-reentry"));
        if(OwnedPrefabStartup.ExplicitRegistration || posted || (activation==null && ordinaryProof==null))return;
        var stage=StoneStage.Source;
        try
        {
            MatchThread();
            var credit=Budget.Begin(ClientWork.Source);
            var world=credit.Read(()=>__instance.World);
            if(world==null || !credit.Read(()=>world.IsCreated) || !credit.Read(()=>world.IsClientWorld()))return;
            var manager=credit.Read(()=>world.EntityManager);
            var prefabs=credit.Read(()=>__instance._PrefabGuidToEntityMap);
            if(!credit.Read(()=>prefabs.IsCreated))return;
            Probe.Require(credit.Read(()=>prefabs.Capacity) is >0 and <=65536,"client-prefab-map-bound");
            var sourceKey=new PrefabGUID{_Value=StoneIdentity.SourceGuid};
            Entity source=default;
            if(!credit.Read(()=>prefabs.TryGetValue(sourceKey,out source)))return;
            var assetMap=credit.Read(()=>__instance._PrefabDataLookup);
            if(!credit.Read(()=>assetMap.IsCreated))return;
            Probe.Require(credit.Read(()=>assetMap.Capacity) is >0 and <=65536,"client-prefab-asset-bound");
            if(!credit.Read(()=>assetMap.TryGetValue(sourceKey,out _)))return;
            Probe.Require(!credit.Read(()=>assetMap.TryGetValue(Key,out _))
                && !credit.Read(()=>prefabs.TryGetValue(Key,out _)),"client-prefab-collision");
            Probe.Require(Live(source),"client-stone-source-identity");
            StoneItemAbi.RequireLayout();
            var itemType=credit.Read(()=>Il2CppType.Of<ItemData>());
            var index=credit.Read(()=>TypeManager.GetTypeIndex(itemType));
            Probe.Require(StoneTypeInfo.ReadSize(credit,index,"client-native-item-size")==StoneItemAbi.NativeBytes,"client-native-item-size");
            var descriptor=credit.Read(()=>ComponentType.ReadOnly(index));
            Probe.Require(credit.Read(()=>manager.HasComponent(source,descriptor)),"client-source-item-missing");
            var raw=(ItemData*)credit.Read(()=>(nint)manager.GetComponentDataRawRO(source,index));
            Probe.Require(raw!=null,"client-source-item-null");
            credit.Charge();
            var item=*raw;
            Probe.Require(item.Entity.Index==0 && item.Entity.Version==0 && item.ItemTypeGUID._Value==sourceKey._Value
                && item.MaxAmount==ExpectedMaxAmount,
                "client-source-item-values");
            worldSequence=credit.Read(()=>world.SequenceNumber);
            stage=StoneStage.Post;
            posting=true;
            try
            {
                var write = Budget.Begin(ClientWork.Post);
                if (ordinaryProof != null)
                {
                    var type = write.Read(Il2CppType.Of<ClientBootstrapSystem>);
                    var system = write.Read(() => world.GetExistingSystemManaged(type));
                    bootstrap = write.Read(() => system.TryCast<ClientBootstrapSystem>());
                    Probe.Require(bootstrap != null && write.Read(() => bootstrap!.World.SequenceNumber) == worldSequence, "stone-client-session-world");
                }
                Post(manager,source,index,item,write);
            }
            finally { posting=false; }
            posted=true;
            __state.Witness=true;
        }
        catch(Exception failure){Refuse(stage,failure);}
    }

    private static unsafe void Post(EntityManager manager,Entity source,TypeIndex index,ItemData item,StoneBudget.Credit credit)
    {
        var prefabType=credit.Read(()=>Il2CppType.Of<Prefab>());
        var linkedType=credit.Read(()=>Il2CppType.Of<LinkedEntityGroup>());
        var requestType=credit.Read(()=>Il2CppType.Of<RegisterPrefab>());
        var requestEventType=credit.Read(()=>Il2CppType.Of<RegisterPrefabEvent>());
        var prefab=credit.Read(()=>ComponentType.ReadOnly(prefabType));
        var links=credit.Read(()=>ComponentType.ReadOnly(linkedType));
        var register=credit.Read(()=>ComponentType.ReadWrite(requestType));
        var eventType=credit.Read(()=>ComponentType.ReadWrite(requestEventType));
        var itemType=credit.Read(()=>ComponentType.ReadWrite(index));
        Probe.Require(credit.Read(()=>manager.HasComponent(source,prefab))
            && !credit.Read(()=>manager.HasComponent(source,links))
            && !credit.Read(()=>manager.HasComponent(source,register))
            && !credit.Read(()=>manager.HasComponent(source,eventType)),"client-source-root-shape");
        root=credit.Read(()=>manager.Instantiate(source));
        Probe.Require(Live(root) && !Same(root,source) && credit.Read(()=>manager.Exists(root))
            && credit.Read(()=>manager.AddComponent(root,prefab)),"client-clone-prefab");
        credit.Charge();
        manager.SetComponentData(root,Key);
        item.ItemTypeGUID=Key;
        StoneItemAbi.Encode(in item,out var row);
        credit.Charge();
        manager.SetComponentDataRaw(root,index,&row,StoneItemAbi.NativeBytes);
        prefabRequest=credit.Read(()=>manager.CreateEntity(register,eventType,prefab));
        itemRequest=credit.Read(()=>manager.CreateEntity(itemType,eventType,prefab));
        Probe.Require(Live(prefabRequest) && Live(itemRequest) && !Same(prefabRequest,itemRequest)
            && !Same(prefabRequest,root) && !Same(itemRequest,root),"client-request-identities");
        var asset=credit.Read(StoneIdentity.Ids.ToAssetGuid);
        var name=credit.Read(()=>new FixedString128Bytes(StoneIdentity.AssetName));
        var caller=credit.Read(()=>new FixedString512Bytes("Emberglass Stone readiness"));
        credit.Charge();
        manager.SetComponentData(prefabRequest,new RegisterPrefab{AssetGuid=asset,Name=name,PrefabEntity=root,Caller=caller});
        credit.Charge();
        manager.SetComponentData(prefabRequest,new RegisterPrefabEvent{PrefabGUID=Key});
        // Stock GameDataSystem consumes this separate, unadjusted ItemData request.
        credit.Charge();
        manager.SetComponentDataRaw(itemRequest,index,&row,StoneItemAbi.NativeBytes);
        credit.Charge();
        manager.SetComponentData(itemRequest,new RegisterPrefabEvent{PrefabGUID=Key});
    }

    private static Exception? AfterRegistration(Call __state,Exception? __exception)
    {
        if(!__state.Witness)return __exception;
        try { MatchThread();Probe.Require(__state.Normal(__exception) && posted && !registered,"client-registration-original");registered=true; }
        catch(Exception failure){Refuse(StoneStage.RegistrationReturn,failure);}
        return __exception;
    }

    private static unsafe bool BeforeReceive(ReceivePacketSystem __instance,out Call __state)
    {
        __state=default;
        if(received)return true;
        try
        {
            MatchThread();
            Probe.Require(!receiveEntered && registered && InTime,
                "client-receive-before-registration");
            receiveEntered=true;
            var credit=Budget.Begin(ClientWork.Receive);
            var world=credit.Read(()=>__instance.World);
            Probe.Require(world!=null && credit.Read(()=>world.IsCreated) && credit.Read(()=>world.IsClientWorld())
                && credit.Read(()=>world.SequenceNumber)==worldSequence,"client-receive-world");
            var manager=credit.Read(()=>world!.EntityManager);
            Probe.Require(!credit.Read(()=>manager.Exists(prefabRequest)) && !credit.Read(()=>manager.Exists(itemRequest))
                && credit.Read(()=>manager.Exists(root)),"client-request-retirement");
            var pcType=credit.Read(()=>Il2CppType.Of<PrefabCollectionSystem>());
            var collection=credit.Read(()=>world!.GetExistingSystemManaged(pcType));
            var pc=credit.Read(()=>collection.TryCast<PrefabCollectionSystem>());
            Probe.Require(pc!=null && credit.Read(()=>pc.World.SequenceNumber)==worldSequence,"client-prefab-owner");
            var prefabs=credit.Read(()=>pc!._PrefabGuidToEntityMap);
            Entity mapped=default;
            Probe.Require(credit.Read(()=>prefabs.IsCreated) && credit.Read(()=>prefabs.Capacity) is >0 and <=65536
                && credit.Read(()=>prefabs.TryGetValue(Key,out mapped)) && Same(mapped,root),"client-generated-prefab-row");
            var type=credit.Read(()=>Il2CppType.Of<BuildItemKeyLookupSystem>());
            var unmanaged=credit.Read(()=>world!.Unmanaged);
            var handle=credit.Read(()=>unmanaged.GetExistingUnmanagedSystem(type));
            Probe.Require(credit.Read(()=>!handle.Equals(default(SystemHandle))) && Live(handle.m_Entity)
                && credit.Read(()=>manager.Exists(handle.m_Entity)),"client-item-key-owner");
            var lookupType=credit.Read(()=>Il2CppType.Of<ItemKeyLookup>());
            var keyIndex=credit.Read(()=>TypeManager.GetTypeIndex(lookupType));
            var keyComponent=credit.Read(()=>ComponentType.ReadOnly(keyIndex));
            Probe.Require(credit.Read(()=>manager.HasComponent(handle.m_Entity,keyComponent))
                && StoneTypeInfo.ReadSize(credit,keyIndex,"client-item-key-layout")==16 && sizeof(ItemKeyLookup)==16,"client-item-key-layout");
            var raw=(ItemKeyLookup*)credit.Read(()=>(nint)manager.GetComponentDataRawRO(handle.m_Entity,keyIndex));
            Probe.Require(raw!=null,"client-item-key-null");
            credit.Charge();
            var key=*raw;
            Probe.Require(credit.Read(()=>key.Items.IsCreated) && credit.Read(()=>key.ItemToIndex.IsCreated)
                && credit.Read(()=>key.ItemToIndex.Capacity) is >0 and <=65536,"client-item-key-bound");
            int found=-1,count=credit.Read(()=>key.Items.Length);
            Probe.Require(count is >0 and <=65536 && credit.Read(()=>key.ItemToIndex.TryGetValue(Key,out found))
                && found>=0 && found<count,"client-item-key-missing");
            int reverse=credit.Read(()=>key.Items[found]._Value);
            if (ordinaryProof is { } proof)
            {
                Probe.Require(bootstrap != null && credit.Read(() => bootstrap!.World.SequenceNumber) == worldSequence,
                    "client-session-world");
                var session = credit.Read(() => bootstrap!.SessionGuid);
                Probe.Require(proof.Matches(StockSession.Copy(session), found, reverse),
                    "client-stock-session-or-index-mismatch");
            }
            else Probe.Require(activation!.MatchesIndex(found,reverse),"client-item-key-mismatch");
            VerifyStockItemMap(world!,credit);
            __state=new Call{Witness=true,Index=found,Reverse=reverse};
            return true;
        }
        catch(Exception failure){Refuse(StoneStage.Receive,failure);return false;}
    }

    private static Exception? AfterReceive(ReceivePacketSystem __instance, Call __state,Exception? __exception)
    {
        if(!__state.Witness)return __exception;
        try
        {
            MatchThread();
            var credit=Budget.Begin(ClientWork.Return);
            var world=credit.Read(()=>__instance.World);
            Probe.Require(__state.Normal(__exception) && !received && world!=null
                && credit.Read(()=>world.IsCreated) && credit.Read(()=>world.SequenceNumber)==worldSequence,"client-receive-return");
            _=Budget.Begin(ClientWork.Record);
            ClientReady? ready = null;
            if (activation != null)
            {
                ready = new ClientReady(activationHash!,activation.Client,worldSequence,Key._Value,
                    __state.Index,__state.Reverse,true,true,true);
                Probe.Write(Probe.ClientReadyFile, ready);
            }
            else Plugin.Logger.LogInfo($"Stone index {__state.Index} and stock session matched before first Receive. Stock Receive returned.");
            received=true;
            PostPresentation(world!, ready);
        }
        catch(Exception failure){Refuse(received ? StoneStage.PresentationPost : StoneStage.ReceiveReturn,failure);}
        return __exception;
    }

    private static void VerifyStockItemMap(World world, StoneBudget.Credit credit)
    {
        var data = TooltipData(world, credit);
        var map = credit.Read(() => data.ItemHashLookupMap);
        try
        {
            Probe.Require(credit.Read(() => map.IsCreated) && credit.Read(() => map.Capacity) is > 0 and <= 65536,
                "client-item-map-bound");
            var stockKey = new PrefabGUID { _Value = StoneIdentity.SourceGuid };
            ItemData stock = default, generated = default;
            Probe.Require(credit.Read(() => StoneItemAbi.TryLookup(map, stockKey, out stock))
                && stock.ItemTypeGUID._Value == stockKey._Value, "client-stock-item-map-row");
            Probe.Require(credit.Read(() => StoneItemAbi.TryLookup(map, Key, out generated))
                && generated.ItemTypeGUID._Value == Key._Value, "client-generated-item-map-row");
            Probe.Require(stock.MaxAmount == ExpectedMaxAmount
                && SameItem(generated, stock), "client-generated-item-map-values");
            itemMapSystem = credit.Read(() => data.Pointer);
            Probe.Require(itemMapSystem != 0, "client-item-map-owner");
        }
        finally { map = default; }
    }

    private static bool SameItem(ItemData a, ItemData b) => a.SilverValue.Equals(b.SilverValue)
        && Same(a.Entity, b.Entity) && a.DropItemPrefab._Value == b.DropItemPrefab._Value
        && a.DropItemArc._Value == b.DropItemArc._Value && a.MaxAmount == b.MaxAmount
        && a.ItemType == b.ItemType && a.ItemCategory == b.ItemCategory
        && a.RemoveOnConsume == b.RemoveOnConsume && a.SortOrder == b.SortOrder;

    private static bool Live(Entity entity)=>entity.Index>0 && entity.Version>0;
    private static bool Same(Entity first,Entity second)=>first.Index==second.Index && first.Version==second.Version;
    private static void MatchThread()=>Probe.Require(thread==Environment.CurrentManagedThreadId,"client-owner-thread");

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void Refuse(StoneStage stage,Exception failure)
    {
        try
        {
            if(Budget.Refusal())
            {
                if (activation is { } evidence) Probe.Write(Probe.ClientFaultFile,StoneRefusalReceipt.Capture(evidence.Client,stage,failure));
                else Plugin.Logger.LogFatal($"Protected Stone client refused at {stage} ({failure.Message}). Restore the compatible server and client configuration before reconnecting.");
            }
        }
        catch(Exception){ }
        Probe.Refuse();
    }
}
