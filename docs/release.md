# Emberglass release flow

Emberglass follows the Vampire Reference Assemblies Thunderstore packaging workflow as the umbrella guidance for V Rising package normalization. Shared packaging rules should be adopted only when they are backed by evidence from multiple repos; Emberglass-specific release identity and API promises remain repo-owned.

Bloodcraft is the current concrete CI precedent for Thunderstore publication. Its release workflow proves the preferred shape: validate canonical version metadata, select an existing GitHub Release tag, download the already-built release artifact, and publish that artifact with `tcli`.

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

**Migration of existing declarations and planned uninstall remain unqualified for 0.5.0.** Keep an enrolled world's verified backup, matching core, consumer, profiles and declaration together for recovery. See the [Stone configuration and rollback instructions](stone-startup-integration.md).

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
- Rerun the Bloodcraft/Eclipse enabled bridge proof only if the release commit or release DLL changes after the 2026-05-13 green proof recorded in `docs/testing/bloodcraft-eclipse-bridge-proof.md`.
- Confirm the generated package zip hash matches the binary and receipt intended for upload.
- Keep `VEvents`, `VSystemBase`, detour helpers, config/menu/keybind helpers, and VShare outside the headline stable promise unless later proof promotes them.

## Shared vs repo-specific

Shared umbrella guidance belongs in the VRA Thunderstore packaging workflow when it is backed by evidence from multiple repos. Emberglass-specific release identity, API stability labels, proof receipts, dependency choices, and package wording stay in this repo.

Bloodcraft's workflow is a precedent, not a template dump. Emberglass should copy the contract only where it fits: version metadata validation, existing-release publication, allowed tag policy, and `tcli` publication. Build matrix details, changelog formatting, and package contents remain repo-owned unless the VRA workflow later normalizes them across the umbrella.
