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

    // Reconstruct the enrolled recipe with its original module ID. Pin the whole record
    // so a changed recipe cannot gain uninstall access by reusing that ID.
    internal static byte[] EnrolledRemovalDeclaration(RecipeClaim recipe)
    {
        var bytes = recipe.Encode(new Guid("f3b80aaa-8795-421c-8791-633e7eca27a0"));
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) !=
            "6365A0DFC005B55E8EED65CEAA32DC33DB82AA186905B20990A1F972C62B14B4")
            throw new InvalidDataException("The installed Stone recipe differs from the enrolled 0.5.0 recipe.");
        return bytes;
    }

    internal static void CheckDeclaration(string profile, RecipeClaim expected, bool registered, RecipeClaim? claim, string record)
    {
        bool migrating = profile == ManagedPrefabConfig.ConsumerMigration;
        bool removing = profile == ManagedPrefabConfig.ConsumerRemoval;
        if (!migrating && !removing && profile != "stone-consumer-v1")
            throw new InvalidDataException("Unexpected Stone consumer operation.");
        var backup = record + ".pre-migration";
        if (migrating || RetainedConsumer.HasEntry(backup))
        {
            var original = expected.Encode(new Guid("124a4123-5b07-4ccb-a13b-765334b67534"));
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)) !=
                "5B418A7AD39A531BD5B464D7FEAD14A087226982978A13D93627972DCE078E1D")
                throw new InvalidDataException("Unsupported source declaration or recipe.");
            RetainedConsumer.VerifyUpgrade(expected, registered, claim, record, backup, original,
                EnrolledRemovalDeclaration(expected), migrating, removing);
            return;
        }
        RetainedConsumer.Decide(expected, registered, claim, record, removing ? EnrolledRemovalDeclaration(expected) : null);
    }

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
