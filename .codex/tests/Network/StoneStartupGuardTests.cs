using System.Text;
using Emberglass.CustomPrefabs;
using Emberglass.CustomPrefabs.StoneReload;
using Mono.Cecil;
using Xunit;

namespace Emberglass.Network.Tests;

public sealed class StoneStartupGuardTests
{
    [Fact]
    public void MissingFileIsOff()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), ManagedPrefabConfig.FileName);
        Assert.Null(ManagedPrefabConfig.ReadEnabled(path));
    }

    [Theory]
    [InlineData("[VShare]\nEnabled = true")]
    [InlineData("[ManagedPrefabs]\nProfile = off")]
    public void ExistingConfigDefaultsOff(string contents)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, contents);
            Assert.Null(ManagedPrefabConfig.ReadEnabled(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RemovalProfileIsServerOnly()
    {
        Assert.NotNull(ManagedPrefabProvider.Require("stone-item-v1"));
        Assert.NotNull(ManagedPrefabProvider.Require("stone-consumer-v1"));
        Assert.Throws<InvalidOperationException>(() => ManagedPrefabProvider.Require(ManagedPrefabConfig.ConsumerRemoval).ArmClient());
        Assert.Throws<InvalidDataException>(() => ManagedPrefabProvider.Require("uninstalled"));
        Assert.Throws<InvalidDataException>(() => ManagedPrefabConfig.Parse(Encoding.UTF8.GetBytes(
            "[ManagedPrefabs]\nProfile = off\nProfile = stone-item-v1")));
    }

    [Fact]
    public void CorruptLegacyManifestRefusesTheConflictCheck()
    {
        string path = Path.GetTempFileName();
        try
        {
            var store = new CustomPrefabManifestStore(path);
            File.WriteAllText(path, "{}");
            Assert.False(store.TryLoad(out _, out _));
            File.WriteAllText(path, "{\"Entries\":[]}");
            Assert.True(store.TryLoad(out var manifest, out _));
            Assert.Empty(manifest.Entries);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void PriorBuildDeclarationRefusesWithoutOverwritingTheRecord()
    {
        var claim = new RecipeClaim("io.zfolmt.stone-consumer", "stone-item-v1", "emberglass.stone.server-check", 1, 42, "Stone");
        string path = Path.GetTempFileName();
        try
        {
            var lines = Encoding.UTF8.GetString(claim.Encode()).Split('\n');
            lines[1] = Guid.NewGuid().ToString("N");
            var body = string.Join("\n", lines.SkipLast(2)) + "\n";
            var stale = body + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(body))) + "\n";
            File.WriteAllText(path, stale);
            Assert.Equal(claim.Encode().Length, Encoding.UTF8.GetByteCount(stale));
            var refusal = Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(claim, true, claim, path));
            Assert.Contains("recipe compatibility differs", refusal.Message);
            Assert.Equal(stale, File.ReadAllText(path));

            File.WriteAllBytes(path, claim.Encode());
            RetainedConsumer.Decide(claim, true, claim, path);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("off", "")]
    [InlineData("stone-item-v1", "")]
    [InlineData("stone-consumer-v1", "TargetConsumer = io.zfolmt.stone-consumer")]
    public void RemovalPinsRequireExplicitUninstall(string profile, string consumer)
    {
        var config = $"[ManagedPrefabs]\nProfile = {profile}\n{consumer}\nRemovalSaveSHA256 = {new string('A', 64)}\nRemovalSaveLength = 42";
        Assert.Throws<InvalidDataException>(() => ManagedPrefabConfig.Parse(Encoding.UTF8.GetBytes(config)));
    }

    [Fact]
    public void ExplicitRemovalRequiresPinsAndTheEnrolledConsumer()
    {
        const string prefix = "[ManagedPrefabs]\nProfile = stone-consumer-v1-remove\nTargetConsumer = ";
        const string owner = "io.zfolmt.stone-consumer";
        string pins = $"\nRemovalSaveSHA256 = {new string('A', 64)}\nRemovalSaveLength = 42";
        string path = Path.GetTempFileName();
        try
        {
            foreach (string invalid in new[] { prefix + owner, prefix + "other" + pins })
            {
                File.WriteAllText(path, invalid);
                Assert.Throws<InvalidDataException>(() => ManagedPrefabConfig.ReadEnabled(path));
            }
            File.WriteAllText(path, prefix + owner + pins);
            var config = ManagedPrefabConfig.ReadEnabled(path)!.Value;
            Assert.Equal(ManagedPrefabConfig.ConsumerRemoval, config.Profile);
            Assert.Equal(42, config.RemovalInput!.Length);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FailedConsumerOnDiskCannotLookAbsent()
    {
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string core = Path.Combine(root, "Emberglass.dll");
        string consumer = Path.Combine(root, "StoneConsumer.dll");
        try
        {
            File.WriteAllBytes(core, Array.Empty<byte>());
            RetainedConsumer.VerifyInstallation(root, core, null);
            File.WriteAllBytes(consumer, Array.Empty<byte>());
            Assert.Throws<InvalidDataException>(() => RetainedConsumer.VerifyInstallation(root, core, null));
        }
        finally { File.Delete(consumer); File.Delete(core); Directory.Delete(root); }
    }

    [Fact]
    public void PriorEnrollmentIsReadOnlyAndAcceptedOnlyForExplicitUninstall()
    {
        var recipe = new RecipeClaim("io.zfolmt.stone-consumer", StoneIdentity.Profile,
            "emberglass.stone.server-check", 1, StoneIdentity.SourceGuid, StoneIdentity.AssetName);
        byte[] enrolled = StoneIdentity.EnrolledRemovalDeclaration(recipe);
        Assert.Equal("6365A0DFC005B55E8EED65CEAA32DC33DB82AA186905B20990A1F972C62B14B4",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(enrolled)));
        Assert.Throws<InvalidDataException>(() => StoneIdentity.EnrolledRemovalDeclaration(recipe with { Revision = 2 }));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Throws<FileNotFoundException>(() => RetainedConsumer.Decide(recipe, false, null, path, enrolled));
            File.WriteAllBytes(path, enrolled);
            RetainedConsumer.Decide(recipe, false, null, path, enrolled);
            Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(recipe, true, recipe, path));
            Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(recipe, true, recipe, path, enrolled));
            Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(recipe, true, null, path, enrolled));
            Assert.Equal(enrolled, File.ReadAllBytes(path));
            File.WriteAllText(path + ".pending", "");
            Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(recipe, false, null, path, enrolled));
            File.Delete(path + ".pending");
            foreach (var wrong in new[] { enrolled[..^1], recipe.Encode(), (recipe with { Revision = 2 }).Encode() })
            {
                File.WriteAllBytes(path, wrong);
                Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(recipe, false, null, path, enrolled));
                Assert.Equal(wrong, File.ReadAllBytes(path));
            }
        }
        finally { File.Delete(path + ".pending"); File.Delete(path); }
    }

    [Fact]
    public void SourceAdmissionAndFullScheduleStayBounded()
    {
        var server = new StoneBudget();
        for (int i = 0; i < 12; i++) server.Begin(StoneWork.Source);
        Assert.Throws<StoneCheckFailure>(() => server.Begin(StoneWork.Source));
        Assert.True(server.AdmitRefusal());
        Assert.False(server.AdmitRefusal());
        Assert.Equal(760L, StoneBudget.Check().Contexts);
        Assert.Equal(760L, StoneBudget.Check(removal: true).Contexts);
        Assert.Equal(592L, ClientStoneBudget.Check().Contexts);
    }

    [Fact]
    public void ShippingAssemblyExcludesStoneClientLauncher()
    {
        using var module = ModuleDefinition.ReadModule(typeof(ManagedPrefabConfig).Assembly.Location);
        var client = module.Types.Single(type => type.Name == "StoneClient");
        Assert.DoesNotContain(client.Methods, method => method.Name == "Activate");
        Assert.DoesNotContain(module.Types, type => type.Namespace == client.Namespace &&
            type.Name is "ClientActivation" or "SealedActivation" or "ClientInstalled" or "ClientReady" or "StonePresentation");
    }

    [Fact]
    public void ShippingAssemblyExcludesStoneServerLauncher()
    {
        using var module = ModuleDefinition.ReadModule(typeof(ManagedPrefabConfig).Assembly.Location);
        var server = module.Types.Single(type => type.Name == "StoneServer");
        Assert.DoesNotContain(server.Methods, method => method.Name is "Activate" or "BeforeRegistration" or
            "BeforeLoader" or "AfterLoader" or "AwaitInventoryReadPermit");
        Assert.DoesNotContain(module.Types, type => type.Namespace == server.Namespace &&
            type.Name is "SaveGrant" or "OwnerStamp" or "RemapReturn" or "StoneRefusalReceipt" or
                "StoneIndexReceipt" or "InventoryReadPermit" or "LoadedStoneStack");
    }

    // Inspect the actual release DLL without invoking game hooks or terminating the test host.
    [Theory]
    [InlineData("Plugin", "Load", "InitializeOrdinaryServer InitializeOrdinaryClient ConfigureTransferSettings Initialize")]
    [InlineData("OwnedPrefabStartup", "InitializeOrdinaryServer", "ReadEnabled Require get_ArmServer Invoke StopProtectedServer")]
    [InlineData("StoneServer", "BeforeOrdinaryRegistration", "TryPostFromSource")]
    [InlineData("StoneServer", "CompleteDelay", "PostAfterReadFreeReturn")]
    [InlineData("StoneServer", "PostAfterReadFreeReturn", "TryPostFromSource")]
    [InlineData("StoneServer", "BeforeOrdinaryLoader", "VerifyFirstRetirement")]
    [InlineData("StoneServer", "VerifyFirstRetirement", "ReadStockSelection Readback")]
    [InlineData("StoneServer", "Readback", "stone-request-retirement Require stone-item-map-readback Require stone-item-key-reverse Require CaptureSavedOwner")]
    [InlineData("StoneServer", "Forward", "stone-remap-order Require TryConsume stone-remap-permit Require Invoke")]
    [InlineData("StoneServer", "ForwardFileRead", "RequireConsumerDecision get_FirstRetirementVerified stone-file-invocation Require stone-file-path Require Readback stone-delay-index-drift Require Invoke")]
    [InlineData("StoneServer", "AfterOrdinaryLoader", "Readback op_Equality stone-loader-registration-drift Require WaitForStockStartup PublishOrdinaryIndex")]
    [InlineData("StoneServer", "PublishOrdinaryIndex", "stone-session-world Require Copy Exchange Serve")]
    [InlineData("StoneServer", "RemoveSavedStack", "stone-removal-owner-connected Require stone-removal-owner-link Require ScanInventory stone-removal-stock-return Require ScanInventory stone-removal-observation-deadline Require")]
    [InlineData("StoneClient", "ArmOrdinary", "Request stone-local-index-profile Require InstallHooks")]
    [InlineData("StoneClient", "BeforeReceive", "get_InTime client-receive-before-registration Require client-session-world Require Copy Matches client-stock-session-or-index-mismatch Require get_MaxAmount VerifyStockItemMap")]
    [InlineData("StoneClient", "AfterReceive", "Normal client-receive-return Require PostPresentation")]
    [InlineData("StoneClient", "PostPresentation", "get_InTime stone-presentation-post-scope Require SourcePresentation AddComponentObject SetComponentDataRaw")]
    [InlineData("StoneClient", "AfterPresentation", "Normal stone-presentation-original Require SourcePresentation stone-presentation-binding-or-request Require")]
    public void CompiledGuardOrder(string type, string method, string expectedOrder)
    {
        using var module = ModuleDefinition.ReadModule(typeof(ManagedPrefabConfig).Assembly.Location);
        var body = module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method).Body;
        var operations = body.Instructions.Select(i => i.Operand switch
        {
            MethodReference call => call.Name,
            string message => message,
            _ => null
        }).ToArray();
        int next = 0;
        foreach (var expected in expectedOrder.Split(' '))
        {
            int index = Array.IndexOf(operations, expected, next);
            Assert.True(index >= next, $"{type}.{method} is missing {expected} at or after instruction {next}");
            next = index + 1;
        }
    }
}
