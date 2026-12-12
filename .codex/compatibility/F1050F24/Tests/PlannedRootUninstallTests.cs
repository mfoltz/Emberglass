using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class PlannedRootUninstallTests
{
    [Fact]
    public void RetainedPlansReplayAndPhysicalProviderAbsenceIsRequired()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var plugins = dir.CreateSubdirectory("plugins");
            var core = Path.Combine(plugins.FullName, "Emberglass.dll");
            File.WriteAllText(core, "fixture");
            var recipe = PrefabRecipe.DeclareRootForPlannedRemoval("example.author", "Removable", -491593410, 4,
                b => { b.AddComponent<RootUnitMounterShareBuffTag>(); b.SetBuffer(Array.Empty<RootStatModifier>()); });
            var store = new CustomPrefabManifestStore(Path.Combine(dir.FullName, "manifest.json"));
            store.RecordRegistration(recipe.Registration);
            var row = Assert.Single(store.Load().Entries);
            Assert.Equal(4, row.PlannedRecipe.Revision);
            Assert.Equal(RootRecipeWire.Encode(recipe.ServerPlan), Convert.FromBase64String(row.PlannedRecipe.ServerPlan));
            Assert.Equal(RootRecipeWire.Encode(recipe.ClientPlan), Convert.FromBase64String(row.PlannedRecipe.ClientPlan));
            Assert.Empty(CustomPrefabCleanupPlanner.SelectOrphans(new[]{row}, Array.Empty<int>(), new[]{recipe.GeneratedPrefabGuid}));
            RetainedRootRecipe.VerifyRemovalEligibility(row, false, plugins.FullName, core);
            Assert.Throws<InvalidDataException>(() => RetainedRootRecipe.VerifyRemovalEligibility(row, true, plugins.FullName, core));
            File.WriteAllText(Path.Combine(plugins.FullName, "consumer.dll"), "present but not registered");
            Assert.Throws<InvalidDataException>(() => RetainedRootRecipe.VerifyRemovalEligibility(row, false, plugins.FullName, core));
            store.Save(new CustomPrefabManifest{ Entries = new(){row with { PlannedRecipe = row.PlannedRecipe with {Revision=5} }} });
            Assert.False(store.TryLoad(out _, out _));
        }
        finally { PrefabOffers.Reset(); dir.Delete(true); }
    }
}
