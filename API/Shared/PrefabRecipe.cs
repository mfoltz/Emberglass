using Emberglass.CustomPrefabs;

namespace Emberglass.API.Shared;

/// <summary>Set the lifetime duration and replace one inherited stat modifier with two ordered copies.</summary>
public sealed record BuffRootEdit(float Duration, float FirstModifierValue, float SecondModifierValue);

/// <summary>Experimental server API for a stock clone. Declare during plugin Load on the main thread.</summary>
public sealed class PrefabRecipe
{
    internal PrefabRecipe(CustomPrefabRegistration registration, int revision)
    {
        Registration = registration;
        Revision = revision;
    }

    internal CustomPrefabRegistration Registration { get; }
    internal RootOperation[] ServerPlan { get; init; }
    internal RootOperation[] ClientPlan { get; init; }
    internal string ExpectedClientDigest { get; set; }

    public static PrefabRecipe DeclareRoot(string providerId, string name, int stockPrefabGuid, int revision,
        Action<PrefabRootBuilder> configure)
    {
        return DeclareRoot(providerId, name, stockPrefabGuid, revision, configure, CustomPrefabCleanupPolicy.Quarantine);
    }

    public static PrefabRecipe DeclareRootForPlannedRemoval(string providerId, string name, int stockPrefabGuid,
        int revision, Action<PrefabRootBuilder> configure) =>
        DeclareRoot(providerId, name, stockPrefabGuid, revision, configure, CustomPrefabCleanupPolicy.PlannedRemoval);

    static PrefabRecipe DeclareRoot(string providerId, string name, int stockPrefabGuid, int revision,
        Action<PrefabRootBuilder> configure, CustomPrefabCleanupPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PrefabRootBuilder();
        configure(builder);
        return PrefabOffers.Declare(providerId, name, stockPrefabGuid, revision, builder: builder, policy: policy);
    }

    internal StockRootPlan StockPlan { get; init; }
    public static PrefabRecipe DeclareStockRoot(string provider, string name, int source, int revision, Action<StockRootBuilder> configure)
    {
        var builder = new StockRootBuilder();
        configure(builder);
        var stock = StockRootPlan.Decode(StockRootPlan.Encode(builder.Rows));
        return PrefabOffers.Declare(provider, name, source, revision, stock: stock);
    }

    internal BuffRootEdit Edit { get; init; }
    internal BuffRootValues RegisteredValues { get; set; }
    public int GeneratedPrefabGuid => Registration.GeneratedPrefabGuid;
    public int Revision { get; }
    public event Action<ulong> ClientReady;

    public bool IsReady(ulong platformId) => PrefabOffers.IsReady(this, platformId);
    internal void NotifyReady(ulong platformId) => ClientReady?.Invoke(platformId);

    public static PrefabRecipe Declare(string providerId, string name, int stockPrefabGuid, int revision)
        => PrefabOffers.Declare(providerId, name, stockPrefabGuid, revision);

    public static PrefabRecipe Declare(string providerId, string name, int stockPrefabGuid, int revision, BuffRootEdit edit)
        => PrefabOffers.Declare(providerId, name, stockPrefabGuid, revision, edit ?? throw new ArgumentNullException(nameof(edit)));
}
