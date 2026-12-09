using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Emberglass.Network;
using Emberglass.Patches.Shared;

namespace Emberglass;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
internal class Plugin : BasePlugin
{
    public static Plugin Instance { get; set; }
    public static ManualLogSource Logger { get; set; }
    public Plugin()
    {
        Logger = Log;
        Instance = this;
    }
    public override void Load()
    {
        if (CustomPrefabs.OwnedPrefabStartup.InitializeOrdinaryServer())
            CustomPrefabs.SavedBuffUninstall.Initialize();
        else
            CustomPrefabs.OwnedPrefabStartup.InitializeOrdinaryClient();
        Logger.LogInfo("Entering plugin load.");
        Transference.ConfigureTransferSettings(VShareTransferSettings.Bind(Config));
        GameBootstrapPatch.Initialize();
        Logger.LogInfo("Game bootstrap initialization returned.");
        Logger.LogInfo($"{MyPluginInfo.PLUGIN_NAME}[{MyPluginInfo.PLUGIN_VERSION}] loaded!");
    }
    public override bool Unload()
    {
        CustomPrefabs.SavedBuffUninstall.Stop();
        LocalIndexExchange.Stop();
        GameBootstrapPatch.Uninitialize();
        return true;
    }
}
