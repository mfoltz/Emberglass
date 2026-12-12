#nullable enable
using System.Diagnostics;
using System.Security.Cryptography;
using Emberglass.API.Shared;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private const ulong RemovalPlatform = 76561198004949073;
    private static RemovalSavePin? removalInput;
    private static bool removalMode;
    private static SavedStoneOwner? savedRemovalOwner;
    private static int removalStarted;
    private static bool WithinRemovalWindow(Stopwatch elapsed) => elapsed.Elapsed < TimeSpan.FromMinutes(5);

    private static void ValidateRemovalPath(string path)
    {
        var file = new FileInfo(path);
        Probe.Require(file.Directory?.Name == "Stone1Removal" && file.Directory.Parent?.Name == "v4"
            && file.Directory.Parent.Parent?.Name == "Saves", "stone-removal-disposable-slot");
        for (DirectoryInfo? dir = file.Directory; dir != null; dir = dir.Parent)
            Probe.Require(!dir.Attributes.HasFlag(FileAttributes.ReparsePoint), "stone-removal-redirect");
        Probe.Require(!file.Attributes.HasFlag(FileAttributes.ReparsePoint), "stone-removal-redirect");
    }

    // Observe only complete new lines from this process's stock log after genuine loader return.
    private static void WaitForStockStartup(StoneBudget.Credit credit, SavedStoneOwner owner)
    {
        string path = credit.Read(() => UnityEngine.Application.consoleLogPath);
        Probe.Require(Path.IsPathFullyQualified(path), "stone-removal-stock-log");
        var log = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            long start = log.Seek(0, SeekOrigin.End);
            bool boundary = start == 0;
            if (!boundary)
            {
                log.Position = start - 1;
                boundary = log.ReadByte() == 10;
            }
            _ = WaitForStockStartupAsync(log, start, boundary, owner);
        }
        catch { log.Dispose(); throw; }
    }

    private static async Task WaitForStockStartupAsync(FileStream log, long start, bool boundary, SavedStoneOwner owner)
    {
        var elapsed = Stopwatch.StartNew();
        try
        {
            using (log)
            {
                byte[] line = new byte[4096], chunk = new byte[4096];
                int used = 0;
                for (int i = 0; i < 599 && WithinRemovalWindow(elapsed); i++)
                {
                    await Task.Delay(500).ConfigureAwait(false);
                    _ = Budget.Begin(StoneWork.InventoryWait);
                    long end = log.Length;
                    Probe.Require(end >= log.Position && end - start <= 1024 * 1024, "stone-removal-log-bound");
                    while (log.Position < end)
                    {
                        int read = log.Read(chunk, 0, (int)Math.Min(chunk.Length, end - log.Position));
                        Probe.Require(read > 0, "stone-removal-log-truncated");
                        for (int j = 0; j < read; j++)
                        {
                            byte ch = chunk[j];
                            if (ch != 10)
                            {
                                if (boundary && used == line.Length) boundary = false;
                                if (boundary) line[used++] = ch;
                                continue;
                            }
                            if (boundary && IsStockStartupLine(line, used))
                            {
                                var dispatch = Budget.Begin(StoneWork.InventoryDispatch);
                                var invoker = dispatch.Read(() => VBehaviour.MainThreadInvoker as MainThreadInvoker);
                                Probe.Require(invoker != null, "stone-removal-invoker-missing");
                                dispatch.Charge();
                                invoker!.Run(() => RemoveSavedStack(owner, invoker, elapsed));
                                return;
                            }
                            boundary = true;
                            used = 0;
                        }
                    }
                }
            }
            throw new StoneCheckFailure("stone-removal-startup-timeout");
        }
        catch (Exception failure) { RefuseStone(StoneStage.Stack, failure); }
    }

    private static bool IsStockStartupLine(byte[] bytes, int length)
    {
        if (length > 0 && bytes[length - 1] == 13) length--;
        const string marker = "[Server] Startup Completed - Disabling Scene Loading Systems";
        if (length != marker.Length) return false;
        for (int i = 0; i < length; i++) if (bytes[i] != marker[i]) return false;
        return true;
    }
}
