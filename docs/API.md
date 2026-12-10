# API Inventory

## Stock root recipes (experimental)

Use `PrefabRecipe.DeclareStockRoot` for a new server mod that edits supported
stock prefab roots. Declare on the main thread during the server plugin's
`Load()`, before prefab registration starts. Use the plugin GUID, a name unique
within that plugin, a stock prefab GUID, and a positive recipe revision. Change
the revision when the authored edits change. Both endpoints need a compatible
Emberglass core and the matching stock layouts. Only the server needs the
author plugin.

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

| Operation | Component | Buffer |
| --- | --- | --- |
| Ensure presence | `AddComponent<T>()` preserves the inherited value or adds a zero value | `AddBuffer<T>()` preserves inherited rows in order or adds an empty buffer |
| Set | `SetComponent(value)` replaces the complete value | `SetBuffer(values)` replaces all rows in order. An empty array leaves the buffer present |
| Remove | `RemoveComponent<T>()` makes the component absent | `RemoveBuffer<T>()` makes the buffer absent |

A declaration applies the same edits to the root on both endpoints. It allows
up to two distinct stock types, 32 elements per buffer, and 1,024 encoded bytes.
Supported layouts are unmanaged `ProjectM.Shared` value types with contiguous
public fields composed of 32-bit integers, floats, or nested supported values.
Emberglass also checks the ECS category and element size. Zero-sized tags,
reference-bearing layouts, and linked-child edits are outside this builder's
scope.

The server raises `ClientReady` once per recipe on an authenticated connection
after the client's clone readback matches the offer. The callback receives the
player's platform ID. Use `recipe.IsReady(platformId)` on the main thread before
using the generated prefab for that player. Disconnect or session reset expires
readiness.

First-join tests with independent server-only authors verified component
values, ordered buffer rows, inherited values and rows, and the difference
between empty and absent buffers on the tested builds.

Stock root recipes use quarantine cleanup. The separate
[experimental planned-removal declaration](#experimental-planned-removal-declaration)
describes enrollment for the tested saved-buff cases.

## Stability labels

`VNetwork` is the stable public promise of the networking beta.

- **Stable**: part of the networking beta promise.
- **Supporting**: usable public API that existing Emberglass features rely on, but not the headline beta promise.
- **Experimental**: available for early validation, but still subject to shape changes.
- **Deprecated**: retained for compatibility only.

## Emberglass.API.Shared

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

Existing mods can continue to use `Declare` for plain clones or the specialized
`BuffRootEdit` overload. New stock root edits start with
[`DeclareStockRoot`](#stock-root-recipes-experimental).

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
has offline coverage. A plain recipe passed a fresh-world reconnect on its tested core.

### Experimental six-operation root builder

For recipes that use the wrapper types, zero-data tag, or per-world targeting,
call `PrefabRecipe.DeclareRoot` during server plugin load. The supported layouts
are `RootLifetime` (duration and end action) and `RootStatModifier` (complete
modifier row). The latter maps to stock's `ModifyUnitStatBuff_DOTS`. Use
`AddComponent<RootLifetime>()` or `AddBuffer<RootStatModifier>()` to ensure
presence and preserve an inherited value. A newly added buffer starts empty.
`SetComponent` supplies a complete lifetime. `SetBuffer` copies and replaces
the entire sequence in order, including an explicitly empty sequence.
`RemoveComponent<RootLifetime>()` and `RemoveBuffer<RootStatModifier>()`
make the target absent. Omitting an operation leaves that target alone.

This builder also supports the zero-data stock tag `UnitMounterShareBuffTag`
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

All six operations have offline coverage. The tested revision 4 reconnect
preserved an inherited lifetime, a zero-data tag, and a present empty modifier
buffer. Readiness compares the client clone's readback with the expected client
edits for that connection and offer.

### Experimental planned-removal declaration

A server author can call `DeclareRootForPlannedRemoval` with a fresh recipe
identity to retain the revision and both world-specific edit plans. The default
`DeclareRoot` policy is quarantine. Reusing an enrolled identity with conflicting
removal terms refuses and preserves its original record. The legacy orphan scan
skips these planned-removal entries. The retained declaration is bound to the
declaring core's module version ID. The operator procedure requires that build
and physical absence of the consumer on the isolated profile. See the
[tested scope and recovery procedure](release.md#planned-buff-uninstall-on-the-candidate-core).

[Plain-clone example consumer](../.codex/tests/PlainCloneExample/Plugin.cs)

### HarvestAuthor revision-2 planned uninstall

The tested revision-2 enrollment retained a single `Harvest_Removable` buff on
one offline owner. The [operator guide](release.md#planned-buff-uninstall-on-the-candidate-core)
records the qualified core, the exact digest requirement, and the scope of the
revision-2 and revision-5 results.
