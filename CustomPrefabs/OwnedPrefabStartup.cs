#nullable enable

using BepInEx;
using ProjectM;

namespace Emberglass.CustomPrefabs;

internal static class OwnedPrefabStartup
{
    [ThreadStatic]
    private static bool explicitRegistration;

    internal static bool ExplicitRegistration => explicitRegistration;

    internal static void RegisterExplicitly(PrefabCollectionSystem system)
    {
        bool previous = explicitRegistration;
        explicitRegistration = true;
        try
        {
            system.RegisterPrefabs();
        }
        finally
        {
            explicitRegistration = previous;
        }
    }

    internal static bool InitializeOrdinaryServer()
    {
        if (!string.Equals(Path.GetFileName(Environment.ProcessPath), "VRisingServer.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            if (ManagedPrefabConfig.ReadEnabled(Path.Combine(Paths.ConfigPath, ManagedPrefabConfig.FileName)) is { } config)
                ManagedPrefabProvider.Require(config.Profile).ArmServer(config);
            return true;
        }
        catch (Exception error)
        {
            StopProtectedServer(error);
            throw;
        }
    }

    internal static bool InitializeOrdinaryClient()
    {
        if (!string.Equals(Path.GetFileName(Environment.ProcessPath), "VRising.exe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (ManagedPrefabConfig.ReadEnabled(Path.Combine(Paths.ConfigPath, ManagedPrefabConfig.FileName)) is { } config)
                ManagedPrefabProvider.Require(config.Profile).ArmClient();
            return true;
        }
        catch (Exception error)
        {
            try { Plugin.Logger.LogFatal($"Protected client startup refused ({error.Message}). Check the compatible profile and trusted server key, and start the client after the server is ready."); }
            finally { ProtectedStartupProcess.Refuse(); }
            throw;
        }
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void StopProtectedServer(Exception failure)
    {
        try
        {
            Plugin.Logger.LogFatal($"Protected server startup refused ({failure.Message}). Restore the compatible Emberglass profile and provider or restore your backup before restarting.");
        }
        catch (Exception) { /* Logging failure must not let the chainloader resume startup. */ }
        ProtectedStartupProcess.Refuse();
    }
}
