using ProjectM;

namespace Emberglass.CustomPrefabs;

internal static class CustomPrefabBuiltInProofDefinitions
{
    internal const string BloodRageProviderId = "emberglass.proof.blood-rage";
    const int BloodRagePrefabGuid = -491593410;
    const string BloodRageGeneratedAssetName = "AB_Blood_BloodRage_Buff_EmberglassProof";

    static readonly CustomPrefabIds Ids = CustomPrefabIds.Create(BloodRageProviderId, BloodRagePrefabGuid, BloodRageGeneratedAssetName);
    static bool startupVerified;

    internal static bool Initialize(CustomPrefabManifestStore store, out string reason)
    {
        startupVerified = false;
        if (!store.TryLoad(out var manifest, out reason)
            || !TryFindLegacy(manifest, out bool retained, out reason))
            return false;

        if (retained) Register();
        startupVerified = true;
        return true;
    }

    internal static bool AllowsOrphanCleanup(CustomPrefabManifest manifest)
    {
        return startupVerified && TryFindLegacy(manifest, out bool retained, out _)
            && (!retained || CustomPrefabRegistry.ActiveRegistrations.Any(r =>
                r.GeneratedPrefabGuid == Ids.GeneratedPrefabGuid && r.ProviderId == BloodRageProviderId));
    }

    static bool TryFindLegacy(CustomPrefabManifest manifest, out bool retained, out string reason)
    {
        retained = false;
        reason = null;
        foreach (var entry in manifest.Entries)
        {
            bool sameAsset = string.Equals(entry.GeneratedAssetGuid, Ids.GeneratedAssetGuid, StringComparison.OrdinalIgnoreCase);
            if (!string.Equals(entry.ProviderId, BloodRageProviderId, StringComparison.OrdinalIgnoreCase)
                && entry.GeneratedPrefabGuid != Ids.GeneratedPrefabGuid && !sameAsset)
                continue;

            if (retained || entry.ProviderId != BloodRageProviderId || entry.SourcePrefabGuid != BloodRagePrefabGuid
                || entry.GeneratedAssetName != BloodRageGeneratedAssetName || entry.GeneratedPrefabGuid != Ids.GeneratedPrefabGuid
                || !sameAsset || !entry.ClientSyncRequired || entry.CleanupPolicy != CustomPrefabCleanupPolicy.Destroy
                || entry.PlannedRecipe != null)
            {
                reason = "Conflicting legacy Blood Rage demo entry. Preserve the manifest and check its backup.";
                return false;
            }
            retained = true;
        }
        return true;
    }

    static void Register()
    {
        CustomPrefabRegistry.Register(new(
            ProviderId: BloodRageProviderId,
            SourcePrefabGuid: BloodRagePrefabGuid,
            GeneratedAssetName: BloodRageGeneratedAssetName,
            ClientSyncRequired: true,
            CleanupPolicy: CustomPrefabCleanupPolicy.Destroy,
            EditPlan: CustomPrefabEditPlan.Create(
                "blood-rage-proof-edits",
                Edit => Edit.RemoveBuffer<ModifyUnitStatBuff_DOTS>("remove inherited stat modifiers"))));
    }
}
