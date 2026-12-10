using static Emberglass.CustomPrefabs.BuffOwnerSnapshot;

namespace Emberglass.CustomPrefabs;

internal sealed record RetainedBuffOwner(Entity User, Entity Character, Entity Instance)
{
    internal static RetainedBuffOwner Request(CustomPrefabManifestEntry declaration, World world, BuffRemovalGate gate,
        Func<RetainedBuffOwner, int, bool> request)
    {
        var owner = Resolve(declaration, world, gate);
        gate.Observe(true, 1, true, true, true, () => request(owner, declaration.GeneratedPrefabGuid));
        return owner;
    }

    static RetainedBuffOwner Resolve(CustomPrefabManifestEntry declaration, World world, BuffRemovalGate gate)
    {
        T Unique<T>(IEnumerable<T> matches, string relationship)
        {
            using var iterator = matches.GetEnumerator();
            if (!iterator.MoveNext()) throw gate.Refuse("Missing " + relationship);
            var first = iterator.Current;
            if (iterator.MoveNext()) throw gate.Refuse("Ambiguous " + relationship);
            return first;
        }
        var id = declaration.GeneratedPrefabGuid;
        var buff = Unique(world.Buffs.Where(b => b.Prefab == id), "saved buff");
        var slot = Unique(world.Slots.Where(s => s.Prefab == id || s.Instance == buff.Instance), "buff slot");
        var character = Unique(world.Characters.Where(c => c.Entity == buff.Target), "target character");
        var user = Unique(world.Users.Where(u => u.LocalCharacter == buff.Target || u.User == character.User), "user link");
        bool ownerVerified = !world.Transitional.Contains(buff.Instance) && !world.Transitional.Contains(character.Entity) && !world.Transitional.Contains(user.User) && !user.Connected && user.User == character.User &&
            user.LocalCharacter == character.Entity && slot.Character == character.Entity &&
            world.Characters.Count(c => c.User == user.User) == 1 &&
            user.User != default && character.Entity != default && buff.Instance != default &&
            user.User != character.Entity && buff.Instance != character.Entity && buff.Instance != user.User;
        var found = world.StockLookup.TryGetValue((character.Entity, id), out var stock);
        if (!ownerVerified || !found || slot.Prefab != id || slot.Instance != buff.Instance || stock != buff.Instance ||
            world.Users.Any(p => p.Connected))
            throw gate.Refuse("Inconsistent offline buff ownership");
        return new(user.User, character.Entity, buff.Instance);
    }
}
