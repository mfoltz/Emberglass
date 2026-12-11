#nullable enable
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using ProjectM;
using Unity.Collections;
using Unity.Entities;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private static string ReadStockSelection(LoadPersistenceSystemV2 loader, StoneBudget.Credit credit)
    {
        ServerRuntimeSettings layout = default;
        Probe.Require(HasDelayScalarLayout()
            && MatchesScalar(ref layout, in layout.SaveDirectoryPath, 4, 512)
            && MatchesScalar(ref layout, in layout.SaveToLoad.value, 518, 512), "stone-save-selection-layout");
        var query = credit.Read(() => loader.__query_1555833558_1);
        var settings = credit.Read(() => query.GetSingleton<ServerRuntimeSettings>());
        Probe.Require(settings.SaveToLoad.hasValue, "stone-save-selection-missing");
        return StockSaveSelection.Resolve(Decode(ref settings.SaveDirectoryPath), Decode(ref settings.SaveToLoad.value));
    }

    private static string Decode(ref FixedString512Bytes field) =>
        StockSaveSelection.Decode(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref field, 1)));
}

internal static class StockSaveSelection
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static string Decode(ReadOnlySpan<byte> field)
    {
        Probe.Require(field.Length == 512, "stone-save-field-width");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(field);
        Probe.Require(length is > 0 and <= 509 && field[2 + length] == 0, "stone-save-field-length");
        string value = StrictUtf8.GetString(field.Slice(2, length));
        Probe.Require(!value.Contains('\0'), "stone-save-field-nul");
        return value;
    }

    internal static string Resolve(string directory, string selection)
    {
        Probe.Require(Path.IsPathFullyQualified(directory), "stone-save-directory");
        string path = Path.Combine(directory, selection);
        string leaf = Path.GetFileName(path);
        Probe.Require(leaf.Length > 0 && leaf.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && path.Length <= 1024 && Path.GetFullPath(path) == path
            && string.Equals(Path.GetDirectoryName(path), Path.TrimEndingDirectorySeparator(directory),
                StringComparison.OrdinalIgnoreCase), "stone-save-outside-directory");
        return path;
    }
}
