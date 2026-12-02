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

internal sealed record StoneRefusalReceipt(OwnerStamp Owner, string Contract, string Policy,
    StoneStage Stage, string Check, string Site, string ExceptionType)
{
    internal static StoneRefusalReceipt Capture(OwnerStamp owner, StoneStage stage, Exception failure, string directSite = "")
    {
        return new(owner, Probe.Schema, ExperimentalPolicy.Digest, stage,
            failure is StoneCheckFailure ? Clean(failure.Message, 80) : "stone-managed-call-fault",
            failure is StoneCheckFailure ? "" : Clean(failure is StoneCallFailure call ? call.Site : directSite, 240),
            Clean((failure.InnerException ?? failure).GetType().Name, 80));
    }

    internal bool Matches(OwnerStamp owner) => Owner == owner && Contract == Probe.Schema
        && Policy == ExperimentalPolicy.Digest && Enum.IsDefined(Stage)
        && Check is { Length: > 0 and <= 80 } && Check.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
        && Printable(Site, 240) && Printable(ExceptionType, 80) && ExceptionType.Length > 0;

    private static bool Printable(string? value, int max) => value != null && value.Length <= max
        && value.All(c => c is >= ' ' and <= '~');

    private static string Clean(string value, int max) => Printable(value, max) ? value : "unavailable";
}
