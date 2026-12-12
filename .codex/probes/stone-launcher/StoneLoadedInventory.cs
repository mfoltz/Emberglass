#nullable enable

using System.Globalization;
using System.Security.Cryptography;
using Emberglass.API.Server;
using Emberglass.API.Shared;
using Il2CppInterop.Runtime;
using ProjectM;
using ProjectM.Network;
using ProjectM.Scripting;
using Stunlock.Core;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static byte[]? inventoryReadKey;
    private static bool inventoryObserved;

    private static async Task AwaitInventoryReadPermit(StoneIndexReceipt index)
    {
        try
        {
            for (int i = 0; i < 600; i++)
            {
                _ = Budget.Begin(StoneWork.InventoryWait);
                if (File.Exists(Probe.InventoryReadPermitFile))
                {
                    var grant = Probe.Read<SealedInventoryReadPermit>(Probe.InventoryReadPermitFile, 4096);
                    var key = Interlocked.Exchange(ref inventoryReadKey, null);
                    Probe.Require(key != null, "stone-loaded-permit-key-domain");
                    try
                    {
                        Probe.Require(grant.Authentic(key!) && grant.Body.Matches(index, DateTime.UtcNow.Ticks),
                            "stone-loaded-permit-invalid");
                    }
                    finally { CryptographicOperations.ZeroMemory(key!); }
                    var credit = Budget.Begin(StoneWork.InventoryDispatch);
                    var invoker = credit.Read(() => VBehaviour.MainThreadInvoker as MainThreadInvoker);
                    Probe.Require(invoker != null, "stone-loaded-invoker-missing");
                    credit.Charge();
                    invoker!.Run(() => ObserveLoadedStack(grant.Body, index, invoker));
                    return;
                }
                await Task.Delay(500).ConfigureAwait(false);
            }
            RefuseStone(StoneStage.Stack, new StoneCheckFailure("stone-loaded-permit-missing"));
        }
        catch (Exception failure) { RefuseStone(StoneStage.Stack, failure); }
    }

    private static bool FindPlayer(out Players.PlayerInfo player) => LoadedStoneStack.ExpectedPlatform.TryGetPlayerInfo(out player);

    private static void ObserveLoadedStack(InventoryReadPermit grant, StoneIndexReceipt index, MainThreadInvoker invoker)
    {
        try
        {
            MatchThread();
            Probe.Require(!inventoryObserved && observed && grant.Matches(index, DateTime.UtcNow.Ticks), "stone-loaded-owner-scope");
            var credit = Budget.Begin(StoneWork.InventoryOperation);
            Probe.Require(credit.Read(() => invoker.IsMainThread)
                && ReferenceEquals(credit.Read(() => VBehaviour.MainThreadInvoker), invoker), "stone-loaded-thread");
            inventoryObserved = true;
            var world = credit.Read(() => VWorld.Server);
            Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.IsServerWorld())
                && credit.Read(() => world.SequenceNumber) == index.World, "stone-loaded-world");
            var manager = credit.Read(() => world!.EntityManager);
            Players.PlayerInfo player = default;
            Probe.Require(credit.Read(() => FindPlayer(out player)), "stone-loaded-player-missing");
            var userEntity = player.UserEntity;
            var character = player.CharacterEntity;
            var userType = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<User>()));
            var playerType = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<PlayerCharacter>()));
            Probe.Require(Live(userEntity) && Live(character) && credit.Read(() => manager.Exists(userEntity))
                && credit.Read(() => manager.Exists(character)) && credit.Read(() => manager.HasComponent(userEntity,userType))
                && credit.Read(() => manager.HasComponent(character,playerType)), "stone-loaded-player-entities");
            credit.Charge(); manager.CompleteDependencyBeforeRO<User>();
            credit.Charge(); manager.CompleteDependencyBeforeRO<PlayerCharacter>();
            var user = credit.Read(() => manager.GetComponentData<User>(userEntity));
            Probe.Require(credit.Read(() => user.IsConnected) && credit.Read(() => user.PlatformId) == LoadedStoneStack.ExpectedPlatform
                && credit.Read(() => user.LocalCharacter.GetEntityOnServer()) == character
                && credit.Read(() => manager.GetComponentData<PlayerCharacter>(character).UserEntity) == userEntity, "stone-loaded-owner-link");
            var mapperType = credit.Read(Il2CppType.Of<ServerScriptMapper>);
            var mapperBase = credit.Read(() => world!.GetExistingSystemManaged(mapperType));
            var mapper = credit.Read(() => mapperBase.TryCast<ServerScriptMapper>());
            Probe.Require(mapper != null && credit.Read(() => mapper!.World.SequenceNumber) == index.World, "stone-loaded-mapper-world");
            var game = credit.Read(() => mapper!.GetServerGameManager());
            var activeMap = credit.Read(() => game.ItemLookupMap);
            ItemData activeRow = default;
            Probe.Require(credit.Read(() => activeMap.IsCreated) && credit.Read(() => activeMap.Capacity) is > 0 and <= 65536
                && credit.Read(() => StoneItemAbi.TryLookup(activeMap, Key, out activeRow))
                && activeRow.ItemTypeGUID == Key && activeRow.MaxAmount == index.ItemMaxAmount
                && SameItem(activeRow, expectedStock), "stone-loaded-active-item-map");
            Entity inventory = default;
            Probe.Require(credit.Read(() => InventoryUtilities.TryGetInventoryEntity(game, character, out inventory, 0))
                && Live(inventory) && credit.Read(() => manager.Exists(inventory)), "stone-loaded-inventory");
            int slot = ReadLoadedInventory(credit, manager, inventory);
            Probe.Require(grant.Matches(index, DateTime.UtcNow.Ticks), "stone-loaded-read-deadline");
            _ = Budget.Begin(StoneWork.Record);
            Probe.Write(Probe.LoadedStackFile, new LoadedStoneStack(grant, LoadedStoneStack.ExpectedPlatform.ToString(CultureInfo.InvariantCulture),
                userEntity.Index, userEntity.Version, character.Index, character.Version, inventory.Index, inventory.Version, slot, Key._Value, 1));
        }
        catch (Exception failure) { RefuseStone(StoneStage.Stack, failure); }
    }

    private static unsafe int ReadLoadedInventory(StoneBudget.Credit credit, EntityManager manager, Entity inventory)
    {
        Probe.Require(sizeof(InventoryBuffer) == 24, "stone-loaded-inventory-layout");
        credit.Charge(); manager.CompleteDependencyBeforeRO<InventoryBuffer>();
        Probe.Require(credit.Read(() => manager.HasBuffer<InventoryBuffer>(inventory)), "stone-loaded-inventory-buffer-missing");
        DynamicBuffer<InventoryBuffer> rows = default;
        try
        {
            rows = credit.Read(() => manager.GetBuffer<InventoryBuffer>(inventory, true));
            int length = credit.Read(() => rows.Length);
            Probe.Require(length is > 0 and <= LoadedStoneStack.InventoryLimit && credit.Read(() => rows.Capacity) <= LoadedStoneStack.InventoryLimit,
                "stone-loaded-inventory-bound");
            int slot = -1;
            for (int i = 0; i < length; i++)
            {
                int rowIndex = i;
                var row = credit.Read(() => rows[rowIndex]);
                if (row.ItemType != Key) continue;
                Probe.Require(slot == -1 && row.Amount == 1 && !row.ItemEntity._WaitingForSync
                    && row.ItemEntity._Entity == Entity.Null, "stone-loaded-row-count-or-shape");
                slot = i;
            }
            Probe.Require(slot >= 0, "stone-loaded-row-missing");
            return slot;
        }
        finally { rows = default; }
    }
}
