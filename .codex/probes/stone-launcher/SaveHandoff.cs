#nullable enable

using System.Globalization;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class SaveHandoff
{
    internal static bool Physical(string path)
    {
        for (FileSystemInfo? item = File.Exists(path) ? new FileInfo(path) : new DirectoryInfo(path);
             item != null; item = item is FileInfo file ? file.Directory : ((DirectoryInfo)item).Parent)
            if (!item.Exists || (item.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
        return true;
    }

    private static bool Pinned(string path, string hash, long length)
        => File.Exists(path) && Physical(path) && new FileInfo(path).Length == length && Probe.Hash(path) == hash;

    internal static bool ValidSlot(string slot, string save, string hash, long length)
    {
        string settings = Path.Combine(slot, StockSettings.Name);
        if (save != Path.Combine(slot, "AutoSave_0.save.gz") || !Physical(slot) || !Pinned(save, hash, length)
            || !Pinned(settings, StockSettings.Digest, StockSettings.Length)) return false;
        foreach (string path in Directory.EnumerateFileSystemEntries(slot))
        {
            if (path == save || path == settings) continue;
            if (!Physical(path)) return false;
            switch (Path.GetFileName(path))
            {
                case ".TEMP":
                    if (!Directory.Exists(path) || Directory.EnumerateFileSystemEntries(path).Any()) return false;
                    break;
                case "SessionId.json":
                    if (!File.Exists(path) || new FileInfo(path).Length != 36
                        || !Guid.TryParseExact(File.ReadAllText(path), "D", out _)) return false;
                    break;
                case "StartDate.json":
                    if (!File.Exists(path) || new FileInfo(path).Length != 10
                        || !DateTime.TryParseExact(File.ReadAllText(path), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                        && !DateTime.TryParseExact(File.ReadAllText(path), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                        return false;
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

}
