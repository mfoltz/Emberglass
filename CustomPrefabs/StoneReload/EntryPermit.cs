#nullable enable

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed class EntryPermit(uint ownerThread)
{
    private int used;

    internal bool TryConsume(uint thread, nint receiver, nint job, int allocator, nint firstMap, nint secondMap)
        => ownerThread != 0 && thread == ownerThread && receiver != 0 && job != 0 && allocator == 3
            && firstMap != 0 && secondMap != 0 && firstMap != secondMap
            && Interlocked.CompareExchange(ref used, 1, 0) == 0;
}
