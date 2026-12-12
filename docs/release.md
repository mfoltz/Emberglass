# Emberglass release flow

Emberglass follows the Vampire Reference Assemblies Thunderstore packaging workflow as the umbrella guidance for V Rising package normalization. Shared packaging rules should be adopted only when they are backed by evidence from multiple repos; Emberglass-specific release identity and API promises remain repo-owned.

Bloodcraft is the current concrete CI precedent for Thunderstore publication. Its release workflow proves the preferred shape: validate canonical version metadata, select an existing GitHub Release tag, download the already-built release artifact, and publish that artifact with `tcli`.

## GitHub pre-release 0.5.0

Run the Build workflow manually on the candidate branch to build the ZIP, verify the archive and embedded core pins, and retain `Emberglass-0.5.0-pre.zip` as a run artifact. The GitHub pre-release job uses the same packaging helper. The ZIP contains `Emberglass.dll`, `manifest.json`, `README.md`, `CHANGELOG.md`, and `icon.png`. Install external consumers separately.

Thunderstore publication is deferred for 0.5.0. The manual Thunderstore job expects loose release assets and an earlier core pin. Skip the Thunderstore rehearsal and publication steps below for this candidate.

### Public API candidate

Local Windows offline pins after the public API cut

| File | SHA-256 |
| --- | --- |
| Emberglass.dll | `C1342F046DF12E7B0A508989DD10951B2583BEACB0EEFE29A891B0DB46F5D54A` |
| Emberglass-0.5.0-pre.zip | `FAB598ABE92C48C9B5033D755F168C57849A20421A4FD937E7BEB962C3E39E2C` |

The DLL module version ID is `94bd9881-6d38-4974-812a-cfeb1213cdb1`.
The ZIP preview uses Git-normalized working files. Confirm the committed and
hosted packages match before relying on these pins.

Keep the draft blocked until the exact packaged DLL passes fresh paired startup,
authenticated stock-root join and reconnect with client readback and one notice
per connection, and the enabled Bloodcraft/Eclipse bridge. Require authenticated
registration, then config and progress, without legacy fallback. Verify retired
and conflicting enrollments on disposable profiles before any save read or write.
Recheck the hosted ZIP against the local pins. Older runtime receipts apply only
to their named binaries.

### Historical private compatibility baseline

The procedures and live results below describe earlier builds. The public DLL
does not run Stone, register legacy demo buffs or remove saved buffs. Preserve
the complete original installation and world. See the
[compatibility inventory and recovery notes](../.codex/compatibility/F1050F24/README.md).

The Windows baseline at `1841c09` has core SHA-256
`F1050F240CC9339BC489AB2E3DD89E905573417A33D9C1CD8952090A118A0C13`
and module version ID `1014773e-eec2-4ef0-90f7-b4e815c2fbc9`.

### Stock-root recipes on join and reconnect

An independent server-only author used `PrefabRecipe.DeclareStockRoot` with a
supported stock component and ordered buffer. The client verified the clone
on the first join and again on reconnect. Each connection received one
readiness notification tied to its own offer.

### Planned buff uninstall on the candidate core

On Windows V Rising server build `1.1.15.0-r101082-b2`, the qualified core above
passed planned uninstall for two saved enrollments whose retained declarations
were rebound to its module version ID.

- `example.plainclone` revision 5 with one enrolled Blood Rage buff.
- HarvestAuthor (`example.harvest`) revision 2 with one buff on its unique offline owner.

In each test, with the consumer absent, the server requested removal once,
verified clearance before the first autosave, and preserved the cleaned save.
A separate stock server loaded those exact bytes with Emberglass and the
consumer absent and completed one autosave. Both results are specific to the
recorded core and saved enrollments.

#### Operator procedure for a tested enrollment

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

[Authoring a planned-removal declaration](API.md#experimental-planned-removal-declaration)

### Fresh and exact-legacy Blood Rage startup

The candidate removes the built-in demo buff application. In server-only
startup checks with Stone off, a fresh installation created no demo clone or
manifest. An exact legacy entry registered before orphan cleanup and
materialized one clone once its stock source was available. The manifest was
preserved byte for byte. Offline coverage verifies that a conflicting legacy
entry blocks orphan cleanup before destruction.

### Paired boot with the migrated Stone1 enrollment

On the recorded candidate, the server loaded the saved Stone with its matching
consumer, retained 0.5.0 declaration, and original 0.4.0 `.pre-migration` backup.
The paired client matched the signed Stone index and stock session before
first Receive and displayed the saved Stone in slot 12. This was a save-free
boot. [Historical Stone configuration and rollback](stone-startup-integration.md)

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

The Windows V Rising `1.1.15.101082` rehearsal paired fresh profiles with Stone
off, then loaded a disposable Stone1 save on a same-host, server-first boot
without saving or regranting the item. The matching consumer ran on the server
only. [Historical pairing and profile instructions](stone-startup-integration.md)

| Tested artifact | SHA-256 |
| --- | --- |
| `Emberglass-0.5.0.zip` | `2CD258BDFC5A1C1B359838926C8C4754CECF4D4B9E19651A9C9FDBA821B19831` |
| Packaged `Emberglass.dll` | `2AA23423E0D065ECD191B798E976BABE1727B407914AC80CCAEA235722D55604` |
| Separate `StoneConsumer.dll` | `5324B2CE5DC28EC6AE854379667BFEAD92668BB8AEB7B1197E2F3803D7DE1CCB` |

## 0.5.0 planned uninstall for the tested Stone1 enrollment

A separate successor server DLL
(`6814D0B45E8A473BC02553FBEA1E311FFB14B29634FF9F37D27816FE93A349FC`)
qualified removal of the single saved Stone on a disposable copy, with the
consumer absent and the enrolled player offline. Stock loaded the exact
cleaned export and completed one autosave. This result applies to that
successor DLL and Stone1 enrollment.

## 0.4.0 to 0.5.0 declaration upgrade for the tested Stone1 enrollment

The tested upgrade used core
`4920EA3719DE833F80A8203CB03847346BA8B74DADF897279E8135E63C55E2ED` on both
endpoints. Keep the matching consumer on the server and start with a disposable
copy of the enrolled save and declaration. Use the server profile
`stone-consumer-v1-migrate` and the paired client profile `stone-item-v1`.
Preserve the upgraded declaration and the original `.pre-migration` backup.

The tested boot confirmed the saved item without a save or regrant. If protected
startup refuses, restore the matching pre-upgrade core, consumer, profiles,
trust files, declaration, and save before using the enrolled world again.
[Historical Stone configuration and rollback](stone-startup-integration.md)

## Historical 0.5.0 Bloodcraft/Eclipse compatibility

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
