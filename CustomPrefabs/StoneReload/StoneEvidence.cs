#nullable enable

using Emberglass.CustomPrefabs;

namespace Emberglass.CustomPrefabs.StoneReload;

internal sealed record StoneIndexReceipt(SaveGrant? Grant, ulong World, int Guid, int Index, int Count,
    int ReverseGuid, int StockMaxAmount, int ItemMaxAmount, int CloneMaxAmount,
    int PrefabRequestIndex, int PrefabRequestVersion, int ItemRequestIndex, int ItemRequestVersion,
    bool PrefabRequestAbsent, bool ItemRequestAbsent);

internal static class StoneIdentity
{
    internal const string Profile = "stone-item-v1";
    internal const int SourceGuid = -1531666018;
    internal const string AssetName = "Item_Ingredient_Stone_EmberglassServerCheck";
    internal static readonly CustomPrefabIds Ids = CustomPrefabIds.Create("emberglass.stone.server-check", SourceGuid, AssetName);

    internal static bool Verify(StoneIndexReceipt? receipt, SaveGrant? grant) =>
        receipt != null && grant != null && receipt.Grant == grant && receipt.World > 0
        && receipt.Guid == Ids.GeneratedPrefabGuid && receipt.ReverseGuid == receipt.Guid
        && receipt.Count is > 0 and <= 65536 && receipt.Index >= 0 && receipt.Index < receipt.Count
        && receipt.StockMaxAmount is > 1 and <= 10000 && receipt.ItemMaxAmount == receipt.StockMaxAmount
        && receipt.CloneMaxAmount == receipt.StockMaxAmount
        && receipt.PrefabRequestAbsent && receipt.ItemRequestAbsent
        && receipt.PrefabRequestIndex > 0 && receipt.PrefabRequestVersion > 0
        && receipt.ItemRequestIndex > 0 && receipt.ItemRequestVersion > 0
        && (receipt.PrefabRequestIndex, receipt.PrefabRequestVersion) != (receipt.ItemRequestIndex, receipt.ItemRequestVersion);
}
