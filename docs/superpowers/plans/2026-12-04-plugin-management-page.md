# Plugin Management Page Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Install a `.lplug4` via a file dialog and show one card per installed Loupedeck plugin with its own buttons, via a generic extension of the SDK settings page.

**Architecture:** SDK 1.39 gains optional members on `PluginSettingAction` (section, file pick, confirm), a status on heading descriptors and `IPluginHost.RequestSettingsRefresh()`. The core arranges schema + actions into sections in a pure, tested function and renders buttons inside their card. The bridge declares one heading per session with its buttons and an "Install .lplug4…" header button.

**Tech Stack:** C# / .NET, Avalonia 12, CommunityToolkit.Mvvm, xunit.

**Spec:** `docs/superpowers/specs/2026-12-04-plugin-management-page-design.md` (bridge repo).

**Repos and branches (no branch switching, no push):**
- SDK: `C:\!Code\LoupixDeck.PluginSdk`, branch `feature/plugin-input`
- Core: `C:\!Code\LoupixDeck-wt-plugin-input`, branch `feature/plugin-input` (SDK is the submodule `LoupixDeck.PluginSdk/`)
- Bridge: `C:\!Code\LoupixDeck.Plugin.LPlugBridge`, branch `master`
- Wiki: `C:\!Code\LoupixDeck.PluginSdk.wiki`, branch `feature/plugin-input`

## Global Constraints

- SDK version stays `1.39.0`; `AssemblyVersion` stays `1.0.0.0`.
- Every new SDK member is optional / has a default; old plugins on the new host and new plugins on an old host keep working. No existing SDK member changes signature.
- New `IPluginHost` members follow the existing pattern: no default implementation, XML doc ends "Added in SDK 1.39; on an older 1.x host the call throws `MissingMethodException`."
- Core coding rules (CLAUDE.md): `[ObservableProperty] public partial` form, explicit types (no `var`), file-scoped namespaces, `sealed`, English code/comments/log text.
- Every new visible core string: key in `LoupixDeck/Localization/Strings/en.json`, `de.json`, `es.json`; looked up with `Loc.Tr` / `{loc:Tr}`.
- Bridge visible strings: English literal passed through `Tr(...)`, plus entries in `strings.de.json` and `strings.es.json`.
- One concern per commit. Never push. No `Co-Authored-By` or AI attribution in commit messages.
- After rebuilding the SDK: delete `%USERPROFILE%\.nuget\packages\loupixdeck.pluginsdk\1.39.0` before restoring the bridge (same-version cache).

## Review Focus

1. A plugin built before this change (all actions without `Section`, e.g. one "Test connection") — expected: looks exactly as today (one card titled "Connection" with result pill). Pinned in Task 2 (`LegacyActionsAllGoToHeader`) and the Task 3 manual check.
2. "Remove" deletes the card that holds its button — expected: the result message appears in the header area, no crash. Pinned in Task 3 (`CarryTarget` test).
3. File dialog cancelled — expected: nothing invoked, no message, button enabled again. Task 3 manual check.
4. Refresh storm: the bridge raises `Changed` many times per second during start-up — expected: refreshes coalesce, no flicker loop, no exception; a refresh for a plugin whose detail pane is not open is ignored; a pane with unsaved edits is not rebuilt. Task 4.
5. Action whose `Section` names no heading (typo, removed session) — expected: shown in the header, not dropped. Task 2 (`UnknownSectionGoesToHeader`).

---

### Task 1: SDK members

**Files (SDK repo):**
- Create: `PluginFilePick.cs`, `PluginSettingStatus.cs`
- Modify: `PluginSettingAction.cs`, `PluginSettingDescriptor.cs`, `IPluginHost.cs` (after `RequestMenuRefresh`)

**Interfaces — Produces:**
- `public sealed class PluginFilePick { public required string Title { get; init; } public string FilterName { get; init; } = ""; public IReadOnlyList<string> Extensions { get; init; } = []; }` — extensions without dot, e.g. `"lplug4"`.
- `public enum PluginSettingStatus { None, Ok, Warning, Error }`
- `PluginSettingAction`: `public string? Section { get; init; }`, `public PluginFilePick? PickFile { get; init; }`, `public Func<string, Task<string>>? InvokeWithFile { get; init; }`, `public string? Confirm { get; init; }`. `Invoke` stays `required`.
- `PluginSettingDescriptor`: `public PluginSettingStatus Status { get; init; } = PluginSettingStatus.None;` (read only for `Heading`).
- `IPluginHost`: `void RequestSettingsRefresh();`

- [ ] **Step 1:** Add the members with XML docs. Each doc states the behaviour from the spec and "An older host ignores this" (for `PickFile`: "calls `Invoke` instead"; for `Section`: "shows the button with the others").
- [ ] **Step 2:** `dotnet build LoupixDeck.PluginSdk.csproj -c Release` → `Build succeeded`, 0 warnings new; `nupkg/LoupixDeck.PluginSdk.1.39.0.nupkg` updated.
- [ ] **Step 3:** Commit `Let a settings action ask for a file, sit in a section and ask first` (all Task 1 members, incl. `RequestSettingsRefresh`: one concern, the settings page API).
- [ ] **Step 4:** In the core worktree submodule: `git -C LoupixDeck.PluginSdk fetch C:/!Code/LoupixDeck.PluginSdk feature/plugin-input && git -C LoupixDeck.PluginSdk checkout FETCH_HEAD`; core commit `Bump the SDK submodule to the settings page additions`.

### Task 2: Core — arrange schema and actions into sections (pure)

**Files (core):**
- Create: `LoupixDeck/ViewModels/Plugins/PluginFormLayout.cs`
- Create test project: `LoupixDeck.PluginSettings.Tests/LoupixDeck.PluginSettings.Tests.csproj` (copy of `LoupixDeck.FnLayer.Tests.csproj`), `LoupixDeck.PluginSettings.Tests/PluginFormLayoutTests.cs`; add it to `LoupixDeck.slnx`.

**Interfaces — Produces:**
```csharp
public sealed record FormSection(string Key, string Title, string Description, PluginSettingStatus Status,
    IReadOnlyList<PluginSettingDescriptor> Fields, IReadOnlyList<PluginSettingAction> Actions);
public sealed record FormLayout(IReadOnlyList<FormSection> Sections, IReadOnlyList<PluginSettingAction> HeaderActions);
public static class PluginFormLayout
{
    public static FormLayout Arrange(IReadOnlyList<PluginSettingDescriptor> schema, IReadOnlyList<PluginSettingAction> actions);
}
```
Rules: fields before the first heading form an untitled section (`Key` = `""`) only if it has fields; every heading starts a section even with no fields; an action whose `Section` equals a heading key goes to that section; any other action (null, empty, unknown key, or the `""` key) goes to `HeaderActions`. Order is preserved everywhere. `schema`/`actions` may be null → treated as empty.

- [ ] **Step 1: Failing tests** in `PluginFormLayoutTests`:
  - `HeadingWithoutFieldsIsASection` — schema `[Heading "a"]` → 1 section, Key `"a"`, 0 fields.
  - `LeadingFieldsGetUntitledSection` — `[Text "x", Heading "a"]` → sections Keys `["", "a"]`; `[Heading "a"]` → no `""` section.
  - `ActionGoesToItsSection` — action `Section="a"` → `Sections[0].Actions` contains it, `HeaderActions` empty.
  - `LegacyActionsAllGoToHeader` — two actions without `Section` → both in `HeaderActions`, in order.
  - `UnknownSectionGoesToHeader` — `Section="missing"` → `HeaderActions`.
  - `StatusIsCopiedFromHeading` — heading with `Status = Warning` → section `Status == Warning`.
- [ ] **Step 2:** `dotnet test LoupixDeck.PluginSettings.Tests` → FAIL (type missing).
- [ ] **Step 3:** Implement `PluginFormLayout.Arrange`.
- [ ] **Step 4:** `dotnet test LoupixDeck.PluginSettings.Tests` → 6 passed.
- [ ] **Step 5:** Commit `Arrange a plugin's settings and buttons into sections`.

### Task 3: Core — render buttons in their card, file pick, confirm, status

**Files (core):**
- Modify: `LoupixDeck/ViewModels/Plugins/PluginDetailViewModel.cs` (`BuildForm`), `PluginSettingGroupViewModel.cs`, `PluginConnectionViewModel.cs` (`PluginActionRowViewModel.RunAsync`), `LoupixDeck/Views/Plugins/InstalledPluginsPage.axaml` (connection card ~l.236, groups ~l.277), `LoupixDeck/Utils/FileDialogHelper.cs`, `Localization/Strings/{en,de,es}.json`
- Test: `LoupixDeck.PluginSettings.Tests/PluginFormLayoutTests.cs`

**Interfaces:**
- Consumes: `PluginFormLayout.Arrange`, Task 1 members.
- Produces:
  - `PluginSettingGroupViewModel(string key, string title, string description, PluginSettingStatus status, string pluginId)` with `string Key`, `PluginSettingStatus Status`, `bool HasStatus`, `PluginConnectionViewModel Buttons` (null when the section has no actions), `bool HasButtons`.
  - `PluginDetailViewModel.Connection` = header actions (unchanged name). New `bool ShowConnectionTitle` = true when no section has actions (legacy look); false → the header renders as a plain right-aligned button bar with its result pill, no card title.
  - `PluginDetailViewModel.Rebuild()` public: `BuildForm()` that keeps the last result message (used by Task 4).
  - `public static string PluginFormLayout.CarryTarget(string pressedSection, IReadOnlyList<FormSection> rebuilt)` → `pressedSection` if a section with that key still exists, else `null` (= header).
  - `FileDialogHelper.OpenFileDialog(string title, string filterName, IReadOnlyList<string> extensions, Window owner = null)` → path or null on cancel. Name must not clash with the existing parameterless `OpenFileDialog()`; overload is fine.

- [ ] **Step 1: Failing tests:** `CarryTargetKeepsExistingSection` (`"a"` with section `a` present → `"a"`), `CarryTargetFallsBackToHeader` (`"a"` with no section `a` → `null`), `CarryTargetHeaderStaysHeader` (`null` → `null`).
- [ ] **Step 2:** `dotnet test LoupixDeck.PluginSettings.Tests` → the 3 new tests FAIL.
- [ ] **Step 3:** Implement `CarryTarget`; rewrite `BuildForm` over `Arrange` (fields → rows as today; section actions → `group.Buttons`; header actions → `Connection`). After an action, carry `ResultText`/`IsFailure` to `CarryTarget(...)`'s card.
- [ ] **Step 4:** `PluginActionRowViewModel.RunAsync`: if `Confirm` is set → `ConfirmDialogHelper.AskYesNoAsync(WindowHelper.GetActiveWindow(), <plugin-translated label>, <plugin-translated Confirm>)`; No → return without calling anything. If `PickFile` is set and `InvokeWithFile` is not null → open the dialog; null path → return without message; else `InvokeWithFile(path)`. Otherwise `Invoke()` as today. Plugin texts (`Title`, `FilterName`, `Confirm`) go through `LocalizationManager.Instance.TrText(text, pluginId)`.
- [ ] **Step 5:** AXAML: groups render a title line with status marker (`Ok` green dot, `Warning`/`Error` with the existing `pill warn` style colours) shown when `HasStatus`, the description, rows, then `Buttons` (WrapPanel right-aligned, result pill above). Header: today's connection card when `ShowConnectionTitle`, else button bar above the first card. New string keys: `Plugins_StatusOk`, `Plugins_StatusWarning`, `Plugins_StatusError` (marker tooltips) in en/de/es.
- [ ] **Step 6:** `dotnet test LoupixDeck.PluginSettings.Tests` → 9 passed; `dotnet build LoupixDeck/LoupixDeck.csproj` → succeeded.
- [ ] **Step 7: Manual:** Audio plugin (or any plugin with one action and no sections) looks as before. Dialog cancel = no message, button re-enabled.
- [ ] **Step 8:** Commit `Show a plugin's settings buttons in the card they belong to`.

### Task 4: Core — `RequestSettingsRefresh`

**Files (core):** `LoupixDeck/Services/Plugins/PluginHost.cs` (ctor param after `requestMenuRefresh`, member next to `RequestMenuRefresh` l.151), `PluginManager.cs` (event + local function next to `RequestMenuRefresh` ~l.978), `ViewModels/Plugins/InstalledPluginsViewModel.cs`.

**Interfaces:**
- Produces: `PluginManager.event Action<string> SettingsRefreshRequested` (plugin id; fires on the plugin's thread; subscriber exceptions caught and logged like `MenuRefreshRequested`).
- Consumes: `PluginDetailViewModel.Rebuild()`, `HasUnsavedChanges`, `PluginId`.

- [ ] **Step 1:** Wire `PluginHost.RequestSettingsRefresh()` → `PluginManager.SettingsRefreshRequested(id)`.
- [ ] **Step 2:** `InstalledPluginsViewModel` subscribes (and unsubscribes where it drops other manager events). Handler: set a pending flag; if not already pending, `Dispatcher.UIThread.Post` a single rebuild (coalescing). On the UI thread: clear the flag; if `Detail?.PluginId == id && !Detail.HasUnsavedChanges` → `Detail.Rebuild()`; otherwise nothing.
- [ ] **Step 3:** `dotnet build` → succeeded. Manual with the bridge after Task 5: kill a Loupedeck plugin process → its card turns to Error without a click; editing a field in another plugin and triggering refresh does not lose the edit.
- [ ] **Step 4:** Commit `Let a plugin ask for its settings page to be rebuilt`.

### Task 5: Bridge — cards, install via dialog, live refresh

**Files (bridge):** `LPlugBridgePlugin.Settings.cs`, `LPlugBridgePlugin.cs` (`OnBridgeChanged` l.73), `strings.de.json`, `strings.es.json`; test: `tests/LoupixDeck.Plugin.LPlugBridge.Tests/SettingsPageTests.cs`.

**Interfaces — Produces (internal static, testable):**
- `internal static bool HostHasFilePicker(Version hostSdk)` → `hostSdk >= new Version(1, 39)`. Called with `SdkInfo.Version`.
- `internal static PluginSettingStatus StatusOf(SessionState state, PluginStatusInfo? status)`: `Failed` → `Error`; `Starting` → `Warning`; `Running` with status non-null, non-empty message and status not `Normal` (ordinal ignore case) → `Warning`; `Running` otherwise → `Ok`; `Stopped` → `None`.

- [ ] **Step 1: Failing tests** `SettingsPageTests`: `FilePickerFrom139` (1.39.0 → true, 1.38.0 → false); `StatusOf` theory: (Failed,null)→Error, (Starting,null)→Warning, (Running,null)→Ok, (Running,{Status="Warning",Message="Not logged in"})→Warning, (Running,{Status="Normal",Message="x"})→Ok, (Stopped,null)→None. Make the plugin assembly `InternalsVisibleTo` the test project if not already.
- [ ] **Step 2:** Delete the 1.39.0 NuGet cache folder, `dotnet test tests/LoupixDeck.Plugin.LPlugBridge.Tests` → new tests FAIL.
- [ ] **Step 3:** Implement. New host (`HostHasFilePicker(SdkInfo.Version)`): no `InstallHeading`/`PackagePath`; header action "Install .lplug4…" with `PickFile = new() { Title = "Install a Loupedeck plugin", FilterName = "Loupedeck plugin", Extensions = ["lplug4"] }`, `InvokeWithFile = path => InstallFromAsync(path)`, `Invoke` = today's `InstallAsync` (text-field path). Per session: heading as today plus `Status = StatusOf(...)`; log in/out, "Restart", "Remove" with `Section = "Package." + name` and short labels (no plugin name in the label); "Remove" gets `Confirm = "Remove {0} and its settings?"` formatted with the display name. Old host: today's schema and actions unchanged. Extract the install body to `InstallFromAsync(string path)` used by both paths.
- [ ] **Step 4:** `OnBridgeChanged` additionally calls `_host?.RequestSettingsRefresh()` inside `try { } catch (MissingMethodException) { }` (same pattern as `RefreshRequirements`).
- [ ] **Step 5:** New strings (`Install .lplug4…`, `Install a Loupedeck plugin`, `Loupedeck plugin`, `Restart`, `Remove`, `Log in`, `Log out`, `Remove {0} and its settings?`) in `strings.de.json` and `strings.es.json`.
- [ ] **Step 6:** `dotnet test tests/LoupixDeck.Plugin.LPlugBridge.Tests` → all pass; `dotnet build -c Release` → succeeded.
- [ ] **Step 7: Manual** (core from `C:\!Code\LoupixDeck-wt-plugin-input`, bridge via `loupix install --debug`): 2–3 installed plugins → one card each with status marker and buttons; Install opens a dialog filtered to `.lplug4`; Remove asks first and its message shows in the header; killing a plugin process updates its card.
- [ ] **Step 8:** Commit `Manage each Loupedeck plugin in its own card and install from a file dialog`.

### Task 6: Wiki

**Files (wiki):** `Advanced-Settings-Page.md`, `API-Reference.md`, `Changelog.md` (1.39 entry).

- [ ] **Step 1:** Document `Section`, `PickFile`/`InvokeWithFile`, `Confirm`, `PluginSettingDescriptor.Status`, `IPluginHost.RequestSettingsRefresh()` with one short example (a heading per item with its buttons, a header button with `PickFile`) and the old-host behaviour. Follow the wiki repo's `CLAUDE.md` style.
- [ ] **Step 2:** Commit `Document settings buttons per section, file pick and settings refresh`.
