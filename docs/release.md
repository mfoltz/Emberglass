# Emberglass release flow

Emberglass follows the Vampire Reference Assemblies Thunderstore packaging workflow as the umbrella guidance for V Rising package normalization. Shared packaging rules should be adopted only when they are backed by evidence from multiple repos; Emberglass-specific release identity and API promises remain repo-owned.

Bloodcraft is the current concrete CI precedent for Thunderstore publication. Its release workflow proves the preferred shape: validate canonical version metadata, select an existing GitHub Release tag, download the already-built release artifact, and publish that artifact with `tcli`.

## GitHub pre-release 0.5.0

Run the Build workflow manually on the candidate branch to build the ZIP, verify the archive and embedded core pins, and retain Emberglass-0.5.0-pre.zip as a run artifact. The GitHub pre-release job uses the same packaging helper. The ZIP contains the core and its supporting files. The external consumer stays separate.

Thunderstore publication is deferred for 0.5.0. The manual Thunderstore job expects loose release assets and an earlier core pin. Skip the Thunderstore rehearsal and publication steps below for this candidate.

### Planned buff uninstall on the candidate core

Core `913657596BE9BEDDD6299045A3C634D7A21B1644BCA88B1E8417021EDF915D57` passed planned uninstall for the two enrollments below. In each server-only run, with the consumer absent, Emberglass requested removal once and verified clearance before the first autosave. Recovery preserved the cleaned save and verified all 56 original server files and the original loader log before releasing both locks. A stock server then loaded a fresh copy of those exact bytes with Emberglass and the consumer absent and completed one 180/0 autosave.

- **Revision-5 buff (`example.plainclone`), Mitch’s saved buff.** Cleaned save `C09B1B7E…01A46BF5`, completed stock autosave `5D6CEE96…1B8B4D82`. [Removal](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136Rev5Removal01/live01/observed.json) · [Recovery](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136Rev5Removal01/live01/recovery-01/recovered.json) · [Stock reload](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136Rev5Stock01/evidence/closeout.json)
- **HarvestAuthor revision 2 (`example.harvest`), one buff on its unique offline owner.** Cleaned save `BDF52C15…476269BC`, completed stock autosave `085217FF…980F39F3`. [Removal](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136HarvestRemoval01/live01/observed.json) · [Recovery](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136HarvestRemoval01/live01/recovery-01/recovered.json) · [Stock reload](file:///C:/Users/mitch/AppData/Local/Emberglass/Candidate9136HarvestStock01/evidence/closeout.json)

The earlier HarvestAuthor qualification on integration commit `1f7075b` included a byte-identical rebuild and 333 offline tests. [API guide and earlier evidence](API.md#harvestauthor-revision-2-planned-uninstall)

### Built-in Blood Rage demo on server startup

Candidate core `913657596BE9BEDDD6299045A3C634D7A21B1644BCA88B1E8417021EDF915D57` from commit `807ddea` passed two server-only 600/0 startup checks with Stone off and proof buff application disabled.

- **Fresh install.** With no starting manifest, the server resolved stock Blood Rage, found zero generated demo clones and exited without creating a manifest. [Fresh-install closeout](file:///C:/Users/mitch/AppData/Local/Emberglass/FreshDemoStartup01/live01/closeout.json)
- **Exact legacy enrollment.** With the single validated `emberglass.proof.blood-rage` entry, cleanup reported zero orphans. Native readback matched the expected asset and mapped entity to exactly one generated prefab root. The 379-byte manifest remained byte-for-byte identical after exit (SHA-256 `107538979C0D333DB09F978416F8F282BDEBE67CDA6492BA42BD612023A04B66`). [Legacy-enrollment closeout](file:///C:/Users/mitch/AppData/Local/Emberglass/LegacyDemoStartup01/live01/closeout.json)

**Mismatch refusal is offline-qualified only.** The startup fixture verifies that a conflicting legacy entry blocks orphan cleanup before destruction.

### Paired boot with the migrated Stone1 enrollment

Candidate core `913657596BE9BEDDD6299045A3C634D7A21B1644BCA88B1E8417021EDF915D57` passed a same-host, server-first 600/0 boot on a disposable copy of `81F59CB1…1625AED`. Both ends used that core. The server alone loaded StoneConsumer with the retained 0.5.0 declaration and its exact 0.4.0 `.pre-migration` backup.

The server verified Stone registration before the file read and at loader return. The client matched Stone index **1049** and the stock session before its first Receive, which returned successfully. Mitch confirmed exactly one Stone in slot 12 with the stock icon, name and tooltip description. The run completed with zero saves, regrants or retries. Both processes exited under runner control, and all 69 original profile files and both loader logs verified before the three locks were released. [Migrated Stone1 boot closeout, SHA-256 `02CE2E54A2805CD0100993FDEB1B02CE4E4C1F8B8916165FADF4243391D98C4B`](file:///C:/Users/mitch/AppData/Local/Emberglass/MigratedStone1Boot02/live01/closeout.json)

## Canonical flow

1. Keep repo-local version metadata aligned:
   - `Emberglass.csproj` `<Version>`
   - `thunderstore.toml` `versionNumber`
   - `manifest.json` `version_number`
   - latest `CHANGELOG.md` entry
2. For release-bound PRs, use the release hygiene gate before merge when the branch has meaningful source, API, script, or workflow changes:

   ```powershell
   pwsh .codex/scripts/release-nudge.ps1
   ```

   The nudge blocks by default when changelog or version-bump review is needed. It does not edit files or auto-bump versions. Use `-WarnOnly` only for local draft inspection when you are not ready to satisfy the gate yet.
3. Record changes under `## Unreleased`, then run the bump helper once before merge:

   ```powershell
   pwsh .codex/scripts/bump-version.ps1 -Version 0.1.4
   ```

   The helper updates all version metadata and moves the current `Unreleased` notes into `## vX.Y.Z`, leaving a fresh empty `Unreleased` section for the next pass. Use a plain canonical `X.Y.Z`; CI derives `-pre` and feature-testing suffixes instead of committing them.
4. Run the local metadata gate:

   ```bash
   bash .codex/scripts/version-metadata.sh
   ```

5. Run the repo gates from the intended release commit:
   - `git diff --check`
   - `bash .codex/install.sh`
   - `.codex/tests/Network`
6. Rehearse the Thunderstore package locally and inspect the zip contents before upload:

   ```powershell
   pwsh .codex/scripts/package-thunderstore.ps1
   ```

7. Create a GitHub Release artifact from the same commit and binary hash intended for public release.
8. Publish to Thunderstore from the existing GitHub Release artifact through a manual CI workflow, not from an ad hoc local upload.

## 0.5.0 Stone fresh-install qualification

The private rehearsal qualified one same-host Windows server and client on V Rising `1.1.15.101082`. Both used the core from `Emberglass-0.5.0.zip`. The matching Stone consumer was a separate server-only DLL.

| Tested artifact | SHA-256 |
| --- | --- |
| `Emberglass-0.5.0.zip` | `2CD258BDFC5A1C1B359838926C8C4754CECF4D4B9E19651A9C9FDBA821B19831` |
| Packaged `Emberglass.dll` | `2AA23423E0D065ECD191B798E976BABE1727B407914AC80CCAEA235722D55604` |
| Separate `StoneConsumer.dll` | `5324B2CE5DC28EC6AE854379667BFEAD92668BB8AEB7B1197E2F3803D7DE1CCB` |

1. **Pair with Stone off.** Two fresh keyless profiles connected once on the disposable stock world `FirstContact` and completed the authenticated handshake. After both processes exited, the client had exactly one persisted pin matching the server's trust ID, full public key and SHA-256 fingerprint.
2. **Enable Stone and load the saved item.** Copies of those paired profiles used the normal Stone configuration and a disposable copy of the Stone1 save (SHA-256 `81F59CB129374D3DE28C3A5B5D20A7538D13ECF8A3E504F14CF5E5F981625AED`). On one server-first 600/0 boot, both server pre-read checks passed. The client matched Stone index `1049` and the stock session before first Receive. Mitch confirmed exactly one saved Stone in slot 12 with the stock icon, name and tooltip description. The run recorded zero saves, regrants or retries. After owned exit, the runner verified restoration of all 69 original profile files and both loader logs before releasing all three locks.

The pairing closeout SHA-256 is `83469658399B2FACED84999F0D4636D9F31136EC62D2572C2A4D9D320DC803BD`. The Stone1 boot closeout binds that pairing receipt and has SHA-256 `B712AB872A902336388F4A366E25C81E5BD0047DBBE47AEF50B030563B571852`.

## 0.5.0 planned uninstall for the tested Stone1 enrollment

On the pinned Windows build, the existing Stone1 enrollment returned to stock in two server-only runs. The removal used the successor server DLL with SHA-256 `6814D0B45E8A473BC02553FBEA1E311FFB14B29634FF9F37D27816FE93A349FC`. The ZIP listed above was qualified for fresh install.

1. **Remove Stone on a disposable copy.** With the server-only consumer removed and its original declaration retained, Emberglass verified that Mitch was offline. One stock inventory request removed the single generated Stone from slot 12. One completed autosave preserved the other 34 slots and produced the cleaned export with SHA-256 `F9751CCC2990AD2DCA583D51C46D21FF33347301726BA29DFDC4C2992E28C2D6`. [Removal receipt (local archive)](C:/Users/mitch/AppData/Local/Emberglass/Stone050Uninstall01/evidence/closeout.json)
2. **Reopen the cleaned export with stock.** In a fresh disposable slot, stock loaded those exact bytes with Emberglass and the consumer absent and completed one 180/0 autosave with SHA-256 `76D6E55581FBE2D5A1DF6FBF2DE2CE0BDCE86CEE4D81FCB0D76310AE1CF42932`. In both runs, the owned server exited and its job was empty. All 56 original server files and the original loader log matched the backup before both locks were released. [Stock reload receipt (local archive)](C:/Users/mitch/AppData/Local/Emberglass/Stone050Stock01/evidence/closeout.json)

## 0.4.0 to 0.5.0 declaration upgrade for the tested Stone1 enrollment

The rehearsal ZIP listed above still contains the earlier fresh-install core `2AA23423…2D55604`. The verified upgrade used successor DLL `4920EA3719DE833F80A8203CB03847346BA8B74DADF897279E8135E63C55E2ED` on both endpoints.

On a disposable copy of the enrolled Stone1 save, the server used `stone-consumer-v1-migrate` with the Stone consumer present. It upgraded declaration `5B418A7A…CE078E1D` to the exact 0.5.0 declaration `6365A0DF…2B14B4` and preserved the original bytes in the `.pre-migration` copy. Both server pre-read checks passed. The paired client matched Stone index `1049` before first Receive. Mitch confirmed one saved Stone in slot 12 with the stock icon, name and tooltip.

The single server-first 600/0 boot recorded zero saves, regrants or retries. Both processes exited, the job was empty, and all 69 original profile files and both loader logs verified before all three locks were released. [Migration closeout (local archive)](C:/Users/mitch/AppData/Local/Emberglass/Stone050Migration01/evidence/closeout.json)

Keep an enrolled world's verified backup, matching core, consumer, profiles and declaration together for recovery. See the [historical Stone configuration and rollback instructions](stone-startup-integration.md).

## 0.5.0 Bloodcraft/Eclipse compatibility

The reproducible 0.5.0 ZIP `30AD994B…4C8CF22` passed the focused bridge check with core `4920EA37…3C55E2ED` on both endpoints. Bloodcraft 1.13.26 (patched diagnostic) accepted authenticated registration, and Eclipse 1.3.17 received config followed by progress before disconnect. See the [tested DLL hashes and closeout receipt](testing/bloodcraft-eclipse-bridge-proof.md#reproducible-050-zip).

## Publication policy

- The public release promise is the networking beta centered on `VNetwork`.
- Keep canonical stable versions as plain `X.Y.Z` in tracked metadata.
- Do not commit branch-derived, feature-testing, or disposable prerelease version strings.
- Do not publish from a local working tree.
- Do not publish if package metadata, README, changelog, binary hash, network tests, trust bootstrap, or the Bloodcraft/Eclipse enabled bridge proof are out of sync.

## Windows/Codex GitHub auth note

On this Windows workstation, `gh auth status` from a Codex shell can report `The token in default is invalid`
even when Git HTTPS push and GitHub connector PR operations are healthy through their own credential paths.
Treat that as an execution-boundary signal, not immediate proof that credentials are globally broken.

Before asking for re-authentication or changing credentials, prefer the GitHub connector for PR inspection or
creation when it is available. Verify CLI-only work from the same keyring-aware boundary that will run it, and
keep `git push` evidence separate from `gh` CLI evidence because Git Credential Manager can succeed when `gh`
cannot.

## Remaining before public release

- Review the manual Emberglass release workflow in `.github/workflows/release.yml` after the final package artifact exists.
- Run one final network test pass and package rehearsal from the exact release commit.
- Recheck the [focused bridge result](testing/bloodcraft-eclipse-bridge-proof.md#emberglass-050-focused-bridge-result) if the release commit or any tested DLL changes.
- Confirm the generated package zip hash matches the binary and receipt intended for upload.
- Keep `VEvents`, `VSystemBase`, detour helpers, config/menu/keybind helpers, and VShare outside the headline stable promise unless later proof promotes them.

## Shared vs repo-specific

Shared umbrella guidance belongs in the VRA Thunderstore packaging workflow when it is backed by evidence from multiple repos. Emberglass-specific release identity, API stability labels, proof receipts, dependency choices, and package wording stay in this repo.

Bloodcraft's workflow is a precedent, not a template dump. Emberglass should copy the contract only where it fits: version metadata validation, existing-release publication, allowed tag policy, and `tcli` publication. Build matrix details, changelog formatting, and package contents remain repo-owned unless the VRA workflow later normalizes them across the umbrella.
