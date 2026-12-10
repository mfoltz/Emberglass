# API Inventory

This document tracks the public API surface of Emberglass. Each entry is labeled as **Stable**, **Supporting**, **Experimental**, or **Deprecated**. For the networking beta, `VNetwork` is the primary public promise; other APIs are listed so consumers can make explicit stability decisions instead of treating the whole assembly as equally mature.

Status meanings:

- **Stable**: part of the networking beta promise.
- **Supporting**: usable public API that existing Emberglass features rely on, but not the headline beta promise.
- **Experimental**: available for early validation, but still subject to shape changes.
- **Deprecated**: retained for compatibility only.

## Emberglass.API.Shared

### Stock root recipes (experimental)

A server-only mod can call `PrefabRecipe.DeclareStockRoot` during plugin load.
The client needs Emberglass and the same supported stock layouts. For example:

```csharp
var recipe = PrefabRecipe.DeclareStockRoot(pluginGuid, "My_OrderedRecipe", sourceGuid, 1, root =>
{
    root.SetComponent(new ProjectM.Age { Value = 9.5f });
    root.SetBuffer(new ProjectM.RecipeRequirementBuffer[]
    {
        new() { Guid = boneGuid, Amount = 2 },
        new() { Guid = hideGuid, Amount = 6 }
    });
});
recipe.ClientReady += player => OnRecipeReady(player);
```

Use `AddComponent<T>()` or `AddBuffer<T>()` to ensure presence and preserve inherited
values. A missing component starts at zero and a missing buffer starts empty.
Set replaces the complete value or ordered buffer. An empty array keeps the buffer
present. Remove drops the component or buffer. Client readiness requires matching
clone readback for the authenticated offer on that connection.

Each declaration applies to the root on both ends and uses quarantine cleanup.
It accepts up to two distinct stock types, 32 buffer elements, and 1,024 encoded
bytes. Supported layouts are unmanaged `ProjectM.Shared` value types with
contiguous public fields composed of 32-bit integers, floats, or nested supported
values. Runtime checks also verify the ECS category and element size. Zero-sized
tags, reference-bearing layouts, and linked-child edits are outside this path.
Use the existing planned-removal API for its documented fixture.

| API | Status | Notes |
| --- | --- | --- |
| `VNetwork` | Stable | Typed packet registration, send helpers, ready events, and request/response helpers for the networking beta. Prefer callback request helpers for Unity/IL2CPP/ECS-facing code; `SendRequestAsync` remains available for compatibility and completes through the main-thread invoker when one is available. |
| `VWorld` | Supporting | World/context utilities and shared state. |
| `VEvents` | Experimental | Semantic runtime event helpers (`VEvents.IGameEvent`, `VEvents.GameEvent<T>`, `VEvents.ModuleRegistry`). Keep scoped to runtime facts while the subscription surface and observer proofs harden. |
| `VBehaviour` | Supporting | Shared MonoBehaviour base. |
| `VExtensions` | Supporting | Entity/component convenience extensions. |
| `IExtensions` | Supporting | Entity/component interface extensions. |
| `IMainThreadInvoker` | Supporting | Main-thread scheduling contract. |
| `MainThreadInvoker` | Supporting | Main-thread scheduling implementation. |
| `UnmanagedDetourManager` | Experimental | Unmanaged system detour helpers (`DetourHandle`, `UnmanagedPrefix`, `UnmanagedPostfix`). Keep experimental until a public runtime proof and docs pass cover the intended support boundary. |

## Emberglass.API.Shared.Config

| API | Status | Notes |
| --- | --- | --- |
| `ConfigSpec<TSettings>` | Supporting | Config binding registration. |
| `LiveSettings<TSettings>` | Supporting | Immutable live settings snapshots. |
| `ReloadContext<TSettings>` | Supporting | Reload context data passed to observers. |
| `IBinding<TSettings>` | Supporting | Config binding abstraction. |
| `Binding<TSettings, TValue>` | Supporting | Config binding implementation. |
| `ConfigScope` | Supporting | Declares whether a binding is Client, Server, or Shared. |
| `ReloadPolicy` | Supporting | Declares when menu-driven changes request reloads (None, OnChange, Manual). |
| `ServerConfigChangeRequest<TValue>` | Supporting | Client request payload for server-scoped config updates. |
| `ServerConfigChangeResponse<TValue>` | Supporting | Server response payload for config updates (authoritative value + rejection reason). |
| `ServerConfigChangeValidation<TValue>` | Supporting | Validation result for server-scoped config updates. |
| `ServerConfigChangeHandlers` | Supporting | Server-side registration of config change handlers. |
| `MySettings` | Experimental | Demo-only sample settings model. |
| `MySettingsSpec` | Experimental | Demo-only binding spec for `MySettings`. |
| `ConfigDemo` | Experimental | Demo-only wiring example for live settings. |

`Binding<TSettings, TValue>` now includes `ConfigScope` and `ReloadPolicy` metadata. `MenuOptionBindings` honors
`ReloadPolicy.OnChange` by requesting reloads only when a menu option actually changes its value; `ReloadPolicy.None`
and `ReloadPolicy.Manual` suppress automatic reloads so callers can opt out or trigger reloads explicitly.

Server-scoped bindings (`ConfigScope.Server`) now use the main-thread callback request/response flow when driven by menu options:

1. Client menu changes send `ServerConfigChangeRequest<TValue>` to the server.
2. The server must register the binding with `ServerConfigChangeHandlers.RegisterBinding` (handled automatically
   when `ConfigSpec.Bind` runs on the server) to validate and apply the change.
3. The server responds with `ServerConfigChangeResponse<TValue>`, including the authoritative value and an optional
   rejection reason.
4. The client applies the authoritative value when the response arrives and triggers reloads when the binding's
   reload policy requires it.

Server-side handlers must be in place for each server-scoped binding, or change requests will be rejected.

## Emberglass.API.Client

| API | Status | Notes |
| --- | --- | --- |
| `KeybindManager` | Supporting | Keybind registration and persistence plus UI-driven keybind menu entries (`IKeybindMenuEntry`). Menu entries are visual only; persisted data remains the actual keybind values. |
| `Keybinding` | Supporting | Keybind model. Persistence only covers keybind values; menu entries are UI-only (`IKeybindMenuEntry`). |
| `IKeybindMenuEntry` | Supporting | UI-facing keybind menu entry descriptor. Menu entries are visual only and do not change persisted keybind values. |
| `MenuOptionBindings` | Supporting | Settings-to-menu binding helpers; reloads fire only when values change and the reload policy is `OnChange`. |
| `MenuOption` | Supporting | Base menu option types (`MenuOption<T>`, `Toggle`, `Slider`, `Dropdown`) with control scope and reload metadata for UI labeling. |
| `MenuOptionControlScope` | Supporting | Declares whether a menu option is client-only (live) or server-controlled. |
| `OptionsManager` | Supporting | Options registration (`IMenuEntry`). Menu entries can include UI-only entries (for example, dividers), while persistence only covers registered `MenuOption` values. |
| `LocalizationKeyManager` | Supporting | Localization key registration. |
| `ClientModules` | Supporting | Client event modules (`ConnectionModules.ClientHandshakeModule`). |

Menu options can now surface status labels in their descriptions. Set `MenuOption.ControlScope` to
`ClientOnlyLive` or `ServerControlled` and `MenuOption.RequiresReload` to indicate reload requirements.
`MenuOptionBindings` populates these values automatically based on binding scope and reload policy, and
the UI appends localized labels such as "Client-only (live)", "Server-controlled (requires server approval)",
and "Reload required" when applicable.

## Emberglass.API.Server

| API | Status | Notes |
| --- | --- | --- |
| `Players` | Supporting | Online player helpers. |
| `ServerModules.PlayerPresenceModules` | Experimental | Server-side player character presence events (`PlayerCharacterAttached`, `PlayerCharacterDetached`) emitted by the first injected observer proof. |
| `ServerModules` | Supporting | Server event modules (`ConnectionModules.UserConnected`, `UserDisconnected`, `UserCreated`, `UserKicked`). |

## Emberglass.Systems

| API | Status | Notes |
| --- | --- | --- |
| `VSystemBase` | Experimental | Non-generic ECS system helper plus `InstallWork<TWork>` bridge for query/handle setup. Keep ChunkJob and native-resource planning experimental until a runtime proof promotes the surface. See the [SystemBase foundation posture](systembase.md) for the supported contribution shape and parked follow-ups. |
| `VSystemBuilder.ChunkJob<TJob>` / `IChunkJob` | Experimental | Synchronous per-chunk iteration over a named query, with refreshed handles/lookups and scoped temp chunk allocation. Intended for simple Bloodcraft-style query scans, not command buffers, deferred mutation queues, or broad scheduling abstractions. |

## Experimental plain-clone recipes

A server-only plugin can declare a plain clone during its BepInEx `Load()` using
`PrefabRecipe.Declare(pluginGuid, recipeName, stockPrefabGuid, revision)`.
Declare on the main thread before the first registration update. Use a positive
revision and a unique name within the plugin. Repeating the same declaration
returns its handle. Identity conflicts and late new declarations throw.

Subscribe to the handle's `ClientReady` event for the authenticated player's
platform ID, and use `IsReady(platformId)` on the main thread before use.
Readiness requires successful server registration and a matching client offer
acknowledgment. Disconnect or session reset expires it. Both endpoints require
the successor core. Only the server needs the consumer plugin.

For a Blood Rage root with one inherited stat modifier, the experimental overload
`Declare(provider, name, source, revision, new BuffRootEdit(4.5f, 0.125f, 0.5f))`
sets the lifetime duration and replaces the inherited modifier with two ordered
copies carrying those values. The server preserves the lifetime end action and
all other modifier fields. It offers the complete resulting values. The client
reads the registered clone back before acknowledging, including on reuse. The
server checks the returned digest against the offered values before raising
`ClientReady`. Use a new revision when changing authored edits. The edited path
has offline coverage; the reconnect result below applies to the plain recipe.

### Experimental six-operation root builder

Call `PrefabRecipe.DeclareRoot` during server plugin load. The supported layouts
are `RootLifetime` (duration and end action) and `RootStatModifier` (complete
modifier row). The latter maps to stock's `ModifyUnitStatBuff_DOTS`. Use
`AddComponent<RootLifetime>()` or `AddBuffer<RootStatModifier>()` to ensure
presence and preserve an inherited value. A newly added buffer starts empty.
`SetComponent` supplies a complete lifetime. `SetBuffer` copies and replaces
the entire sequence in order, including an explicitly empty sequence.
`RemoveComponent<RootLifetime>()` and `RemoveBuffer<RootStatModifier>()`
make the target absent. Omitting an operation leaves that target alone.

The successor also supports the zero-data stock tag `UnitMounterShareBuffTag`
through `AddComponent<RootUnitMounterShareBuffTag>()` and
`RemoveComponent<RootUnitMounterShareBuffTag>()`. The client checks presence
on the registered clone. Tag operations carry no component value.

Each operation accepts `PrefabEditTargets.Server`, `Client` or `Both` (default).
Declare at most one operation per target type per world. Set uses up to 32
modifier rows. For example, this recipe preserves the lifetime and clears the
modifier list while keeping the buffer present on both ends:

```csharp
var recipe = PrefabRecipe.DeclareRoot(pluginGuid, "Example_ClearedBuff", bloodRageGuid, 1, root =>
{
    root.AddComponent<RootLifetime>();
    root.SetBuffer(Array.Empty<RootStatModifier>());
});
```

All six operations have offline coverage. The revision 4 reconnect below covers the tested combination on the pinned build. Readiness compares the client clone's
readback with the expected client edits and is scoped to the connection and
offer. For persistent instances, the planned-removal declaration below has a
verified uninstall path for one revision-5 buff.

### Experimental planned-removal declaration

A server author can call `DeclareRootForPlannedRemoval` with a fresh recipe
identity to retain the revision and both world-specific edit plans. The default
`DeclareRoot` policy is quarantine. Reusing an enrolled identity with conflicting
removal terms refuses and preserves its original record. The legacy orphan scan
skips these planned-removal entries. Offline eligibility checks require the
declaring core build and physical absence of the consumer on the isolated
profile.

### Verified planned uninstall of the revision-5 buff

On Windows V Rising server build `1.1.15.0-r101082-b2`, Emberglass loaded a
disposable copy of Mitch’s saved world with the server consumer absent. Using
the migrated revision-5 declaration for `example.plainclone` and removal core
`1F0C1AD5CFD0C661403FB6175FA024CCA8264426FEF4DB29FB0432D8EBDD33BD`,
the pre-read guard resolved `Example_RemovableBloodRage` (prefab `-1142903639`)
and verified its root digest. With Mitch offline, Emberglass requested removal
and confirmed the same buff instance was gone before the first autosave. [Removal receipt](file:///C:/Users/mitch/AppData/Local/Emberglass/RemovableBuffUninstall04/live01/observed.json) · [Archived loader log](file:///C:/Users/mitch/AppData/Local/Emberglass/RemovableBuffUninstall04/live01/recovery-01/archive/server/LogOutput.log)

The removal run needed separate profile recovery after the disposable slot
retained only the new autosave. Recovery preserved the export and verified all
56 original server files and the original loader log before releasing both locks. [Recovery receipt](file:///C:/Users/mitch/AppData/Local/Emberglass/RemovableBuffUninstall04/live01/recovery-01/recovered.json)

Stock then loaded a fresh copy of that exact export
(`D2C3674B11B5C9587D6177EBD36ECC19A994639F486242B42793AF3F1E3B509E`) with
Emberglass and the consumer absent. It completed one autosave at 180 seconds
with zero variance. The 7,021,662-byte stock save had SHA-256
`560CD205A2C942FD9801CB7CA8BDFAA4E0B64D6DE2D3DFBDC4CA47AE6960C5FA`. The server
exited under runner control, and the original profile and loader log verified
before unlock. This qualifies planned uninstall for the tested declaration,
saved instance and build. [Stock reload receipt](file:///C:/Users/mitch/AppData/Local/Emberglass/RemovableBuffStock01/evidence/closeout.json) · [Completed stock autosave](file:///C:/Users/mitch/AppData/Local/Emberglass/RemovableBuffStock01/evidence/AutoSave_1.save.gz)

### Verified edited reconnect on the pinned build

The server-only example consumer declared `Example_BloodRage` revision 4
with an inherited lifetime, a present `UnitMounterShareBuffTag`, and a present
modifier buffer with zero rows. Mitch connected, disconnected and rejoined.
The client verified the registered clone in worlds 220 and 14510. For each
connection the server accepted a distinct offer after matching the client
readback digest and delivered one consumer notification. The observer checked
owned exit and restoration of both profiles. The attempt was save-free.

Core SHA-256: `FC68D59D258652F269DCE6312F79F7F40C1CEAFDAC6B899C51F314B2D158F68C`.
Server-only consumer SHA-256: `C02C1FF4F64253CB6B2EB04B43522BEB2C4EEFB6E1D7B85EFC869FD459A2BBE9`.
Local evidence: `%LOCALAPPDATA%/Emberglass/SixRootTagReconnect01/live01/closeout.json`,
SHA-256 `8BB8B87585856C65DFC02DBB5361AF1C6E6B62E3E932B7FEF981615A6D2C5D2C`.

### Verified reconnect on a disposable world

The external plugin `example.plainclone` declared `Example_BloodRage` revision 1
through the public API. On Mitch's first join and rejoin, the client verified the
clone and the server accepted its acknowledgment for that connection's offer.
The two offers had distinct IDs for the same recipe revision. The plugin's
`ClientReady` handler received exactly one notification on each connection.

Before rejoin, the observer verified that the destroy callback retired client
world 220 and stock recorded Mitch's `LeftGame`. The rejoin used world 10908.
This qualifies fresh-world reconnect for one unedited stock clone on successor
core `34235019…A7948A19`. Saved-world persistence and same-world reuse remain
unqualified. [Local reconnect closeout](file:///C:/Users/mitch/AppData/Local/Emberglass/PlainCloneReconnect05/live01/closeout.json)

[Example consumer](../.codex/tests/PlainCloneExample/Plugin.cs)
