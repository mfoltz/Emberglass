using System;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Emberglass.API.Shared;
using ProjectM;

namespace StockAuthor;
[BepInPlugin("example.stockroot", "Stock Root Author", "0.1.0")]
[BepInDependency("io.zfolmt.Emberglass")]
public sealed class Plugin : BasePlugin
{
    public override void Load()
    {
        if (!string.Equals(System.IO.Path.GetFileName(Environment.ProcessPath), "VRisingServer.exe", StringComparison.OrdinalIgnoreCase)) return;
        var recipe = PrefabRecipe.DeclareStockRoot("example.stockroot", "Example_StockRootOrdered", -1531666018, 1, RecipeEdits.Configure);
        recipe.ClientReady += player => Log.LogInfo($"Stock root readback accepted for player={player} revision={recipe.Revision}.");
    }
}
public static class RecipeEdits
{
    public static void Configure(StockRootBuilder root)
    {
            root.SetComponent(new Age { Value = 12.5f });
            root.SetBuffer(new RecipeRequirementBuffer[] { new() { Amount = 3 }, new() { Amount = 7 } });
    }
}
