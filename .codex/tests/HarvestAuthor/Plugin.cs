using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Emberglass.API.Shared;
using ProjectM;

namespace HarvestAuthor;
[BepInPlugin("example.harvest", "Harvest Author", "0.1.0")]
[BepInDependency("io.zfolmt.Emberglass")]
public sealed class Plugin : BasePlugin
{
    public override void Load()
    {
        if (!string.Equals(System.IO.Path.GetFileName(Environment.ProcessPath), "VRisingServer.exe", StringComparison.OrdinalIgnoreCase)) return;
        var recipe = RecipeEdits.Declare();
        RecipeEdits.Observe(recipe);
        recipe.ClientReady += player => Log.LogInfo($"Stock root readback accepted for player={player} revision={recipe.Revision}.");
    }
}
public static class RecipeEdits
{
    public static int Notices;
    public static void Observe(PrefabRecipe recipe) => recipe.ClientReady += _ => Notices++;
    public static PrefabRecipe Declare() => PrefabRecipe.DeclareStockRoot("example.harvest", "Harvest_Ordered", -1531666018, 2, Configure);

    public static PrefabRecipe Case(string action, string variant)
    {
        return PrefabRecipe.DeclareStockRoot("example.harvest", "Harvest_" + action + "_" + variant, -1531666018, 3, root =>
        {
            switch (action)
            {
                case "Ensure": root.AddComponent<Age>(); root.AddBuffer<RecipeRequirementBuffer>(); break;
                case "Remove": root.RemoveComponent<Age>(); root.RemoveBuffer<RecipeRequirementBuffer>(); break;
                case "Set": Configure(root); break;
                case "Clear": root.SetComponent(new Age { Value = 9.5f }); root.SetBuffer(Array.Empty<RecipeRequirementBuffer>()); break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        });
    }

    public static void Configure(StockRootBuilder root)
    {
            root.SetComponent(new Age { Value = 9.5f });
            root.SetBuffer(new RecipeRequirementBuffer[] { new() { Amount = 2 }, new() { Amount = 6 } });
    }
}
