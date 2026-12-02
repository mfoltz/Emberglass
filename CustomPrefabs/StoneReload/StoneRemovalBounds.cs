namespace Emberglass.CustomPrefabs.StoneReload;

internal static class StoneRemovalBounds
{
    internal static void RequireLength(int length) =>
        Probe.Require(length == 35, "stone-removal-slot-count");
}
