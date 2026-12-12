# Historical Stone startup integration on the 0.4.0 base

**Historical builds only.** The public API package refuses retained Stone
enrollments even with the profile off or absent. Keep the original consumer,
matched core, config, trust files, world, declaration and rollback copy together.
Restore the full verified set before using this guide. Do not clear a refusal
by deleting files. See the [recovery notes](../../.codex/compatibility/F1050F24/README.md).

Stone defaults to off when the config file or its managed profile setting is absent.
Pair the pinned Windows server and client on a disposable stock world with Stone off. Both endpoints need their ordinary handshake trust files before opting in.
This integration uses the same-host, server-first index exchange. The server publishes the signed index after the loader returns. The client compares its local index and stock session before first Receive.

The server play profile for the qualified fresh install is
`stone-consumer-v1` with `TargetConsumer = io.zfolmt.stone-consumer` under `[ManagedPrefabs]` in `BepInEx/config/io.zfolmt.Emberglass.cfg`. Install the matching consumer on the server only. The paired client uses `Profile = stone-item-v1` under the same section. A missing provider, invalid config, or conflicting declaration refuses protected startup.

Retain the original save, profiles, trust files, matching core and consumer, and declaration as a rollback set. The declaration includes the core module version ID. An older declaration must refuse on this build. Preserve it with its backup. A separately qualified migration is required before upgrading an enrolled world. To recover, restore the matching installation and profile or return to the verified backup.

This integration exposes play profiles only. The 0.5.0 fresh-install rehearsal verified pairing and a save-free Stone1 boot. Later pinned successors qualified the [tested Stone1 declaration upgrade](../release.md#040-to-050-declaration-upgrade-for-the-tested-stone1-enrollment) and [planned uninstall](../release.md#050-planned-uninstall-for-the-tested-stone1-enrollment). The [release guide](../release.md#050-stone-fresh-install-qualification) records the exact ZIP and runtime results.

## Stone1 declaration upgrade

Only the separate [tested migration build](../release.md#040-to-050-declaration-upgrade-for-the-tested-stone1-enrollment)
qualified this procedure.

The tested upgrade used core
`4920EA3719DE833F80A8203CB03847346BA8B74DADF897279E8135E63C55E2ED` on both
endpoints. Keep the matching consumer on the server and start with a disposable
copy of the enrolled save and declaration. Use the server profile
`stone-consumer-v1-migrate` and the paired client profile `stone-item-v1`.
Preserve the upgraded declaration and the original `.pre-migration` backup.
