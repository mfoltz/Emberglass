#nullable enable
using ProjectM;
using ProjectM.Network;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private sealed record SavedStoneOwner(StoneIndexReadback Index, Entity User, Entity Character);

    // The stock query includes disabled users and requires the temporary LoadedTag.
    // Keep only the versioned identities and the current load readback beyond the callback.
    private static SavedStoneOwner CaptureSavedOwner(StoneBudget.Credit credit, World world, EntityManager manager,
        StoneIndexReadback index)
    {
        credit.Charge(); manager.CompleteDependencyBeforeRO<User>();
        credit.Charge(); manager.CompleteDependencyBeforeRO<PlayerCharacter>();
        var system = credit.Read(() => world.GetExistingSystemManaged<ClearUsersOnLoadSystem>());
        Probe.Require(system != null && credit.Read(() => system!.World.SequenceNumber) == index.World,
            "stone-saved-user-system");
        var query = credit.Read(() => system!._UserQuery);
        Probe.Require(credit.Read(() => manager.IsQueryValid(query)) && !credit.Read(() => query.HasFilter())
            && credit.Read(() => query.CalculateEntityCount()) == 1, "stone-saved-user-query");
        Entity userEntity = default;
        Probe.Require(credit.Read(() => query.TryGetSingletonEntity<User>(out userEntity)) && Live(userEntity)
            && credit.Read(() => manager.Exists(userEntity)) && !credit.Read(() => manager.HasComponent<Prefab>(userEntity)),
            "stone-saved-user-entity");
        var user = credit.Read(() => manager.GetComponentData<User>(userEntity));
        // The serialized connection flag can still be set at loader return.
        // Recheck offline status on the main thread before stock removal.
        Probe.Require(credit.Read(() => user.PlatformId) == RemovalPlatform,
            "stone-saved-user-platform");
        var character = credit.Read(() => user.LocalCharacter.GetEntityOnServer());
        Probe.Require(Live(character) && credit.Read(() => manager.Exists(character))
            && !credit.Read(() => manager.HasComponent<Prefab>(character))
            && credit.Read(() => manager.GetComponentData<PlayerCharacter>(character).UserEntity) == userEntity,
            "stone-saved-character-link");
        return new SavedStoneOwner(index, userEntity, character);
    }
}
