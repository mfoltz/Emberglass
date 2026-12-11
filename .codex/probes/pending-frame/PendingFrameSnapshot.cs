using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace Emberglass.API.Client;

// Single Unity-thread writer. The first word tracks the current frame.
// A separate commit word publishes one immutable character/owner pair per assignment.
internal static class PendingFrameSnapshot
{
    internal const byte NoFrame = 1, Entered = 2, EndedDuringDrain = 3, Retired = 4, NotClient = 5;
    internal const int ResultBase = 16;
    private const int Marker = 0x51000000;
    private static MemoryMappedFile mapping;
    private static MemoryMappedViewAccessor view;
    private static int count;
    private static bool hasOwnerPair;
    private const int MappingBytes = 24;

    internal static void Begin(ulong world, int assignment, int index, int version)
    {
        Close();
        if (!OperatingSystem.IsWindows()) return;
        string name = FormattableString.Invariant($"Local\\Emberglass.PendingFrame.v2.{Environment.ProcessId}.{world}.{assignment}.{index}.{version}");
        try
        {
            mapping = MemoryMappedFile.CreateNew(name, MappingBytes, MemoryMappedFileAccess.ReadWrite);
            view = mapping.CreateViewAccessor(0, MappingBytes, MemoryMappedFileAccess.ReadWrite);
            count = 0;
            hasOwnerPair = false;
            Publish(NoFrame);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Close();
        }
    }

    internal static void RecordOwnerMismatch(int characterIndex, int characterVersion, int ownerIndex, int ownerVersion)
    {
        if (view == null || hasOwnerPair) return;
        view.Write(8, characterIndex);
        view.Write(12, characterVersion);
        view.Write(16, ownerIndex);
        view.Write(20, ownerVersion);
        Thread.MemoryBarrier();
        view.Write(4, 1);
        hasOwnerPair = true;
    }

    internal static void Enter()
    {
        if (view == null) return;
        count = Math.Min(count + 1, ushort.MaxValue);
        Publish(Entered);
    }

    internal static void Publish(byte state)
    {
        view?.Write(0, Marker | (count << 8) | state);
    }

    internal static void Close()
    {
        view?.Write(4, 2);
        Publish(Retired);
        view?.Dispose();
        mapping?.Dispose();
        view = null;
        mapping = null;
    }
}
