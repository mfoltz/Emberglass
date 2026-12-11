using System.Collections.Generic;
using System.Linq;

namespace Emberglass.CustomPrefabs;

internal static class BuffOwnerSnapshot
{
    internal readonly record struct Entity(int Index, int Version);
    internal record Buff(Entity Instance, int Prefab, Entity Target);
    internal record Slot(Entity Character, int Prefab, Entity Instance, int Index = -1);
    internal record Player(Entity User, Entity LocalCharacter, bool Connected);
    internal record Character(Entity Entity, Entity User);
    internal record struct Life(bool Disabled, bool Spawn, bool Destroy)
    {
        internal bool Transitional => Spawn || Destroy;
    }
    internal interface ISource
    {
        IEnumerable<(Buff, Life)> Buffs(int prefab);
        IEnumerable<(Slot, Life)> Slots();
        IEnumerable<(Character, Life)> Characters();
        IEnumerable<(Player, Life)> Players();
        Entity? Stock(Entity character, int prefab);
    }
    internal sealed class World
    {
        internal List<Buff> Buffs = new();
        internal List<Slot> Slots = new();
        internal List<Player> Users = new();
        internal List<Character> Characters = new();
        internal Dictionary<(Entity, int), Entity> StockLookup = new();
        internal HashSet<Entity> Transitional = new();
    }
    internal static World Collect(ISource source, int prefab, Entity? priorInstance = null)
    {
        var world = new World();
        void Track(Entity entity, Life life)
        {
            if (life.Transitional) world.Transitional.Add(entity);
        }
        foreach (var (buff, life) in source.Buffs(prefab))
        {
            if (buff.Prefab != prefab) continue;
            world.Buffs.Add(buff);
            Track(buff.Instance, life);
        }
        var instances = world.Buffs.Select(b => b.Instance).ToHashSet();
        if (priorInstance is Entity saved) instances.Add(saved);
        foreach (var (slot, life) in source.Slots())
        {
            if (slot.Prefab != prefab && !instances.Contains(slot.Instance)) continue;
            world.Slots.Add(slot);
            Track(slot.Character, life);
        }
        foreach (var (character, life) in source.Characters())
        {
            world.Characters.Add(character);
            Track(character.Entity, life);
        }
        foreach (var (user, life) in source.Players())
        {
            world.Users.Add(user);
            Track(user.User, life);
        }
        if (world.Buffs.Count == 1 && world.Characters.Any(c => c.Entity == world.Buffs[0].Target))
        {
            var target = world.Buffs[0].Target;
            if (source.Stock(target, prefab) is Entity found) world.StockLookup.Add((target, prefab), found);
        }
        return world;
    }
}
