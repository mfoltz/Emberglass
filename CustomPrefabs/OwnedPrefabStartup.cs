using BepInEx;
using System.Text;

namespace Emberglass.CustomPrefabs;

internal static class OwnedPrefabStartup
{
    // The chainloader can continue after a plugin exception. Refuse before installing
    // any hooks, binding settings or giving stock persistence a chance to open the save.
    internal static void CheckBeforeLoad()
    {
        try
        {
            string process = Path.GetFileName(Environment.ProcessPath);
            bool server = string.Equals(process, "VRisingServer.exe", StringComparison.OrdinalIgnoreCase);
            if (server || string.Equals(process, "VRising.exe", StringComparison.OrdinalIgnoreCase))
                ValidateProfile(Paths.ConfigPath, server);
        }
        catch (Exception error) { Refuse(error); }
    }

    // Authors declare during Load. Check their complete plans only once plugins have
    // loaded, before injecting server systems, and again on the cleanup snapshot.
    internal static CustomPrefabManifest CheckBeforeWorld()
    {
        try { return ValidateProfile(Paths.ConfigPath, server: true, requireAuthors: true); }
        catch (Exception error) { Refuse(error); throw; }
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    static void Refuse(Exception error)
    {
        try
        {
            Plugin.Logger.LogFatal($"Prefab startup refused ({error.Message}). Preserve the save and declarations. Restore the matching core, consumer and profile from backup.");
        }
        finally { ProtectedStartupProcess.Refuse(); }
    }

    internal static CustomPrefabManifest ValidateProfile(string config, bool server, bool requireAuthors = false)
    {
        if (string.IsNullOrWhiteSpace(config)) throw new InvalidDataException("Missing config path.");
        CheckConfig(Path.Combine(config, "io.zfolmt.Emberglass.cfg"));
        if (!server) return new();

        string declaration = Path.Combine(config, "Emberglass.StoneConsumer.declaration");
        foreach (string path in new[] { declaration, declaration + ".pending", declaration + ".pre-migration" })
        {
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            throw new InvalidDataException("Retained private prefab declaration or rollback file.");
        }
        var store = new CustomPrefabManifestStore(Path.Combine(config, MyPluginInfo.PLUGIN_NAME, "CustomPrefabs.json"));
        var manifest = store.Load();
        ValidateManifest(manifest, requireAuthors);
        return manifest;
    }

    static void CheckConfig(string path)
    {
        byte[] bytes;
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > 16384) throw new InvalidDataException("Oversized prefab config.");
            bytes = new byte[checked((int)file.Length)];
            for (int offset = 0; offset < bytes.Length;)
            {
                int read = file.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new InvalidDataException("Prefab config changed.");
                offset += read;
            }
            if (file.ReadByte() != -1) throw new InvalidDataException("Prefab config changed.");
        }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }

        string text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        if (text.Contains('\0')) throw new InvalidDataException("Invalid config encoding.");
        const string managed = "ManagedPrefabs", uninstall = "DisposableBuffUninstall";
        HashSet<string> seen = new(StringComparer.Ordinal);
        string section = null;
        using var lines = new StringReader(text);
        while (lines.ReadLine() is { } source)
        {
            string line = source.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                if (!line.EndsWith(']') && (section != null || line.Contains(managed, StringComparison.OrdinalIgnoreCase)
                    || line.Contains(uninstall, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Malformed legacy profile.");
                section = line.Trim('[', ']').Trim();
                if (!section.Equals(managed, StringComparison.OrdinalIgnoreCase) &&
                    !section.Equals(uninstall, StringComparison.OrdinalIgnoreCase))
                    section = null;
                else if (section is not (managed or uninstall) || line != "[" + section + "]" || !seen.Add(section))
                    throw new InvalidDataException("Ambiguous legacy profile.");
                continue;
            }
            if (section == null) continue;
            int equals = line.IndexOf('=');
            if (equals < 1) throw new InvalidDataException("Malformed legacy setting.");
            string key = line[..equals].Trim(), value = line[(equals + 1)..].Trim();
            if (!seen.Add(section + "." + key) || !(section == managed && key == "Profile" && value == "off"
                || section == uninstall && (key == "Enabled" && bool.TryParse(value, out bool enabled) && !enabled
                    || key == "Revision2Digest" && value.Length == 0)))
                throw new InvalidDataException("Unsupported or conflicting private prefab settings.");
        }
    }

    // Reserve retired identities even if the policy was changed to Destroy.
    internal static bool IsRetired(CustomPrefabManifestEntry entry) =>
        entry.ProviderId.Equals("emberglass.proof.blood-rage", StringComparison.OrdinalIgnoreCase)
        || entry.ProviderId.Equals("emberglass.stone.server-check", StringComparison.OrdinalIgnoreCase)
        || entry.GeneratedPrefabGuid is -1754501867 or 1998374623 or -1142903639 or 1190637056
        || string.Equals(entry.GeneratedAssetGuid, "5cd8d174c6436ec29e6b4b88d829aa3b", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entry.GeneratedAssetGuid, "a22e7f2ba6c6ca8a6145e413dcb3312c", StringComparison.OrdinalIgnoreCase);

    internal static void ValidateManifest(CustomPrefabManifest manifest, bool requireAuthors)
    {
        foreach (var entry in manifest.Entries)
        {
            if (IsRetired(entry))
                throw new InvalidDataException($"Retired prefab enrollment {entry.GeneratedPrefabGuid}.");
            var retained = entry.PlannedRecipe;
            if (retained != null && retained.CoreBuild != typeof(Plugin).Module.ModuleVersionId.ToString("N"))
                throw new InvalidDataException("Retained prefab requires its declaring core.");
            if (!requireAuthors) continue;
            var author = PrefabOffers.Find(entry.GeneratedPrefabGuid);
            if (retained == null)
            {
                if (author?.Registration.CleanupPolicy == CustomPrefabCleanupPolicy.PlannedRemoval)
                    throw new InvalidDataException("Existing prefab cannot be enrolled for removal.");
                continue;
            }
            if (author == null || author.Registration.CleanupPolicy != CustomPrefabCleanupPolicy.PlannedRemoval
                || author.Registration.ProviderId != entry.ProviderId || author.Registration.SourcePrefabGuid != entry.SourcePrefabGuid
                || author.Registration.GeneratedAssetName != entry.GeneratedAssetName || !entry.ClientSyncRequired
                || RetainedRootRecipe.Create(author) != retained)
                throw new InvalidDataException("Missing or conflicting retained prefab author.");
        }
    }
}
