#nullable enable
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Hook;
using ProjectM;

namespace Emberglass.CustomPrefabs.StoneReload;

internal static partial class StoneServer
{
    private const int FileEntryRva = 0x7F1E320;
    private const int FileCallerRva = 0x7F0519E;
    private const string FileEntryBytes = "48895C241048894C2408565741564883EC60488BF9";
    private const string FileCallerBytes = "33D2498BCEE8789101004C8BE8";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint StockFileRead(nint path, nint method);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StringLength(nint path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint StringChars(nint path);

    private static readonly StockFileRead FileGuard = ForwardFileRead;
    private static INativeDetour? fileDetour;
    private static StockFileRead? fileOriginal;
    private static StringLength? fileStringLength;
    private static StringChars? fileStringChars;
    private static string? selectedPath;
    private static uint nativeOwnerThread;

    // Borrowed only inside a single loader prefix/finalizer pair on the owner thread.
    [ThreadStatic] private static LoadPersistenceSystemV2? activeFileLoader;
    private static bool fileReadConsumed, fileReadReturned;

    private static void InstallFileGuard(StoneBudget.Credit install, nint image, int imageSize)
    {
        var entry = image + FileEntryRva;
        var caller = image + FileCallerRva;
        Probe.Require(fileDetour == null && imageSize >= FileEntryRva + FileEntryBytes.Length / 2
            && install.Read(() => BytesAt(entry, FileEntryBytes))
            && install.Read(() => BytesAt(caller, FileCallerBytes))
            && install.Read(() => BytesAt(image + 0x7F092FA, "E821500100")), "stone-file-native-pin");
        fileStringLength = install.Read(() => Marshal.GetDelegateForFunctionPointer<StringLength>(
            NativeLibrary.GetExport(image, "il2cpp_string_length")));
        fileStringChars = install.Read(() => Marshal.GetDelegateForFunctionPointer<StringChars>(
            NativeLibrary.GetExport(image, "il2cpp_string_chars")));
        install.Charge();
        fileDetour = INativeDetour.CreateAndApply(entry, FileGuard, out StockFileRead generated);
        var trampoline = install.Read(() => fileDetour.TrampolinePtr);
        Probe.Require(install.Read(() => fileDetour.IsApplied) && generated != null && trampoline != 0 && trampoline != entry
            && !install.Read(() => BytesAt(entry, FileEntryBytes)) && install.Read(() => BytesAt(caller, FileCallerBytes)),
            "stone-file-install");
        fileOriginal = Marshal.GetDelegateForFunctionPointer<StockFileRead>(trampoline);
    }

    private static nint ForwardFileRead(nint path, nint method)
    {
        try
        {
            MatchThread();
            RequireConsumerDecision();
            var loader = activeFileLoader;
            var credit = delayIdentityCredit;
            Probe.Require(loaderOpen && loader != null && registered && posted && FirstRetirementVerified
                && delayPhase == DelayPhase.Registered && ordinaryArmed
                && !fileReadConsumed && !delayReadEntry && !verifyingDelay && credit != null && delayReadbackCredit != null
                && fileOriginal != null && selectedPath != null, "stone-file-invocation");
            Probe.Require(path != 0 && method == 0 && credit!.Read(GetCurrentThreadId) == nativeOwnerThread,
                "stone-file-entry");
            // Consume before the first accessor that could re-enter or forward.
            fileReadConsumed = true;
            int length = credit!.Read(() => fileStringLength!(path));
            Probe.Require(length == selectedPath!.Length && length is > 0 and <= 1024, "stone-file-path-length");
            nint chars = credit.Read(() => fileStringChars!(path));
            Probe.Require(chars != 0 && string.Equals(credit.Read(() => Marshal.PtrToStringUni(chars, length)),
                selectedPath, StringComparison.Ordinal), "stone-file-path");
            Probe.Require(ReadDelayCounter(credit, loader!) == 0, "stone-file-counter");
            Probe.Require(Readback(delayReadbackCredit!, loader!) == preLoadIndex, "stone-delay-index-drift");
            delayReadEntry = true;
            credit.Charge();
            nint result = removalMode ? ReadRemovalFile(path, method) : fileOriginal!(path, method);
            Probe.Require(result != 0, "stone-file-null-return");
            fileReadReturned = true;
            return result;
        }
        catch (Exception failure)
        {
            RefuseStone(StoneStage.Readback, failure);
            throw;
        }
    }
}
