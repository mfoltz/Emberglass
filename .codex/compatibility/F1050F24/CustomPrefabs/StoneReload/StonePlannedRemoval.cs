#nullable enable
using System.Globalization;
using System.Security.Cryptography;
using Emberglass.API.Shared;
using System.Diagnostics;
using Il2CppInterop.Runtime;
using ProjectM;
using ProjectM.Network;
using ProjectM.Scripting;
using Stunlock.Core;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static void RemoveSavedStack(SavedStoneOwner owner, MainThreadInvoker invoker, Stopwatch elapsed)
    {
        try
        {
            MatchThread();
            var index = owner.Index;
            Probe.Require(removalMode && observed && ReferenceEquals(owner, savedRemovalOwner) && WithinRemovalWindow(elapsed) && Interlocked.Exchange(ref removalStarted, 1) == 0, "stone-removal-owner-scope");
            var credit = Budget.Begin(StoneWork.InventoryOperation);
            Probe.Require(credit.Read(() => invoker.IsMainThread)
                && ReferenceEquals(credit.Read(() => VBehaviour.MainThreadInvoker), invoker), "stone-removal-thread");
            var world = credit.Read(() => VWorld.Server);
            Probe.Require(world != null && credit.Read(() => world.IsCreated) && credit.Read(() => world.IsServerWorld())
                && credit.Read(() => world.SequenceNumber) == index.World, "stone-removal-world");
            var manager = credit.Read(() => world!.EntityManager);
            var userEntity = owner.User;
            var character = owner.Character;
            var userType = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<User>()));
            var playerType = credit.Read(() => ComponentType.ReadOnly(Il2CppType.Of<PlayerCharacter>()));
            Probe.Require(Live(userEntity) && Live(character) && credit.Read(() => manager.Exists(userEntity))
                && credit.Read(() => manager.Exists(character)) && credit.Read(() => manager.HasComponent(userEntity,userType))
                && credit.Read(() => manager.HasComponent(character,playerType)), "stone-removal-player-entities");
            credit.Charge(); manager.CompleteDependencyBeforeRO<User>();
            credit.Charge(); manager.CompleteDependencyBeforeRO<PlayerCharacter>();
            var user = credit.Read(() => manager.GetComponentData<User>(userEntity));
            Probe.Require(!credit.Read(() => user.IsConnected), "stone-removal-owner-connected");
            Probe.Require(credit.Read(() => user.PlatformId) == RemovalPlatform
                && credit.Read(() => user.LocalCharacter.GetEntityOnServer()) == character
                && credit.Read(() => manager.GetComponentData<PlayerCharacter>(character).UserEntity) == userEntity, "stone-removal-owner-link");
            var mapperType = credit.Read(Il2CppType.Of<ServerScriptMapper>);
            var mapperBase = credit.Read(() => world!.GetExistingSystemManaged(mapperType));
            var mapper = credit.Read(() => mapperBase.TryCast<ServerScriptMapper>());
            Probe.Require(mapper != null && credit.Read(() => mapper!.World.SequenceNumber) == index.World, "stone-removal-mapper-world");
            var game = credit.Read(() => mapper!.GetServerGameManager());
            var activeMap = credit.Read(() => game.ItemLookupMap);
            ItemData activeRow = default;
            Probe.Require(credit.Read(() => activeMap.IsCreated) && credit.Read(() => activeMap.Capacity) is > 0 and <= 65536
                && credit.Read(() => StoneItemAbi.TryLookup(activeMap, Key, out activeRow))
                && activeRow.ItemTypeGUID == Key && activeRow.MaxAmount == index.ItemMaxAmount
                && SameItem(activeRow, expectedStock), "stone-removal-active-item-map");
            Entity inventory = default;
            Probe.Require(credit.Read(() => InventoryUtilities.TryGetInventoryEntity(game, character, out inventory, 0))
                && Live(inventory) && credit.Read(() => manager.Exists(inventory)), "stone-removal-inventory");
            ulong slots = ScanInventory(credit, manager, inventory, out int quantity, 0);
            Probe.Require(WithinRemovalWindow(elapsed), "stone-removal-deadline");
            Probe.Require(credit.Read(() => game.TryRemoveInventoryItem(inventory, Key, quantity)),
                "stone-removal-stock-return");
            var observation = Budget.Begin(StoneWork.ObserveRemoval);
            Probe.Require(observation.Read(() => manager.Exists(inventory))
                && observation.Read(() => manager.GetComponentData<PlayerCharacter>(character).UserEntity) == userEntity
                && observation.Read(() => InventoryUtilities.TryGetInventoryEntity(game, character, out Entity current, 0) && current == inventory),
                "stone-removal-inventory-drift");
            _ = ScanInventory(observation, manager, inventory, out _, slots);
            Probe.Require(WithinRemovalWindow(elapsed), "stone-removal-observation-deadline");
            _ = Budget.Begin(StoneWork.Record);
            Plugin.Logger.LogInfo($"Stone planned removal confirmed. Owner {RemovalPlatform}, slot mask {slots:X}, one stock request, zero units remaining.");
        }
        catch (Exception failure) { RefuseStone(StoneStage.Stack, failure); }
    }

    private static unsafe ulong ScanInventory(StoneBudget.Credit credit, EntityManager manager, Entity inventory, out int quantity, ulong clearedSlots)
    {
        Probe.Require(sizeof(InventoryBuffer) == 24, "stone-removal-inventory-layout");
        credit.Charge(); manager.CompleteDependencyBeforeRO<InventoryBuffer>();
        Probe.Require(credit.Read(() => manager.HasBuffer<InventoryBuffer>(inventory)), "stone-removal-inventory-buffer-missing");
        DynamicBuffer<InventoryBuffer> rows = default;
        try
        {
            rows = credit.Read(() => manager.GetBuffer<InventoryBuffer>(inventory, true));
            int length = credit.Read(() => rows.Length);
            StoneRemovalBounds.RequireLength(length);
            Probe.Require(credit.Read(() => rows.Capacity) <= 64,
                "stone-removal-inventory-bound");
            Probe.Require((clearedSlots >> length) == 0, "stone-removal-slot-drift");
            ulong slots = 0;
            quantity = 0;
            for (int i = 0; i < length; i++)
            {
                int rowIndex = i;
                var row = credit.Read(() => rows[rowIndex]);
                ulong bit = 1UL << i;
                if ((clearedSlots & bit) != 0)
                    Probe.Require(row.ItemType._Value == 0 && row.Amount == 0 && row.ItemEntity._Entity == Entity.Null
                        && !row.ItemEntity._WaitingForSync, "stone-removal-slot-still-occupied");
                if (row.ItemType != Key) continue;
                Probe.Require(clearedSlots == 0 && (row.Amount == 1 || row.Amount == 2) && quantity + row.Amount <= 2 && !row.ItemEntity._WaitingForSync
                    && row.ItemEntity._Entity == Entity.Null, "stone-removal-row-count-or-shape");
                slots |= bit;
                quantity += row.Amount;
            }
            Probe.Require(clearedSlots != 0 || slots != 0, "stone-removal-row-missing");
            return slots;
        }
        finally { rows = default; }
    }
}
