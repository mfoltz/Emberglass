using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Emberglass.CustomPrefabs;

internal static class ProtectedStartupProcess
{
    // The existing attended launcher uses this variable to select its startup route.
    internal const string WorkspaceVariable = "EMBERGLASS_STONE_ORDINARY_RELOAD_WORKSPACE";
    internal const uint RefusalCode = 0x5A71;

    [DoesNotReturn]
    internal static void Refuse()
    {
        _ = TerminateProcess(new IntPtr(-1), RefusalCode);
        Environment.FailFast("Remap refusal self-termination unexpectedly returned.");
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint code);
}
