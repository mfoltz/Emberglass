using BepInEx;
using BepInEx.Unity.IL2CPP;
using Emberglass.API.Shared;
using Emberglass.API.Server;
using ProjectM;
using ProjectM.Network;
using ProjectM.Scripting;
using Stunlock.Core;
using Unity.Entities;

namespace PlainCloneExample;

[BepInPlugin(Id, "Plain Clone Example", "0.1.0")]
[BepInDependency("io.zfolmt.Emberglass")]
public sealed class Plugin : BasePlugin
{
    const string Id = "example.plainclone";
    const ulong Mitch = 76561198004949073;
    PrefabRecipe recipe;
    bool captureEnabled;
    bool attempted;

    public override void Load()
    {
        captureEnabled = Config.Bind("DisposableFixture", "ApplyOnce", false,
            "Apply one removable buff on Mitch after authenticated readiness in the disposable capture world.").Value;
        recipe = PrefabRecipe.DeclareRootForPlannedRemoval(Id, "Example_RemovableBloodRage", -491593410, 5, root =>
        {
            root.SetComponent(new RootLifetime(600f, (int)LifeTimeEndAction.Destroy));
            root.AddComponent<RootUnitMounterShareBuffTag>();
            root.SetBuffer(System.Array.Empty<RootStatModifier>());
        });
        recipe.ClientReady += Ready;
    }

    void Ready(ulong player)
    {
        Log.LogInfo($"Player {player} acknowledged prefab {recipe.GeneratedPrefabGuid} revision {recipe.Revision}.");
        if (!captureEnabled || attempted || player != Mitch || !recipe.IsReady(player)) return;
        attempted = true;
        if (!Players.SteamIdOnlinePlayerInfoCache.TryGetValue(player, out var info)
            || !info.UserEntity.TryGetComponent(out User user) || !user.IsConnected
            || user.PlatformId != player || user.CharacterName.Value != "Mitch")
        {
            Log.LogWarning("Disposable capture refused: connected Mitch user not verified.");
            return;
        }
        var character = user.LocalCharacter.GetEntityOnServer();
        if (!character.TryGetComponent(out PlayerCharacter owner) || owner.UserEntity != info.UserEntity)
        {
            Log.LogWarning("Disposable capture refused: character owner mismatch.");
            return;
        }
        var id = new PrefabGUID(recipe.GeneratedPrefabGuid);
        var manager = VWorld.GetSystem<ServerScriptMapper>().GetServerGameManager();
        if (manager.HasBuff(character, id.ToIdentifier()))
        {
            Log.LogWarning("Disposable capture refused: generated buff already present.");
            return;
        }
        var instance = manager.InstantiateBuffEntityImmediate(character, character, id);
        if (instance == Entity.Null || !instance.TryGetComponent(out PrefabGUID actual) || actual._Value != id._Value
            || !manager.TryGetBuff(character, id.ToIdentifier(), out Entity attached) || attached != instance)
        {
            Log.LogWarning("Disposable capture inconclusive: stock did not return the same attached buff.");
            return;
        }
        Log.LogInfo($"Disposable buff applied and read back: player={player}, prefab={id._Value}, revision={recipe.Revision}, character={character.Index}:{character.Version}, instance={instance.Index}:{instance.Version}.");
    }

    public override bool Unload()
    {
        recipe.ClientReady -= Ready;
        return true;
    }
}
