#nullable enable

using System.Security.Cryptography;
using System.Text;

namespace Emberglass.CustomPrefabs;

// Both the supervisor and ordinary plugin read the same bounded BepInEx config snapshot.
internal readonly record struct ManagedPrefabConfig(string Profile, string Digest, RemovalSavePin? RemovalInput = null, string? Consumer = null)
{
    internal const string ConsumerRemoval = "stone-consumer-v1-remove";
    internal const string ConsumerMigration = "stone-consumer-v1-migrate";
    internal const string Off = "off";
    internal const string FileName = "io.zfolmt.Emberglass.cfg";
    private const string Section = "ManagedPrefabs";
    private const int MaxBytes = 16384;

    internal static ManagedPrefabConfig? ReadEnabled(string path)
    {
        ManagedPrefabConfig config;
        try { config = Read(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        return config.Profile == Off ? null : config;
    }

    internal static ManagedPrefabConfig Read(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxBytes) throw new InvalidDataException("managed-prefab-config-size");
        var bytes = new byte[checked((int)stream.Length)];
        for (int offset = 0; offset < bytes.Length;)
        {
            int count = stream.Read(bytes, offset, bytes.Length - offset);
            if (count == 0) throw new InvalidDataException("managed-prefab-config-drift");
            offset += count;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("managed-prefab-config-drift");
        return Parse(bytes);
    }

    internal static ManagedPrefabConfig Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("managed-prefab-config-size");
        string text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        if (text.Contains('\0')) throw new InvalidDataException("managed-prefab-config-encoding");
        bool inSection = false, seenSection = false;
        string? profile = null, hash = null, length = null, consumer = null;
        using var lines = new StringReader(text);
        while (lines.ReadLine() is { } source)
        {
            string line = source.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] == '[')
            {
                if (!line.EndsWith(']'))
                {
                    if (inSection || line.Contains(Section, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("managed-prefab-section");
                    inSection = false;
                    continue;
                }
                string name = line[1..^1];
                inSection = string.Equals(name.Trim(), Section, StringComparison.OrdinalIgnoreCase);
                if (inSection && (seenSection || name != Section))
                    throw new InvalidDataException("managed-prefab-section");
                seenSection |= inSection;
                continue;
            }
            if (!inSection) continue;
            int equals = line.IndexOf('=');
            if (equals < 0) throw new InvalidDataException("managed-prefab-profile");
            string key = line[..equals].Trim();
            string value = line[(equals + 1)..].Trim();
            if (key == "TargetConsumer" && consumer == null) { consumer = value; continue; }
            if (key == "RemovalSaveSHA256" && hash == null) { hash = value; continue; }
            if (key == "RemovalSaveLength" && length == null) { length = value; continue; }
            if (key != "Profile" || profile != null)
                throw new InvalidDataException("managed-prefab-profile");
            profile = value;
            if (profile.Length is 0 or > 32 || profile.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
                throw new InvalidDataException("managed-prefab-profile");
        }
        RemovalSavePin? pin = hash == null && length == null ? null : RemovalSavePin.Parse(hash, length);
        bool consumerPlay = profile == "stone-consumer-v1", consumerRemove = profile == ConsumerRemoval;
        if (consumerPlay || consumerRemove || profile == ConsumerMigration)
        {
            if (consumer != "io.zfolmt.stone-consumer" || consumerRemove != (pin != null))
                throw new InvalidDataException("Set TargetConsumer to the installed declaration owner. Planned removal requires both verified backup pins.");
        }
        else if (consumer != null || pin != null)
            throw new InvalidDataException("Consumer settings and removal pins require an explicit consumer profile.");
        return new(profile ?? Off, Convert.ToHexString(SHA256.HashData(bytes)), pin, consumer);
    }
}
