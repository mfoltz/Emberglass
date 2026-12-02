#nullable enable
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static ManagedPrefabConfig? consumerConfig;
    private static bool consumerVerified;

    internal static void ArmConsumer(ManagedPrefabConfig config)
    {
        consumerConfig = config;
        ArmOrdinary(config.RemovalInput);
    }

    private static void VerifyConsumerBeforeRegistration()
    {
        if (consumerConfig is not { } config || consumerVerified) return;
        var host = pathCredit!;
        try
        {
            var id = config.Consumer!;
            var plugins = host.Read(() => IL2CPPChainloader.Instance.Plugins);
            var registered = plugins.TryGetValue(id, out var plugin);
            var instance = registered ? host.Read(() => plugin!.Instance) as IRecipeConsumer : null;
            var claim = instance == null ? null : host.Read(() => instance.LoadedClaim);
            string core = typeof(Plugin).Assembly.Location;
            string? consumer = instance?.GetType().Assembly.Location;
            host.Charge();
            RetainedConsumer.VerifyInstallation(Paths.PluginPath, core, consumer);
            var expected = new RecipeClaim(id, StoneIdentity.Profile, "emberglass.stone.server-check", 1, StoneIdentity.SourceGuid, StoneIdentity.AssetName);
            host.Charge();
            RetainedConsumer.Decide(config.RemovalInput != null, expected, registered, claim,
                Path.Combine(Paths.ConfigPath, "Emberglass.StoneConsumer.declaration"));
            consumerVerified = true;
            Plugin.Logger.LogInfo(config.RemovalInput == null ? "Stone consumer declaration retained and verified." : "Planned Stone consumer absence and retained declaration verified.");
        }
        catch (Exception error)
        {
            OwnedPrefabStartup.StopProtectedServer(new InvalidDataException("Stone consumer decision refused. Restore the matching consumer and profile or restore the verified backup. " + error.Message, error));
        }
    }

    private static void RequireConsumerDecision()
    {
        if (consumerConfig != null && !consumerVerified)
            OwnedPrefabStartup.StopProtectedServer(new InvalidDataException("Consumer registration was not verified before the stock save read."));
    }
}
