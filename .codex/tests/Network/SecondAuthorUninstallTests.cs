using System.Reflection;
using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;
using static Emberglass.CustomPrefabs.BuffOwnerSnapshot;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public sealed class SecondAuthorUninstallTests
{
    sealed class QueryRows : ISource
    {
        readonly World rows;
        internal QueryRows(World rows) => this.rows = rows;
        internal Dictionary<Entity, Life> States = new();
        Life State(Entity entity) => States.GetValueOrDefault(entity);
        public IEnumerable<(Buff, Life)> Buffs(int prefab) => rows.Buffs.Select(b => (b, State(b.Instance)));
        public IEnumerable<(Slot, Life)> Slots() => rows.Slots.Select(s => (s, State(s.Character)));
        public IEnumerable<(Player, Life)> Players() => rows.Users.Select(p => (p, State(p.User)));
        public IEnumerable<(Character, Life)> Characters() => rows.Characters.Select(c => (c, State(c.Entity)));
        public Entity? Stock(Entity character, int prefab) => rows.StockLookup.TryGetValue((character, prefab), out var e) ? e : null;
    }
    static void Request(CustomPrefabManifestEntry declaration, World world, BuffRemovalGate gate,
        Action<Entity, int> remove)
    {
        RetainedBuffOwner.Request(declaration, world, gate, (owner, id) => { remove(owner.Character, id); return true; });
    }

    [Fact]
    public void RetainedBuffSelectsOnlyOneOfflineOwner()
    {
        if (StockFixtureProcess.RunInServer(nameof(RetainedBuffSelectsOnlyOneOfflineOwner))) return;
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var author = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "stock-fixture", "server", "HarvestAuthor.dll"));
            var recipe = (PrefabRecipe)author.GetType("HarvestAuthor.PlannedBuffExample", true)!
                .GetMethod("Declare")!.Invoke(null, null)!;
            var store = new CustomPrefabManifestStore(Path.Combine(dir.FullName, "manifest.json"));
            store.RecordRegistration(recipe.Registration);
            PrefabOffers.Reset();
            var row = Assert.Single(store.Load().Entries);
            Assert.Equal("example.harvest", row.ProviderId);
            Assert.Equal(2, row.PlannedRecipe.Revision);
            Assert.NotEqual(BuffRemovalGate.Generated, row.GeneratedPrefabGuid);
            var plugins = dir.CreateSubdirectory("plugins");
            var core = Path.Combine(plugins.FullName, "Emberglass.dll");
            File.Copy(typeof(PrefabRecipe).Assembly.Location, core);
            Assert.Equal(row, HarvestSelection(row, false));
            CustomPrefabManifestEntry HarvestSelection(CustomPrefabManifestEntry entry, bool loaded) =>
                RetainedRootRecipe.SelectBuffForRemoval(new[] {entry}, entry.PlannedRecipe.Digest, _ => loaded, plugins.FullName, core);
            Assert.Throws<InvalidDataException>(() => HarvestSelection(row, true));
            var archived = new CustomPrefabManifestStore(Path.Combine(AppContext.BaseDirectory, "harvest-captured.declaration"))
                .Load().Entries.Single(e => e.ProviderId == row.ProviderId);
            Assert.Throws<InvalidDataException>(() => HarvestSelection(archived, false));
            Assert.Throws<InvalidOperationException>(() => RetainedRootRecipe.SelectBuffForRemoval(new[] {row,row},
                row.PlannedRecipe.Digest, _ => false, plugins.FullName, core));

            Assert.Throws<InvalidDataException>(() => RetainedRootRecipe.VerifyRemovalEligibility(row, true, plugins.FullName, core));

            var id = row.GeneratedPrefabGuid;
            Entity u = new(20, 7), c = new(40, 9), b = new(60, 3);
            Entity otherUser = new(21, 7), otherCharacter = new(41, 9), otherBuff = new(61, 3);
            World Snapshot() => new() {
                Users = { new(otherUser, otherCharacter, false), new(u, c, false) },
                Characters = { new(otherCharacter, otherUser), new(c, u) },
                Buffs = { new(otherBuff, BuffRemovalGate.Generated, otherCharacter), new(b, id, c) },
                Slots = { new(otherCharacter, BuffRemovalGate.Generated, otherBuff), new(c, id, b) },
                StockLookup = { [(c, id)] = b }
            };
            var calls = new List<(Entity, int)>();
            var gate = new BuffRemovalGate();
            var disabled = new Life(true, false, false);
            var valid = new QueryRows(Snapshot());
            valid.States[c] = valid.States[u] = disabled;
            Request(row, Collect(valid, id), gate, (target, prefab) => calls.Add((target, prefab)));
            Assert.Equal((c, id), Assert.Single(calls));
            Assert.Equal(BuffRemovalGate.Step.Requested, gate.State);
            Request(row, Collect(valid, id), gate, (target, prefab) => calls.Add((target, prefab)));
            Assert.Single(calls);

            foreach (var life in new[] { disabled, new Life(false, true, false), new Life(false, false, true) })
            {
                var duplicate = Snapshot();
                duplicate.Users[0] = new(otherUser, c, false);
                var source = new QueryRows(duplicate);
                source.States[otherUser] = life;
                var refused = new BuffRemovalGate();
                Assert.Throws<InvalidOperationException>(() => Request(row, Collect(source, id), refused, (t, p) => calls.Add((t, p))));
                Assert.Equal(BuffRemovalGate.Step.Refused, refused.State);
                Assert.Single(calls);
            }
            foreach (var entity in new[] { b, c, u })
            {
                var transition = new QueryRows(Snapshot());
                transition.States[entity] = new Life(true, false, true);
                var refused = new BuffRemovalGate();
                Assert.Throws<InvalidOperationException>(() => Request(row, Collect(transition, id), refused, (t, p) => calls.Add((t, p))));
                Assert.Equal(BuffRemovalGate.Step.Refused, refused.State);
                Assert.Single(calls);
            }

            foreach (Action<World> ambiguity in new Action<World>[] {
                w => w.Users.Add(new(new Entity(99, 1), c, false)),
                w => w.Characters.Add(new(otherCharacter, u)),
                w => w.Slots.Add(new(otherCharacter, id, b)),
                w => w.Buffs.Add(new(new Entity(88, 1), id, otherCharacter)),
                w => w.Users[1] = new(u, c with { Version = c.Version + 1 }, false),
                w => w.Users[1] = new(u, c, true),
                w => w.StockLookup[(c, id)] = b with { Version = b.Version + 1 },
                w => w.Buffs.RemoveAt(1),
            })
            {
                var world = Snapshot();
                ambiguity(world);
                var refused = new BuffRemovalGate();
                Assert.Throws<InvalidOperationException>(() => Request(row, Collect(new QueryRows(world), id), refused, (target, prefab) => calls.Add((target, prefab))));
                Assert.Equal(BuffRemovalGate.Step.Refused, refused.State);
                Request(row, Snapshot(), refused, (target, prefab) => calls.Add((target, prefab)));
                Assert.Single(calls);
                Assert.Throws<InvalidOperationException>(() => refused.AdmitSave(true, false));
            }
        }
        finally { PrefabOffers.Reset(); dir.Delete(true); }
    }
}
