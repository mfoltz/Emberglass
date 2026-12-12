# Private compatibility and recovery for 1841c09

Use the original matched installation for an enrolled world. Stop both endpoints
and preserve the world, loader, profiles, trust files, manifest, declarations,
rollback copies and matching binaries as one set. Work only on a separate copy.
Restore the entire verified set after a refusal. Removing a guard or editing a
digest cannot establish safe removal. A save separated from every enrollment
marker cannot be classified by the public config and manifest reader.

## Which artifacts go together

The [historical source](https://github.com/mfoltz/Emberglass/tree/1841c0995a5c021b001361c0ddbab71a2f452fc5)
contains the original startup wiring. The archived sources here document that
implementation. The executors run only in the matched historical core.
Recompiling these files into a new core changes its identity.

| Artifact | Historical SHA-256 |
| --- | --- |
| Hosted five-entry ZIP | `E4752126467F74D4AB6C80DD7E79909CE9EBB568105E1F6AFD94CA2C5A212B51` |
| Paired core | `F1050F240CC9339BC489AB2E3DD89E905573417A33D9C1CD8952090A118A0C13` |
| Server StoneConsumer | `5324B2CE5DC28EC6AE854379667BFEAD92668BB8AEB7B1197E2F3803D7DE1CCB` |
| Migrated declaration | `6365A0DFC005B55E8EED65CEAA32DC33DB82AA186905B20990A1F972C62B14B4` |
| Original .pre-migration | `5B418A7AD39A531BD5B464D7FEAD14A087226982978A13D93627972DCE078E1D` |
| Migrated Stone1 save | `81F59CB129374D3DE28C3A5B5D20A7538D13ECF8A3E504F14CF5E5F981625AED` |
| Stone1 CustomPrefabs.json | `107538979C0D333DB09F978416F8F282BDEBE67CDA6492BA42BD612023A04B66` |
| Rebound rev5 manifest | `01BD130E3F200D9EDD4435417405C5F87C3BE6A2B450C3C2BA6F7C1E2BF2A92D` |
| Rebound Harvest rev2 manifest | `BFCD6FE9AA2D69DABF8DEFF75EAF49D7A2ABF3CCB7C0131192D9F344CB560B87` |

The paired boot verified an **already migrated** Stone1 enrollment.
[Historical play and recovery](../../../docs/testing/stone-startup-integration.md) and
[operation-specific builds](../../../docs/release.md#050-planned-uninstall-for-the-tested-stone1-enrollment)
distinguish migration, removal and play. Never substitute the play DLL for a
different operation's pinned build. Keep the backup and any pending file.

## Planned buff uninstall

Use only the matched `1841c09` core and one of the two rebound manifests above.
The [qualification record](../../../docs/release.md#planned-buff-uninstall-on-the-candidate-core)
identifies the tested enrollments.

1. Stop the game. Keep a verified backup of the original save, server profile,
   loader configuration, retained `BepInEx/config/Emberglass/CustomPrefabs.json`,
   and matching core and consumer DLLs together. Work on a disposable copy.
2. Use the matching declaring build and retained manifest. Keep only the
   matching Emberglass DLL in the disposable server's plugin directory and
   keep the enrolled player offline. A core with a different module version ID
   needs a separately qualified declaration and removal run.
3. In the disposable server's `BepInEx/config/io.zfolmt.Emberglass.cfg`, set
   `Enabled = true` under `[DisposableBuffUninstall]`. For the tested Harvest
   enrollment, set `Revision2Digest` to the exact retained
   `PlannedRecipe.Digest`. An empty digest selects the fixed revision-5 fixture.
4. Treat a build, declaration, owner, or save-order refusal as a stop. Accept a
   cleaned export only after the server records clearance before autosave and
   the autosave completes. Preserve the export and verify it on a separate
   stock server with Emberglass and the consumer absent. Require a completed
   stock autosave. If removal or stock reload fails, return to the matching
   original profile and save from backup.

## Operational paths retained here

- ManagedPrefabConfig and ManagedPrefabProvider selected StoneProvider.
  StoneConsumerGate verified the installed consumer and RetainedConsumer checked
  claims or performed the declaration upgrade. OrdinaryStoneRegistration and
  StoneFileRead guarded registration and stock loading. LocalIndexExchange signed
  the session and index. StoneClient verified both before first receive and
  StonePresentation bound the item. StoneRemovalStartup, StoneRemovalStream and
  StonePlannedRemoval own the pinned removal path.
- SavedBuffUninstall selected the fixed revision 5 or delegated a revision 2
  digest to RetainedRootRecipe. SavedBuffPreRead verified the replayed clone.
  BuffRemovalGate guarded the owner, request, clearance, save and serialization
  order. [Historical recovery](#planned-buff-uninstall)
  requires the exact declaring build, matching enrollment and verified stock
  reload. Original migration fixtures and rebound manifests are distinct.
- CustomPrefabBuiltInProofDefinitions previously registered the exact legacy
  [Blood Rage entry](../../../docs/testing/custom-prefab-lifecycle-proof.md). The public guard now refuses it even with Destroy policy.
  PlayerPresenceValidationProbe was an opt-in server subscriber. The observer
  and public events remain. ConfigDemo, MySettings and MySettingsSpec were
  explicitly experimental examples and have no observed supported callers.

## Public compatibility boundary

PR #17 and the API inventory retain Declare, BuffRootEdit, DeclareRoot,
DeclareRootForPlannedRemoval and DeclareStockRoot. Keep the original mirror
decoders, deterministic manifest identities, Destroy and Quarantine policies,
and PlannedRoot.v1 with module ID, revision, both encoded plans and digest.
A retained plan needs a matching author at world startup. Private selectors,
migration and save execution are outside this contract.

Bloodcraft and Eclipse resolve VNetwork by reflection. Preserve both ready
events and the generic register and send methods in both directions.
The inspected StockAuthor calls DeclareStockRoot. HarvestAuthor calls that
and DeclareRootForPlannedRemoval. The local PlainCloneExample binary calls
Declare while its current source uses the planned builder. These are fixture
dependencies. The support decision above follows the published API descriptions
and draft PR scope. A local scan of 296 adjacent managed Release DLLs found
no direct Emberglass reference. External callers outside that sample are unknown.

## Offline verification

After the deployment-disabled bootstrap and public network tests, run the
private tests against a preserved historical DLL. The test project checks the
hash before resolving the reference. It uses the public test build's projected
stock layouts and test author in a separate process.

```powershell
dotnet test .codex/compatibility/F1050F24/Tests/Compatibility.csproj -c Release -p:DeployToServer=false -p:DeployToClient=false "-p:QualifiedCore=$historicalDll"
```

For the public candidate, the offline tests use locked sentinels and compare
the input files after refusal. A separate Windows child-process check called
the actual CheckBeforeWorld method with an isolated BepInEx config path.
Fresh and off controls returned normally. The old config, missing or off
profile with Stone enrollment, exact or conflicting legacy entry, and both
isolated rebound buff entries exited with code 0x5A71. Repeating all three
Stone profile cases with the recorded manifest, both declarations and a locked
copy of the save above preserved every file hash. The guard has no save path
input. This establishes its decision and process exit offline. The [public candidate results](../../../docs/release.md#public-api-candidate)
cover the separate live startup and bridge checks.
