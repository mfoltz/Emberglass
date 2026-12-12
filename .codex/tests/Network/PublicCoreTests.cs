using Emberglass.API.Shared;
using Mono.Cecil;
using Xunit;

namespace Emberglass.Tests.Network;

public sealed class PublicCoreTests
{
    [Fact]
    public void ReleaseHasNoPrivateExecutorsOrDemoExports()
    {
        using var module = ModuleDefinition.ReadModule(typeof(PrefabRecipe).Assembly.Location);
        string[] retired = {
            "ManagedPrefabProvider", "ManagedPrefabConfig", "RetainedConsumer", "RecipeClaim", "IRecipeConsumer",
            "LocalIndexExchange", "LocalIndexProof", "RemovalSavePin", "CustomPrefabBuiltInProofDefinitions",
            "SavedBuffUninstall", "BuffRemovalGate", "RetainedBuffOwner", "BuffOwnerSnapshot", "PinnedBuffOwnerSource",
            "PlayerPresenceValidationProbe", "ConfigDemo", "MySettings", "MySettingsSpec"
        };
        Assert.DoesNotContain(module.GetTypes(), t => t.Namespace.Contains("StoneReload") || retired.Contains(t.Name));
        Assert.DoesNotContain(module.Assembly.CustomAttributes, a => a.AttributeType.Name == "InternalsVisibleToAttribute"
            && a.ConstructorArguments[0].Value as string == "StoneConsumer");
        var methods = module.GetTypes().SelectMany(t => t.Methods).ToArray();
        Assert.DoesNotContain(methods, m => m.Name is "SelectBuffForRemoval" or "VerifyRemovalEligibility");
        var operands = methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Select(i => i.Operand);
        Assert.DoesNotContain(operands, value => value is long id && id == 76561198004949073L
            || value is "7AMDAAEAABZEAgAAAAEBAAIAAA==" or "EMBERGLASS_PLAYER_PRESENCE_PROBE"
                or "stone-consumer-v1" or "stone-item-v1" or "Emberglass.LocalIndex/v1/");
        Assert.Contains(module.Types, t => t.Name == "PlayerCharacterPresenceObserverSystem");
    }

    [Theory]
    [InlineData("Plugin", "Load", "CheckBeforeLoad Bind ConfigureTransferSettings Initialize")]
    [InlineData("OwnedPrefabStartup", "CheckBeforeLoad", "ValidateProfile Refuse")]
    [InlineData("OwnedPrefabStartup", "CheckBeforeWorld", "ValidateProfile Refuse")]
    [InlineData("OwnedPrefabStartup", "Refuse", "LogFatal Refuse")]
    [InlineData("ProtectedStartupProcess", "Refuse", "TerminateProcess FailFast")]
    [InlineData("WorldBootstrapPatches", "Prefix", "IsServerWorld CheckBeforeWorld ExecuteRegistration")]
    [InlineData("CustomPrefabCleanupSystem", "RunCleanup", "CheckBeforeWorld SelectOrphans DestroyOrQuarantineCandidates")]
    [InlineData("CustomPrefabManifestStore", "RecordRegistration", "Load ValidateManifest IsRetired Save")]
    public void CheckReleaseCallOrder(string type, string method, string expected)
    {
        using var module = ModuleDefinition.ReadModule(typeof(PrefabRecipe).Assembly.Location);
        var target = module.Types.Single(t => t.Name == type).Methods.Single(m => m.Name == method);
        var calls = target.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToArray();
        int next = 0;
        foreach (var name in expected.Split(' '))
        {
            int index = Array.IndexOf(calls, name, next);
            Assert.True(index >= next, $"{type}.{method} missing {name} at or after call {next}");
            next = index + 1;
        }
    }

    [Fact]
    public void BridgeReflectionTargetsStayUnambiguous()
    {
        using var module = ModuleDefinition.ReadModule(typeof(PrefabRecipe).Assembly.Location);
        var network = module.GetType("Emberglass.API.Shared.VNetwork");
        foreach (var (name, count) in new[] { ("RegisterClientbound", 1), ("RegisterServerbound", 1),
            ("SendToClient", 2), ("SendToServer", 1) })
            Assert.Single(network.Methods, m => m.Name == name && m.IsStatic && m.IsPublic &&
                m.HasGenericParameters && m.Parameters.Count == count);
        Assert.Equal("System.Action", network.Events.Single(e => e.Name == "OnClientReady").EventType.FullName);
        Assert.Equal("System.Action`1<ProjectM.Network.User>", network.Events.Single(e => e.Name == "OnReady").EventType.FullName);
    }
}
