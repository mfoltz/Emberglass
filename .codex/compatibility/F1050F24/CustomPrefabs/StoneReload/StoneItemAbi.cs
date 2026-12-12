#nullable enable

using System.Runtime.InteropServices;
using ProjectM;
using Stunlock.Core;
using Unity.Collections;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static unsafe class StoneItemAbi
{
    private const int ManagedBytes = 44;
    internal const int NativeBytes = 48;

    // The pinned IL2CPP lookup writes the tail padding even on a miss.
    [StructLayout(LayoutKind.Explicit, Size = NativeBytes)]
    internal struct Buffer
    {
        [FieldOffset(0)] internal ItemData Value;
    }

    internal static void RequireLayout()
    {
        Probe.Require(sizeof(ItemData) == ManagedBytes && sizeof(Buffer) == NativeBytes, "stone-item-layout");
    }

    internal static bool TryLookup(NativeParallelHashMap<PrefabGUID, ItemData> map, PrefabGUID key, out ItemData value)
    {
        Buffer row = default;
        bool found = map.TryGetValue(key, out row.Value);
        value = row.Value;
        return found;
    }

    internal static void Encode(in ItemData value, out Buffer row)
    {
        row = default;
        row.Value = value;
    }

}
