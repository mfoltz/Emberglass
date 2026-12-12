#nullable enable

using Emberglass.CustomPrefabs.StoneReload;

namespace Emberglass.CustomPrefabs;

internal sealed partial record ManagedPrefabProvider
{
    static partial void RegisterBuiltIns(Dictionary<string, ManagedPrefabProvider> providers)
    {
        providers.Add(StoneIdentity.Profile, new(ArmStoneServer, ArmStoneClient));
        providers.Add("stone-consumer-v1", new(ArmConsumer, RejectConsumerClient));
        providers.Add(ManagedPrefabConfig.ConsumerRemoval, new(ArmConsumer, RejectConsumerClient));
        providers.Add(ManagedPrefabConfig.ConsumerMigration, new(ArmConsumer, RejectConsumerClient));
    }

    private static void RejectConsumerClient() => throw new InvalidOperationException("The Stone consumer profile is server-only.");

    private static void ArmConsumer(ManagedPrefabConfig config)
    {
        CheckStoneConflict();
        StoneServer.ArmConsumer(config);
    }

    private static void ArmStoneServer(ManagedPrefabConfig config)
    {
        CheckStoneConflict();
        StoneServer.ArmOrdinary();
    }

    private static void ArmStoneClient()
    {
        CheckStoneConflict();
        StoneClient.ArmOrdinary();
    }

    private static void CheckStoneConflict()
    {
        Probe.Require(CustomPrefabManifestStore.Default.TryLoad(out var manifest, out _)
            && !manifest.Entries.Any(entry => entry.GeneratedPrefabGuid == StoneIdentity.Ids.GeneratedPrefabGuid)
            && !CustomPrefabRegistry.ActiveRegistrations.Any(registration =>
                registration.GeneratedPrefabGuid == StoneIdentity.Ids.GeneratedPrefabGuid),
            "stone-legacy-registration-conflict");
    }
}
