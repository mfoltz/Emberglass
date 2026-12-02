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
    public void OnlyPlayProfilesAreRegistered()
    {
        Assert.NotNull(ManagedPrefabProvider.Require("stone-item-v1"));
        Assert.NotNull(ManagedPrefabProvider.Require("stone-consumer-v1"));
        Assert.Throws<InvalidDataException>(() => ManagedPrefabProvider.Require("stone-consumer-v1-remove"));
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
            var refusal = Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(false, claim, true, claim, path));
            Assert.Contains("recipe compatibility differs", refusal.Message);
            Assert.Equal(stale, File.ReadAllText(path));

            File.WriteAllBytes(path, claim.Encode());
            RetainedConsumer.Decide(false, claim, true, claim, path);
        }
        finally { File.Delete(path); }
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
        Assert.Equal(592L, ClientStoneBudget.Check().Contexts);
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
    [InlineData("StoneServer", "Readback", "stone-request-retirement Require stone-item-map-readback Require")]
    [InlineData("StoneServer", "ForwardFileRead", "RequireConsumerDecision get_FirstRetirementVerified stone-file-invocation Require stone-file-path Require Readback stone-delay-index-drift Require Invoke")]
    [InlineData("StoneServer", "AfterOrdinaryLoader", "Readback PublishOrdinaryIndex")]
    [InlineData("StoneClient", "ArmOrdinary", "Request InstallHooks")]
    [InlineData("StoneClient", "BeforeReceive", "client-receive-before-registration Require Matches client-stock-session-or-index-mismatch Require VerifyStockItemMap")]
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
