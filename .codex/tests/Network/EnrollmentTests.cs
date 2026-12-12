using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public sealed class EnrollmentTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    string Config => Path.Combine(root, "io.zfolmt.Emberglass.cfg");
    string Manifest => Path.Combine(root, "Emberglass", "CustomPrefabs.json");
    string Save => Path.Combine(root, "AutoSave_0.save");
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, name + ".declaration");

    public EnrollmentTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Manifest)!);
        File.WriteAllText(Save, "unopened stock save");
    }

    public void Dispose()
    {
        PrefabOffers.Reset();
        Directory.Delete(root, true);
    }

    void Refused(bool server = true, bool requireAuthors = false)
    {
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path).ToArray();
        var original = files.Select(File.ReadAllBytes).ToArray();
        using (File.Open(Save, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<InvalidDataException>(() => OwnedPrefabStartup.ValidateProfile(root, server, requireAuthors));
        Assert.Equal(files, Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path));
        for (int i = 0; i < files.Length; i++) Assert.Equal(original[i], File.ReadAllBytes(files[i]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[VShare]\nEnabled = true")]
    [InlineData("[ManagedPrefabs]\nProfile = off\n[DisposableBuffUninstall]\nEnabled = false")]
    public void CleanProfileDoesNotCreateManifestOrClone(string? config)
    {
        if (config != null) File.WriteAllText(Config, config);
        Assert.Empty(OwnedPrefabStartup.ValidateProfile(root, false).Entries);
        Assert.Empty(OwnedPrefabStartup.ValidateProfile(root, true, true).Entries);
        Assert.Empty(CustomPrefabRegistry.ActiveRegistrations);
        Assert.False(File.Exists(Manifest));
        Assert.Equal(config != null, File.Exists(Config));
    }

    [Theory]
    [InlineData("[ManagedPrefabs]\nProfile = stone-item-v1")]
    [InlineData("[ManagedPrefabs]\nProfile = stone-consumer-v1\nTargetConsumer = io.zfolmt.stone-consumer")]
    [InlineData("[ManagedPrefabs]\nProfile = stone-consumer-v1-migrate")]
    [InlineData("[ManagedPrefabs]\nProfile = stone-consumer-v1-remove")]
    [InlineData("[ManagedPrefabs]\nProfile = off\nProfile = stone-item-v1")]
    [InlineData("[ManagedPrefabs]\nProfile = off\nTargetConsumer = io.zfolmt.stone-consumer")]
    [InlineData("[DisposableBuffUninstall]\nEnabled = true")]
    [InlineData("[DisposableBuffUninstall]\nEnabled = false\nRevision2Digest = stale")]
    public void RejectPrivateSettingsOnBothEndpoints(string config)
    {
        File.WriteAllText(Config, config);
        Refused();
        Refused(server: false);
    }

    [Theory]
    [InlineData("0.4.0", "")]
    [InlineData("0.5.0", "")]
    [InlineData("0.4.0", ".pre-migration")]
    [InlineData("0.5.0", ".pending")]
    public void RetainedDeclarationOverridesMissingAndOffProfiles(string version, string suffix)
    {
        File.WriteAllText(Manifest, "{\"Entries\":[]}");
        File.Copy(Fixture(version), Path.Combine(root, "Emberglass.StoneConsumer.declaration" + suffix));
        Refused();
        File.WriteAllText(Config, "[ManagedPrefabs]\nProfile = off");
        Refused();
    }

    [Theory]
    [InlineData("revision5")]
    [InlineData("harvest-captured")]
    public void RetiredEntriesFailEvenAloneAndCannotBecomeOrphans(string fixture)
    {
        File.Copy(Fixture(fixture), Manifest);
        var store = new CustomPrefabManifestStore(Manifest);
        var entries = store.Load().Entries;
        Assert.Equal(2, entries.Count);
        Refused();
        foreach (var entry in entries)
        {
            store.Save(new() { Entries = { entry } });
            Refused();
            var conflict = entry with { ClientSyncRequired = false, CleanupPolicy = CustomPrefabCleanupPolicy.Destroy, PlannedRecipe = null };
            store.Save(new() { Entries = { conflict } });
            Refused();
            Assert.Empty(CustomPrefabCleanupPlanner.SelectOrphans(new[] { conflict }, Array.Empty<int>(), new[] { entry.GeneratedPrefabGuid }));
            var original = File.ReadAllBytes(Manifest);
            Assert.Throws<InvalidDataException>(() => store.RecordRegistration(
                CustomPrefabRegistration.Create(new("unrelated", 1, "Ordinary", true, CustomPrefabCleanupPolicy.Quarantine))));
            Assert.Equal(original, File.ReadAllBytes(Manifest));
        }
        Assert.Empty(CustomPrefabRegistry.ActiveRegistrations);
    }

    [Fact]
    public void MissingOrChangedAuthorRefusedBeforeWorldRegistration()
    {
        var store = new CustomPrefabManifestStore(Manifest);
        var recipe = PrefabRecipe.DeclareRootForPlannedRemoval("public.author", "Retained", 42, 1,
            root => root.AddComponent<RootLifetime>());
        store.RecordRegistration(recipe.Registration);
        Assert.Single(OwnedPrefabStartup.ValidateProfile(root, true, true).Entries);
        PrefabOffers.Reset();
        Assert.Single(OwnedPrefabStartup.ValidateProfile(root, true).Entries);
        Refused(requireAuthors: true);
        PrefabRecipe.DeclareRootForPlannedRemoval("public.author", "Retained", 42, 2,
            root => root.AddComponent<RootLifetime>());
        Refused(requireAuthors: true);
    }

    [Fact]
    public void PlannedAuthorCannotReplaceExistingQuarantineDuringStartup()
    {
        var first = PrefabRecipe.DeclareRoot("public.author", "Retained", 42, 1,
            root => root.AddComponent<RootLifetime>());
        new CustomPrefabManifestStore(Manifest).RecordRegistration(first.Registration);
        PrefabOffers.Reset();
        PrefabRecipe.DeclareRootForPlannedRemoval("public.author", "Retained", 42, 1,
            root => root.AddComponent<RootLifetime>());
        Refused(requireAuthors: true);
    }

    [Fact]
    public void StoneManifestAloneBlocksCleanupEvenWithProfileOff()
    {
        const string provider = "emberglass.stone.server-check";
        const string name = "Item_Ingredient_Stone_EmberglassServerCheck";
        var ids = CustomPrefabIds.Create(provider, -1531666018, name);
        var row = new CustomPrefabManifestEntry(provider, -1531666018, ids.GeneratedPrefabGuid,
            ids.GeneratedAssetGuid, name, true, CustomPrefabCleanupPolicy.Destroy);
        new CustomPrefabManifestStore(Manifest).Save(new() { Entries = { row } });
        File.WriteAllText(Config, "[ManagedPrefabs]\nProfile = off");
        Refused();
        Assert.Empty(CustomPrefabCleanupPlanner.SelectOrphans(new[] { row }, Array.Empty<int>(), new[] { ids.GeneratedPrefabGuid }));
    }

    [Fact]
    public void InvalidManifestRefusesBeforeWorldLoad()
    {
        File.WriteAllText(Manifest, "{}");
        Refused();
    }
}
