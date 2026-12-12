using System;
using System.Collections.Generic;
using System.IO;
using ProjectM;
using ProjectM.Network;
using ProjectM.Scripting;
using Stunlock.Core;
using Unity.Collections;
using Unity.Entities;
using Model = Emberglass.CustomPrefabs.BuffOwnerSnapshot;

namespace Emberglass.CustomPrefabs;

// Call synchronously on the server main thread with this world's game manager.
internal sealed class PinnedBuffOwnerSource : Model.ISource
{
    readonly EntityManager manager;
    readonly ServerGameManager game;
    internal PinnedBuffOwnerSource(EntityManager manager, ServerGameManager game)
    {
        this.manager = manager;
        this.game = game;
    }
    static Model.Entity Key(Entity e) => new(e.Index, e.Version);
    IEnumerable<Entity> Entities(ComponentType type)
    {
        var query = manager.CreateEntityQuery(new EntityQueryDesc {
            All = new[] { type }, None = new[] { ComponentType.ReadOnly<Prefab>() },
            Options = EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IgnoreComponentEnabledState |
                      EntityQueryOptions.IncludeSpawnTag | EntityQueryOptions.IncludeDestroyTag
        });
        try
        {
            var entities = query.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++) yield return entities[i];
            }
            finally { if (entities.IsCreated) entities.Dispose(); }
        }
        finally { query.Dispose(); }
    }
    Model.Life State(Entity e) => new(manager.HasComponent<Disabled>(e),
        manager.HasComponent<SpawnTag>(e), manager.HasComponent<DestroyTag>(e));
    public IEnumerable<(Model.Buff, Model.Life)> Buffs(int prefab)
    {
        foreach (var e in Entities(ComponentType.ReadOnly<PrefabGUID>()))
        {
            if (manager.GetComponentData<PrefabGUID>(e)._Value != prefab) continue;
            if (!manager.HasComponent<ProjectM.Buff>(e)) throw new InvalidDataException("Matched prefab lacks Buff");
            yield return (new(Key(e), prefab, Key(manager.GetComponentData<ProjectM.Buff>(e).Target)), State(e));
        }
    }
    public IEnumerable<(Model.Slot, Model.Life)> Slots()
    {
        foreach (var e in Entities(ComponentType.ReadOnly<BuffBuffer>()))
        {
            var life = State(e);
            var buffer = manager.GetBuffer<BuffBuffer>(e, true);
            for (int i = 0; i < buffer.Length; i++)
            {
                var row = buffer[i];
                yield return (new(Key(e), row.PrefabGuid._Value, Key(row.Entity), i), life);
            }
        }
    }
    public IEnumerable<(Model.Character, Model.Life)> Characters()
    {
        foreach (var e in Entities(ComponentType.ReadOnly<PlayerCharacter>()))
            yield return (new(Key(e), Key(manager.GetComponentData<PlayerCharacter>(e).UserEntity)), State(e));
    }
    public IEnumerable<(Model.Player, Model.Life)> Players()
    {
        foreach (var e in Entities(ComponentType.ReadOnly<User>()))
        {
            var user = manager.GetComponentData<User>(e);
            yield return (new(Key(e), Key(user.LocalCharacter.GetEntityOnServer()), user.IsConnected), State(e));
        }
    }
    public Model.Entity? Stock(Model.Entity target, int prefab)
    {
        var entity = new Entity { Index = target.Index, Version = target.Version };
        return game.TryGetBuff(entity, new PrefabGUID(prefab).ToIdentifier(), out Entity buff) ? Key(buff) : null;
    }
}
