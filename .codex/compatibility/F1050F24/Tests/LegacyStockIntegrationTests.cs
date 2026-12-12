using System.Security.Cryptography;
using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class LegacyStockIntegrationTests
{
    [Fact]
    public void RevisionFiveCanRebindOnADisposableCopyAndRollBackExactly()
    {
        var original = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "revision5.declaration"));
        Assert.Equal("F00664ECB764534CDECBEC1AAB06C8BA397BAAE2977A4C87557636A8F4B61761",
            Convert.ToHexString(SHA256.HashData(original)));
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var path = Path.Combine(dir.FullName, "manifest.json");
            File.WriteAllBytes(path, original);
            var backup = path + ".rollback";
            File.Copy(path, backup);
            var store = new CustomPrefabManifestStore(path);
            var manifest = store.Load();
            var prior = Assert.Single(manifest.Entries, e => e.ProviderId == "example.plainclone");
            var plugins = dir.CreateSubdirectory("plugins");
            var core = Path.Combine(plugins.FullName, "Emberglass.dll");
            File.Copy(typeof(PrefabRecipe).Assembly.Location, core);
            void Eligible(CustomPrefabManifestEntry entry) =>
                RetainedRootRecipe.VerifyRemovalEligibility(entry, false, plugins.FullName, core);

            Assert.Throws<InvalidDataException>(() => Eligible(prior));
            var author = PrefabRecipe.DeclareRootForPlannedRemoval("example.plainclone", "Example_RemovableBloodRage", -491593410, 5,
                root => {
                    root.SetComponent(new RootLifetime(600f, 2));
                    root.AddComponent<RootUnitMounterShareBuffTag>();
                    root.SetBuffer(Array.Empty<RootStatModifier>());
                });
            Assert.Equal(prior.GeneratedPrefabGuid, author.GeneratedPrefabGuid);
            Assert.Throws<InvalidDataException>(() => store.RecordRegistration(author.Registration));
            Assert.Equal(original, File.ReadAllBytes(path));
            var current = RetainedRootRecipe.Create(author);
            Assert.Equal(prior.PlannedRecipe with { CoreBuild = current.CoreBuild, Digest = current.Digest }, current);

            // Explicit offline migration rehearsal. Ordinary registration must refuse a build change.
            var updated = prior with { PlannedRecipe = current };
            manifest.Entries[manifest.Entries.IndexOf(prior)] = updated;
            store.Save(manifest);
            Eligible(Assert.Single(store.Load().Entries, e => e.ProviderId == prior.ProviderId));
            Assert.Throws<InvalidDataException>(() => Eligible(updated with { PlannedRecipe = current with { Revision = 6 } }));
            File.Copy(backup, path, true);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(prior, Assert.Single(store.Load().Entries, e => e.ProviderId == prior.ProviderId));
        }
        finally { PrefabOffers.Reset(); dir.Delete(true); }
    }
}
