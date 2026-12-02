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
    CustomPrefabCleanupPolicy CleanupPolicy);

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
                || entries.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("Manifest must contain an Entries array.");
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
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            reason = $"manifest load blocked; path={_manifestPath}, error={ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    public CustomPrefabManifest Load()
    {
        try
        {
            if (!File.Exists(_manifestPath))
            {
                return new();
            }

            string json = File.ReadAllText(_manifestPath);
            return JsonSerializer.Deserialize<CustomPrefabManifest>(json, JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void RecordRegistration(CustomPrefabRegistration registration)
    {
        CustomPrefabManifest manifest = Load();
        CustomPrefabManifestEntry entry = new(
            registration.ProviderId,
            registration.SourcePrefabGuid,
            registration.GeneratedPrefabGuid,
            registration.GeneratedAssetGuid,
            registration.GeneratedAssetName,
            registration.ClientSyncRequired,
            registration.CleanupPolicy);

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
        File.WriteAllText(_manifestPath, json);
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
