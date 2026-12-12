#nullable enable

namespace Emberglass.CustomPrefabs;

internal sealed partial record ManagedPrefabProvider(
    Action<ManagedPrefabConfig> ArmServer, Action ArmClient)
{
    private static readonly Dictionary<string, ManagedPrefabProvider> Providers = BuiltIns();

    private static Dictionary<string, ManagedPrefabProvider> BuiltIns()
    {
        var providers = new Dictionary<string, ManagedPrefabProvider>(StringComparer.Ordinal);
        RegisterBuiltIns(providers);
        return providers;
    }

    static partial void RegisterBuiltIns(Dictionary<string, ManagedPrefabProvider> providers);

    internal static bool Supports(string profile) => Providers.ContainsKey(profile);

    internal static ManagedPrefabProvider Require(string profile) =>
        Providers.TryGetValue(profile, out var provider) ? provider :
            throw new InvalidDataException($"Required prefab provider '{profile}' is missing from this Emberglass installation");
}
