#nullable enable

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed record StoneIndexReceipt(SaveGrant? Grant, ulong World, int Guid, int Index, int Count,
    int ReverseGuid, int StockMaxAmount, int ItemMaxAmount, int CloneMaxAmount,
    int PrefabRequestIndex, int PrefabRequestVersion, int ItemRequestIndex, int ItemRequestVersion,
    bool PrefabRequestAbsent, bool ItemRequestAbsent);

internal static class StoneLauncherIndex
{
    internal static bool Verify(StoneIndexReceipt? receipt, SaveGrant? grant) =>
        receipt != null && grant != null && receipt.Grant == grant && receipt.World > 0
        && receipt.Guid == StoneIdentity.Ids.GeneratedPrefabGuid && receipt.ReverseGuid == receipt.Guid
        && receipt.Count is > 0 and <= 65536 && receipt.Index >= 0 && receipt.Index < receipt.Count
        && receipt.StockMaxAmount is > 1 and <= 10000 && receipt.ItemMaxAmount == receipt.StockMaxAmount
        && receipt.CloneMaxAmount == receipt.StockMaxAmount
        && receipt.PrefabRequestAbsent && receipt.ItemRequestAbsent
        && receipt.PrefabRequestIndex > 0 && receipt.PrefabRequestVersion > 0
        && receipt.ItemRequestIndex > 0 && receipt.ItemRequestVersion > 0
        && (receipt.PrefabRequestIndex, receipt.PrefabRequestVersion) != (receipt.ItemRequestIndex, receipt.ItemRequestVersion);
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
