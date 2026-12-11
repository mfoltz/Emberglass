using Emberglass.API.Shared;

namespace Emberglass.CustomPrefabs;

// All callers, including VNetwork dispatch, run on the main thread.
internal static class PrefabOffers
{
    sealed class Connection(Action<CustomPrefabMirrorRecipePacket> send)
    {
        internal readonly Action<CustomPrefabMirrorRecipePacket> Send = send;
        internal readonly Dictionary<int, (string Offer, string Digest)> Pending = [];
        internal readonly HashSet<PrefabRecipe> Ready = [];
    }

    static readonly Dictionary<(string, string), PrefabRecipe> Recipes = [];
    static readonly Dictionary<int, PrefabRecipe> ByGuid = [];
    static readonly HashSet<PrefabRecipe> Registered = [];
    static readonly Dictionary<ulong, Connection> Connections = [];
    static bool closed;

    internal static PrefabRecipe Declare(string provider, string name, int source, int revision, BuffRootEdit edit = null, PrefabRootBuilder builder = null,
        CustomPrefabCleanupPolicy policy = CustomPrefabCleanupPolicy.Quarantine, StockRootPlan stock = null)
    {
        var server = builder?.ForWorld(PrefabEditTargets.Server);
        var client = builder?.ForWorld(PrefabEditTargets.Client);
        if (server?.Length == 0 && client?.Length == 0) throw new ArgumentException("Empty root recipe.");
        if (edit != null && (!float.IsFinite(edit.Duration) || !float.IsFinite(edit.FirstModifierValue) || !float.IsFinite(edit.SecondModifierValue)))
            throw new ArgumentException("Root edit values must be finite.", nameof(edit));
        if (source == 0 || revision <= 0) throw new ArgumentOutOfRangeException(source == 0 ? nameof(source) : nameof(revision));
        if (Recipes.TryGetValue((provider, name), out var existing))
        {
            if (existing.Revision == revision && existing.Registration.SourcePrefabGuid == source && existing.Edit == edit && existing.StockPlan?.PayloadDigest == stock?.PayloadDigest && existing.Registration.CleanupPolicy == policy &&
                SamePlan(existing.ServerPlan, server) && SamePlan(existing.ClientPlan, client)) return existing;
            throw new InvalidOperationException("Conflicting prefab recipe.");
        }
        if (closed) throw new InvalidOperationException("Declare recipes before server registration starts.");
        var definition = new CustomPrefabDefinition(provider, source, name, true, policy);
        var registration = CustomPrefabRegistration.Create(definition);
        if (CustomPrefabRegistry.ActiveRegistrations.Any(r => r.GeneratedPrefabGuid == registration.GeneratedPrefabGuid))
            throw new InvalidOperationException("Generated prefab GUID already registered.");
        var recipe = new PrefabRecipe(CustomPrefabRegistry.Register(definition), revision) { StockPlan = stock, Edit = edit, ServerPlan = server, ClientPlan = client };
        Recipes.Add((provider, name), recipe);
        ByGuid.Add(recipe.GeneratedPrefabGuid, recipe);
        return recipe;
    }

    static bool SamePlan(RootOperation[] left, RootOperation[] right) =>
        left == null || right == null ? left == right : RootRecipeWire.Encode(left).AsSpan().SequenceEqual(RootRecipeWire.Encode(right));

    internal static void CloseDeclarations() => closed = true;
    internal static PrefabRecipe Find(int id) => ByGuid.GetValueOrDefault(id);
    internal static bool Owns(int id) => ByGuid.ContainsKey(id);
    internal static void ServerRegistered(int id)
    {
        if (!ByGuid.TryGetValue(id, out var recipe) || (recipe.Edit != null && recipe.RegisteredValues == null) || ((recipe.ClientPlan != null || recipe.StockPlan != null) && recipe.ExpectedClientDigest == null) || !Registered.Add(recipe)) return;
        foreach (var connection in Connections.Values) Offer(connection, recipe);
    }

    internal static void Connected(ulong player, Action<CustomPrefabMirrorRecipePacket> send)
    {
        var connection = new Connection(send);
        Connections[player] = connection;
        foreach (var recipe in Registered) Offer(connection, recipe);
    }

    static void Offer(Connection connection, PrefabRecipe recipe)
    {
        var packet = CustomPrefabMirrorCoordinator.CreateRecipePacket(recipe.Registration);
        packet.BuffRootV1 = recipe.ClientPlan == null ? recipe.RegisteredValues?.Encode() : RootRecipeWire.Encode(recipe.ClientPlan);
        if (recipe.ClientPlan != null) packet.RootFormat = packet.BuffRootV1[1];
        if (recipe.StockPlan != null)
        {
            packet.RootFormat = recipe.StockPlan.HasPresence ? (byte)5 : (byte)4;
            packet.StockStateDigest = recipe.ExpectedClientDigest;
            packet.StockDigest = recipe.StockPlan.PayloadDigest;
            packet.BuffRootV1 = StockRootPlan.Encode(recipe.StockPlan.Rows);
        }
        packet.Revision = recipe.Revision;
        packet.OfferId = Guid.NewGuid().ToString("N");
        connection.Pending.Add(recipe.GeneratedPrefabGuid, (packet.OfferId, recipe.ExpectedClientDigest ?? recipe.RegisteredValues?.Digest()));
        connection.Send(packet);
    }

    internal static bool Acknowledge(ulong player, CustomPrefabMirrorAckPacket ack)
    {
        if (!Connections.TryGetValue(player, out var connection)
            || !ByGuid.TryGetValue(ack.GeneratedPrefabGuid, out var recipe)
            || ack.ProviderId != recipe.Registration.ProviderId || ack.Revision != recipe.Revision
            || !connection.Pending.TryGetValue(ack.GeneratedPrefabGuid, out var expected)
            || ack.OfferId != expected.Offer) return false;
        connection.Pending.Remove(ack.GeneratedPrefabGuid);
        if (!ack.Succeeded || ack.RootDigest != expected.Digest || !connection.Ready.Add(recipe)) return false;
        recipe.NotifyReady(player);
        return true;
    }

    internal static bool IsReady(PrefabRecipe recipe, ulong player)
        => Connections.TryGetValue(player, out var c) && c.Ready.Contains(recipe);

    internal static void Disconnected(ulong player) => Connections.Remove(player);
    internal static void Reset()
    {
        foreach (var recipe in Recipes.Values) CustomPrefabRegistry.ForgetPlainClone(recipe.GeneratedPrefabGuid);
        Connections.Clear();
        Registered.Clear();
        Recipes.Clear();
        ByGuid.Clear();
        closed = false;
    }
}
