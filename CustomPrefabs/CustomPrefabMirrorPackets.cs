namespace Emberglass.CustomPrefabs;

internal sealed class CustomPrefabMirrorRecipePacket
{
    public CustomPrefabMirrorRecipePacket()
    {
    }

    public CustomPrefabMirrorRecipePacket(
        string providerId,
        int sourcePrefabGuid,
        int generatedPrefabGuid,
        string generatedAssetGuid,
        string generatedAssetName,
        bool clientSyncRequired,
        int cleanupPolicy)
    {
        ProviderId = providerId;
        SourcePrefabGuid = sourcePrefabGuid;
        GeneratedPrefabGuid = generatedPrefabGuid;
        GeneratedAssetGuid = generatedAssetGuid;
        GeneratedAssetName = generatedAssetName;
        ClientSyncRequired = clientSyncRequired;
        CleanupPolicy = cleanupPolicy;
    }

    public string OfferId { get; set; } = string.Empty;
    public int Revision { get; set; }
    public string ProviderId { get; set; } = string.Empty;

    public int SourcePrefabGuid { get; set; }

    public int GeneratedPrefabGuid { get; set; }

    public string GeneratedAssetGuid { get; set; } = string.Empty;

    public string GeneratedAssetName { get; set; } = string.Empty;

    public byte RootFormat { get; set; }

    internal bool TryReadRoot(out BuffRootValues values, out RootOperation[] plan)
    {
        values = null;
        plan = null;
        if (BuffRootV1 == null) return RootFormat == 0;
        if (Revision <= 0 || !Guid.TryParseExact(OfferId, "N", out _)) return false;
        // Older senders used no discriminator for the fixed layout or for the V2 builder.
        if (RootFormat == 0 && BuffRootValues.TryDecode(BuffRootV1, out values)) return true;
        return BuffRootV1.Length >= 3 && (RootFormat == 0 ? BuffRootV1[1] == 2 : RootFormat == BuffRootV1[1])
            && RootRecipeWire.TryDecode(BuffRootV1, out plan);
    }

    internal bool TryReadStock(out StockRootPlan stock)
    {
        stock = null;
        if (RootFormat is not (4 or 5) || Revision <= 0 || BuffRootV1 == null || BuffRootV1.Length > 1024
            || StockDigest != StockRootPlan.Digest(BuffRootV1) || !Guid.TryParseExact(OfferId, "N", out _)
            || !ClientSyncRequired || CleanupPolicy != (int)CustomPrefabCleanupPolicy.Quarantine) return false;
        try
        {
            var parsed = StockRootPlan.Decode(BuffRootV1);
            if (parsed.HasPresence != (RootFormat == 5)) return false;
            if (parsed.HasPresence && (StockStateDigest?.Length != 64 || !StockStateDigest.All(Uri.IsHexDigit))) return false;
            parsed.OfferedStateDigest = parsed.HasPresence ? StockStateDigest : parsed.PayloadDigest;
            stock = parsed;
            return true;
        }
        catch (InvalidDataException) { return false; }
    }

    public string StockStateDigest { get; set; }
    public string StockDigest { get; set; } = string.Empty;

    public byte[] BuffRootV1 { get; set; }
    public bool ClientSyncRequired { get; set; }

    public int CleanupPolicy { get; set; }
}

internal sealed class CustomPrefabMirrorAckPacket
{
    public CustomPrefabMirrorAckPacket()
    {
    }

    public CustomPrefabMirrorAckPacket(
        string providerId,
        int generatedPrefabGuid,
        bool succeeded,
        string reason)
    {
        ProviderId = providerId;
        GeneratedPrefabGuid = generatedPrefabGuid;
        Succeeded = succeeded;
        Reason = reason;
    }

    public string OfferId { get; set; } = string.Empty;
    public int Revision { get; set; }
    public string ProviderId { get; set; } = string.Empty;

    public int GeneratedPrefabGuid { get; set; }

    public string RootDigest { get; set; }
    public bool Succeeded { get; set; }

    public string Reason { get; set; } = string.Empty;
}

internal readonly record struct CustomPrefabMirrorAckReceipt(
    ulong PlatformId,
    string ProviderId,
    int GeneratedPrefabGuid,
    bool Succeeded,
    string Reason);
