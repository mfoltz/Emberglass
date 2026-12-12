using Emberglass.API.Shared;
using System.Security.Cryptography;
using System.Text;

namespace Emberglass.CustomPrefabs;

internal sealed record RetainedRootRecipe(int Revision, string CoreBuild, string ServerPlan, string ClientPlan, string Digest)
{
    internal static RetainedRootRecipe Create(PrefabRecipe recipe)
    {
        var record = new RetainedRootRecipe(recipe.Revision, typeof(Plugin).Module.ModuleVersionId.ToString("N"),
            Convert.ToBase64String(RootRecipeWire.Encode(recipe.ServerPlan)),
            Convert.ToBase64String(RootRecipeWire.Encode(recipe.ClientPlan)), "");
        return record with { Digest = record.Compute(recipe.Registration.ProviderId, recipe.GeneratedPrefabGuid) };
    }

    string Compute(string provider, int generated)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("Emberglass.PlannedRoot.v1");
        writer.Write(provider);
        writer.Write(generated);
        writer.Write(Revision);
        writer.Write(CoreBuild);
        writer.Write(ServerPlan);
        writer.Write(ClientPlan);
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }

    internal static void ValidateEntry(CustomPrefabManifestEntry entry)
    {
        var recipe = entry.PlannedRecipe;
        if (entry.CleanupPolicy != CustomPrefabCleanupPolicy.PlannedRemoval)
        {
            if (recipe != null) throw new InvalidDataException("Unexpected removal declaration.");
            return;
        }
        if (recipe == null || recipe.Revision <= 0 || !Guid.TryParseExact(recipe.CoreBuild, "N", out _)
            || !ValidPlan(recipe.ServerPlan) || !ValidPlan(recipe.ClientPlan)
            || recipe.Digest != recipe.Compute(entry.ProviderId, entry.GeneratedPrefabGuid))
            throw new InvalidDataException("Invalid retained root declaration.");
    }

    static bool ValidPlan(string encoded)
    {
        if (encoded == null || encoded.Length > 1368) return false;
        Span<byte> bytes = stackalloc byte[1024];
        return Convert.TryFromBase64String(encoded, bytes, out int count)
            && Convert.ToBase64String(bytes[..count]) == encoded && RootRecipeWire.TryDecode(bytes[..count].ToArray(), out _);
    }

    internal static CustomPrefabManifestEntry SelectBuffForRemoval(IEnumerable<CustomPrefabManifestEntry> entries,
        string digest, Func<CustomPrefabManifestEntry, bool> providerPresent, string plugins, string core)
    {
        var entry = entries.Single(e => e.CleanupPolicy == CustomPrefabCleanupPolicy.PlannedRemoval &&
            e.PlannedRecipe?.Revision == 2 && e.PlannedRecipe.Digest == digest);
        VerifyRemovalEligibility(entry, providerPresent(entry), plugins, core);
        return entry;
    }

    internal static void VerifyRemovalEligibility(CustomPrefabManifestEntry entry, bool providerLoaded,
        string pluginDirectory, string corePath)
    {
        ValidateEntry(entry);
        if (entry.PlannedRecipe?.CoreBuild != typeof(Plugin).Module.ModuleVersionId.ToString("N") || providerLoaded)
            throw new InvalidDataException("Removal requires the declaring build and an absent provider.");
        RetainedConsumer.VerifyInstallation(pluginDirectory, corePath, null);
    }
}
