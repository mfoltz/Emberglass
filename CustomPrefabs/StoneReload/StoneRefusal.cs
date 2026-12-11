#nullable enable


namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed class StoneCheckFailure(string code) : InvalidOperationException(code);
internal sealed class StoneCallFailure(string site, Exception inner) : Exception("stone-managed-call-fault", inner)
{
    internal string Site { get; } = site;
}

internal enum StoneStage
{
    Install, Handoff, Source, Post, RegistrationReturn, LoaderEnter, LoaderReturn, Readback,
    Remap, RemapOriginal, RemapReceipt, IndexReceipt, Receive, ReceiveReturn, PresentationPost, PresentationEntry, PresentationReturn, Stack, Diagnostic
}

internal static partial class Probe
{
    internal static void Require(bool condition, string reason)
    {
        if (!condition) throw new StoneCheckFailure(reason);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void Refuse() => ProtectedStartupProcess.Refuse();
}
