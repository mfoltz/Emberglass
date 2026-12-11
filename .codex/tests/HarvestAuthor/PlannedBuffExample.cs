using Emberglass.API.Shared;

namespace HarvestAuthor;

public static class PlannedBuffExample
{
    public static PrefabRecipe Declare() =>
        PrefabRecipe.DeclareRootForPlannedRemoval("example.harvest", "Harvest_Removable", -491593410, 2,
            root => root.SetComponent(new RootLifetime(90f, 2)));
}
