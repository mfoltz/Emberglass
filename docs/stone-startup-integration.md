# Stone startup integration on the 0.4.0 base

Stone defaults to off when the config file or its managed profile setting is absent.
Pair the pinned Windows server and client on a disposable stock world with Stone off. Both endpoints need their ordinary handshake trust files before opting in.
This integration uses the same-host, server-first index exchange. The server publishes the signed index after the loader returns. The client compares its local index and stock session before first Receive.

For offline integration and a future disposable boot, the server play profile is
`stone-consumer-v1` with `TargetConsumer = io.zfolmt.stone-consumer` under `[ManagedPrefabs]` in `BepInEx/config/io.zfolmt.Emberglass.cfg`. Install the matching consumer on the server only. The paired client uses `Profile = stone-item-v1` under the same section. A missing provider, invalid config, or conflicting declaration refuses protected startup.

Retain the original save, profiles, trust files, matching core and consumer, and declaration as a rollback set. The declaration includes the core module version ID. An older declaration must refuse on this build. Preserve it with its backup. A separately qualified migration is required before upgrading an enrolled world. To recover, restore the matching installation and profile or return to the verified backup.

This integration exposes play profiles only. Use the previously qualified matching package and a disposable backup for planned uninstall. This build has offline verification only.
