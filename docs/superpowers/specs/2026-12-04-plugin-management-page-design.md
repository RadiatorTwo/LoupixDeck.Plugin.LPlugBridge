# Plugin management page: file picker and per-section buttons

Date: 2026-12-04. Repos: SDK (`LoupixDeck.PluginSdk`, branch `feature/plugin-input`), core
(`LoupixDeck`, worktree `LoupixDeck-wt-plugin-input`, branch `feature/plugin-input`), bridge
(`LoupixDeck.Plugin.LPlugBridge`, `master`), wiki (`LoupixDeck.PluginSdk.wiki`).

## Intent

The LPlugBridge settings page is the place where Loupedeck plugins are installed and managed.
Today it is a text box for a `.lplug4` path plus one flat list of buttons ("Restart VLC",
"Remove VLC", "Log in to Spotify", ...) at the bottom of the page. With a few plugins installed
that list is long and nothing ties a button to the plugin it acts on. The user wants:

1. Install by picking the file in a file dialog, not by typing its path.
2. One card per installed plugin, with its name, version, state and its own buttons.

Target look:

```
Loupedeck plugins                     [ Install .lplug4… ]

┌ VLC 2.1.0 ──────────────────────────────────────┐
│ ● Running, 14 actions                            │
│                           [Restart] [Remove]     │
└──────────────────────────────────────────────────┘
┌ Spotify 1.4 ────────────────────────────────────┐
│ ⚠ Not logged in                                  │
│                 [Log in] [Restart] [Remove]      │
└──────────────────────────────────────────────────┘
```

## Goals

- Generic SDK feature, not bridge-only: any plugin can put buttons into the card of a heading,
  put buttons in the page header, and have a button ask for a file first.
- The page refreshes itself when a plugin's state changes (crash, login state), not only after
  a button press.

## Non-goals

- A separate item-list capability (`IPluginItemList`, "approach B"). Can be added later beside A.
- Search, sort, enable/disable without removing, update checks, log viewer.
- Package icons from `actionicons`/`actionsymbols` (separate follow-up).

## Anti-goals

- Breaking existing plugins or hosts. Every new member is optional; an old plugin on a new host
  and a new plugin on an old host both keep working.
- UI code in the plugin (no Avalonia in the plugin, no own window).

## Approaches

- **A — extend the settings model (chosen).** Optional section key and file picker on
  `PluginSettingAction`, optional status on the heading descriptor, a refresh request on the
  host. The core already groups the schema into cards per heading; buttons move into those
  cards. Small SDK surface, existing plugins that group by heading benefit at once, fields and
  buttons can share a card.
- **B — new item-list capability.** Plugin returns items (id, title, status, buttons) plus page
  buttons; the core renders a separate card list. Gains host-side search/sort, per-item refresh
  without rebuilding the page, and a clean "settings vs. managed things" split. Rejected for
  now: a second render path and field model, no plugin has many items today. A does not block it.
- **Own window in the plugin.** Rejected: against the SDK's no-UI-in-plugin rule, threading, and
  coupling to the host's Avalonia version.

## Design

### SDK (stays version 1.39.0; it is not released yet)

`PluginSettingAction` gains optional members:

- `string? Section` — the `Key` of a `Heading` descriptor in `SettingsSchema`. The button shows in
  that heading's card. Null: the button shows in the page header (top, beside the title).
  A key that matches no heading: header too.
- `PluginFilePick? PickFile` — when set, the host first opens an open-file dialog with these
  options and calls `InvokeWithFile(path)` with the chosen path. Cancel: nothing is called.
- `Func<string, Task<string>>? InvokeWithFile` — used when `PickFile` is set.
- `string? Confirm` — when set, the host asks a yes/no question with this text before invoking
  (used for "Remove"). (Builder's call to include; the core already has `ConfirmDialogHelper`.)

`Invoke` stays `required`. For a file-pick action the plugin still sets `Invoke`; an old host
that does not know `PickFile` calls `Invoke`, so the plugin falls back to the old text-box path
there (see bridge).

New `PluginFilePick` (sealed class): `string Title`, `IReadOnlyList<string> Extensions`
(e.g. `["lplug4"]`), `string FilterName` (e.g. "Loupedeck plugin").

`PluginSettingDescriptor` gains optional `PluginSettingStatus Status` (enum: `None` (default),
`Ok`, `Warning`, `Error`), read only for `Heading`. The core draws a matching marker before the
heading's description.

`IPluginHost` gains `void RequestSettingsRefresh()`: the host rebuilds the plugin's settings page
if it is open (no-op otherwise). Same pattern as `RequestMenuRefresh()`; a plugin calls it
guarded by `catch (MissingMethodException)` for older hosts.

Docs: XML comments on every new member, including "an older host ignores this".

### Core

`PluginDetailViewModel.BuildForm`:

- A heading starts a card even if it has no fields (today a heading without rows is dropped, so
  the bridge's per-plugin headings are not shown at all). Keep dropping the untitled leading
  group when it is empty.
- Each group knows its heading key. Actions with a matching `Section` go into that group's
  button row; the rest go into one button bar at the top of the settings form (above the first
  card, right-aligned), not into a card. The old single
  "connection" card at the bottom goes away when every action has a home (header or section).
- A result message is shown in the card (or header bar) of the button that produced it and
  survives the rebuild after the action (today's carry-over, keyed by section). If that section
  no longer exists after the rebuild (e.g. after Remove), the message goes to the header bar.
- `PickFile`: open the file dialog (new `FileDialogHelper` method taking title, filter name and
  extensions), then call `InvokeWithFile`. `Confirm`: `ConfirmDialogHelper.AskYesNoAsync` first.
- `Status`: marker in the card's title line, before the title (green dot / warning / error),
  colours from the existing theme resources; drawn whether or not there is a description.
- `RequestSettingsRefresh()` in the plugin host implementation: marshal to the UI thread and
  call `BuildForm()` on the open detail page for that plugin, keeping unsaved field edits
  (skip the rebuild, or re-apply dirty values, if `DirtyCount > 0` — builder's call, unsaved
  edits must not be lost).
- New visible strings go to `en.json`, `de.json`, `es.json`.

### Bridge

- Schema (new host): no page heading; the page title is the plugin's own. One heading per session, key
  `Package.<name>`, label `"<DisplayName> <Version>"`, description = today's `Describe(session)`,
  `Status` = Ok when running and plugin status normal, Warning when starting or the plugin
  reports a non-normal status (e.g. not logged in), Error when failed.
- Actions: "Install .lplug4…" with `Section = null`, `PickFile` (`lplug4`), `InvokeWithFile` =
  install from that path. Per session: log in/out, Restart, Remove (with `Confirm`) with
  `Section = "Package.<name>"`.
- Old-host fallback: `SdkInfo.Version` at runtime is the host's SDK assembly (the bridge
  excludes the SDK from its output). Every released host is 1.38 or older; the only 1.39 host is
  the one built with this change. So: `SdkInfo.Version >= 1.39` means new host — no
  `PackagePath` field, Install via `PickFile`. Older host: keep today's `PackagePath` field and
  `Invoke` reading it. On an old host the buttons stay one flat list and Remove runs without a
  confirm prompt, as it does today; accepted.
- On a new host the bridge declares no fields at all, so there is no untitled leading group and
  no unsaved edits; `RequestSettingsRefresh()` can simply rebuild the page.
- Call `RequestSettingsRefresh()` from `BridgeService.Changed` (session state, status,
  preferences changed), guarded for older hosts.

### Wiki

Settings page: document `Section`, `PickFile`/`InvokeWithFile`, `Confirm`, `Status`,
`RequestSettingsRefresh()`; add to the 1.39 changelog entry.

## Constraints

- Coding rules of the workspace (CLAUDE.md): partial `[ObservableProperty]`, English code and
  strings, translations, one concern per commit, no push without being asked.
- SDK same-version rebuild: delete the NuGet cache entry `loupixdeck.pluginsdk/1.39.0` after
  rebuilding the SDK; core uses the SDK as a submodule (bump the submodule pointer).

## Verification

- SDK and core build; bridge builds against the rebuilt 1.39.0.
- Bridge tests pass.
- Manual: with 2–3 installed plugins the page shows one card each with its buttons; Install
  opens a dialog filtered to `.lplug4`; Remove asks first; killing a plugin's process updates
  its card without pressing a button.
- An existing plugin with settings (e.g. Audio) still renders as before.
