using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public sealed class LegacyRegistrationTests
{
    static CustomPrefabManifestEntry LegacyDemoEntry()
    {
        const string provider = "emberglass.proof.blood-rage";
        const int source = -491593410;
        const string name = "AB_Blood_BloodRage_Buff_EmberglassProof";
        var ids = CustomPrefabIds.Create(provider, source, name);
        return new(provider, source, ids.GeneratedPrefabGuid, ids.GeneratedAssetGuid, name, true, CustomPrefabCleanupPolicy.Destroy);
    }

    [Fact]
    public void LegacyDemo_FreshInstallSkipsRegistrationAndManifestWrite()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        var store = new CustomPrefabManifestStore(path);
        Assert.True(CustomPrefabBuiltInProofDefinitions.Initialize(store, out _));
        Assert.Empty(CustomPrefabRegistry.ActiveRegistrations);
        Assert.False(File.Exists(path));
        Assert.True(CustomPrefabBuiltInProofDefinitions.AllowsOrphanCleanup(store.Load()));
    }

    [Fact]
    public void LegacyDemo_ConflictBlocksCleanupEvenAfterManifestReplacement()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        var store = new CustomPrefabManifestStore(path);
        try
        {
            Assert.True(CustomPrefabBuiltInProofDefinitions.Initialize(store, out _));
            store.Save(new() { Entries = { LegacyDemoEntry() with { ClientSyncRequired = false } } });
            Assert.False(CustomPrefabBuiltInProofDefinitions.AllowsOrphanCleanup(store.Load()));
            var bytes = File.ReadAllBytes(path);
            Assert.False(CustomPrefabBuiltInProofDefinitions.Initialize(store, out _));
            Assert.Empty(CustomPrefabRegistry.ActiveRegistrations);
            Assert.False(CustomPrefabBuiltInProofDefinitions.AllowsOrphanCleanup(new()));
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BuiltInProofDefinitions_RegisterBloodRageMirrorSeed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        var store = new CustomPrefabManifestStore(path);
        try
        {
            store.Save(new() { Entries = { LegacyDemoEntry() } });
            var bytes = File.ReadAllBytes(path);
            Assert.True(CustomPrefabBuiltInProofDefinitions.Initialize(store, out _));
            Assert.True(CustomPrefabBuiltInProofDefinitions.AllowsOrphanCleanup(store.Load()));
            Assert.Equal(bytes, File.ReadAllBytes(path));

            CustomPrefabRegistration Registration = Assert.Single(CustomPrefabRegistry.ActiveRegistrations);
            Assert.Equal(CustomPrefabBuiltInProofDefinitions.BloodRageProviderId, Registration.ProviderId);
            Assert.Equal(-491593410, Registration.SourcePrefabGuid);
            Assert.Equal("AB_Blood_BloodRage_Buff_EmberglassProof", Registration.GeneratedAssetName);
            Assert.True(Registration.ClientSyncRequired);
            Assert.Equal(CustomPrefabCleanupPolicy.Destroy, Registration.CleanupPolicy);
            Assert.True(CustomPrefabRegistry.TryGetEditPlan(
                Registration.GeneratedPrefabGuid,
                out CustomPrefabEditPlan EditPlan));
            Assert.Equal("blood-rage-proof-edits", EditPlan.Name);
            Assert.Equal(1, EditPlan.Count);
        }
        finally
        {
            File.Delete(path);
            CustomPrefabRegistry.ClearForTesting();
        }
    }

}
