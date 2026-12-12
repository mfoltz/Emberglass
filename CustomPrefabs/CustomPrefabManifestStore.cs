using BepInEx;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Emberglass.CustomPrefabs;

internal sealed record CustomPrefabManifestEntry(
    string ProviderId,
    int SourcePrefabGuid,
    int GeneratedPrefabGuid,
    string GeneratedAssetGuid,
    string GeneratedAssetName,
    bool ClientSyncRequired,
    CustomPrefabCleanupPolicy CleanupPolicy)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RetainedRootRecipe PlannedRecipe { get; init; }
}

internal sealed class CustomPrefabManifest
{
    public List<CustomPrefabManifestEntry> Entries { get; set; } = [];
}

internal sealed class CustomPrefabManifestStore
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static CustomPrefabManifestStore Default { get; } = new(
        Path.Combine(GetDefaultConfigPath(), MyPluginInfo.PLUGIN_NAME, "CustomPrefabs.json"));

    readonly string _manifestPath;

    public CustomPrefabManifestStore(string manifestPath)
    {
        if (string.IsNullOrWhiteSpace(manifestPath))
        {
            throw new ArgumentException("Manifest path is required.", nameof(manifestPath));
        }

        _manifestPath = manifestPath;
    }

    public bool TryLoad(out CustomPrefabManifest manifest, out string reason)
    {
        manifest = null;
        try
        {
            string json = File.ReadAllText(_manifestPath);
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(nameof(CustomPrefabManifest.Entries), out JsonElement entries)
                || entries.ValueKind != JsonValueKind.Array
                || document.RootElement.EnumerateObject().Count(p => p.NameEquals(nameof(CustomPrefabManifest.Entries))) != 1)
            {
                throw new JsonException("Manifest must contain an Entries array.");
            }

            foreach (JsonElement item in entries.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new JsonException("Expected a manifest entry object.");

                HashSet<string> fields = new(StringComparer.Ordinal);
                foreach (JsonProperty field in item.EnumerateObject())
                    if (!fields.Add(field.Name))
                        throw new JsonException($"Duplicate manifest field {field.Name}.");

                if (!fields.Contains(nameof(CustomPrefabManifestEntry.CleanupPolicy))
                    || !fields.Contains(nameof(CustomPrefabManifestEntry.SourcePrefabGuid))
                    || !fields.Contains(nameof(CustomPrefabManifestEntry.ClientSyncRequired)))
                    throw new JsonException("Missing required manifest identity or policy field.");
            }

            CustomPrefabManifest loaded = JsonSerializer.Deserialize<CustomPrefabManifest>(json, JsonOptions);
            if (loaded?.Entries == null || loaded.Entries.Any(entry => entry == null))
            {
                throw new JsonException("Manifest and its entries must not be null.");
            }

            HashSet<int> generatedIds = [];
            foreach (CustomPrefabManifestEntry entry in loaded.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.ProviderId)
                    || string.IsNullOrWhiteSpace(entry.GeneratedAssetName)
                    || !Guid.TryParseExact(entry.GeneratedAssetGuid, "N", out _)
                    || !Enum.IsDefined(typeof(CustomPrefabCleanupPolicy), entry.CleanupPolicy)
                    || !generatedIds.Add(entry.GeneratedPrefabGuid))
                {
                    throw new JsonException("Manifest contains an invalid or duplicate cleanup identity.");
                }

                RetainedRootRecipe.ValidateEntry(entry);
                CustomPrefabIds expected = CustomPrefabIds.Create(entry.ProviderId, entry.SourcePrefabGuid, entry.GeneratedAssetName);
                if (entry.GeneratedPrefabGuid != expected.GeneratedPrefabGuid
                    || !string.Equals(entry.GeneratedAssetGuid, expected.GeneratedAssetGuid, StringComparison.OrdinalIgnoreCase))
                {
                    throw new JsonException("Manifest cleanup identity does not match deterministic Emberglass ids.");
                }
            }

            manifest = loaded;
            reason = "loaded";
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            manifest = new();
            reason = "missing";
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            reason = $"manifest load blocked; path={_manifestPath}, error={ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    public CustomPrefabManifest Load()
    {
        if (!TryLoad(out CustomPrefabManifest manifest, out string reason))
            throw new InvalidDataException(reason);
        return manifest;
    }

    public void RecordRegistration(CustomPrefabRegistration registration)
    {
        CustomPrefabManifest manifest = Load();
        OwnedPrefabStartup.ValidateManifest(manifest, requireAuthors: true);
        CustomPrefabManifestEntry entry = new(
            registration.ProviderId,
            registration.SourcePrefabGuid,
            registration.GeneratedPrefabGuid,
            registration.GeneratedAssetGuid,
            registration.GeneratedAssetName,
            registration.ClientSyncRequired,
            registration.CleanupPolicy);

        if (registration.CleanupPolicy == CustomPrefabCleanupPolicy.PlannedRemoval)
        {
            var author = PrefabOffers.Find(registration.GeneratedPrefabGuid);
            if (author?.Registration != registration) throw new InvalidDataException("Missing planned-removal author.");
            entry = entry with { PlannedRecipe = RetainedRootRecipe.Create(author) };
        }
        if (OwnedPrefabStartup.IsRetired(entry))
            throw new InvalidDataException("Reserved legacy prefab identity.");
        var prior = manifest.Entries.SingleOrDefault(row => row.GeneratedPrefabGuid == entry.GeneratedPrefabGuid);
        if (prior != null && (prior.PlannedRecipe != null || entry.PlannedRecipe != null) && prior != entry)
            throw new InvalidDataException("Conflicting retained removal declaration. Preserve the original and use a new recipe identity.");
        manifest.Entries.RemoveAll(existing => existing.GeneratedPrefabGuid == registration.GeneratedPrefabGuid);
        manifest.Entries.Add(entry);
        Save(manifest);
    }

    public void Save(CustomPrefabManifest manifest)
    {
        string directory = Path.GetDirectoryName(_manifestPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(manifest, JsonOptions);
        string temporary = _manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, json);
            File.Move(temporary, _manifestPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    static string GetDefaultConfigPath()
    {
        try
        {
            string configPath = Paths.ConfigPath;
            return string.IsNullOrWhiteSpace(configPath)
                ? Path.GetTempPath()
                : configPath;
        }
        catch (Exception ex) when (ex is FileNotFoundException or TypeLoadException)
        {
            return Path.GetTempPath();
        }
    }
}
