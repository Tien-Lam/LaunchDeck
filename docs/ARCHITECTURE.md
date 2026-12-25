# Architecture

## System Overview

LaunchDeck is an Xbox Game Bar widget (Win+G) that launches apps from a configurable grid. It runs as a single MSIX package containing two processes that communicate over App Service IPC.

```
+---------------------------+          App Service IPC          +----------------------------------+
|   LaunchDeck.Widget (UWP)  | <-------- ValueSet msgs -------> | LaunchDeck.Companion (.NET 4.8)   |
|                           |        com.launchdeck.service      |                                  |
|  - XAML grid UI           |                                   |  - EXE/URL/Store launch          |
|  - Game Bar integration   |                                   |  - Config file I/O               |
|  - Icon display           |                                   |  - Icon extraction               |
|  - User interaction       |                                   |  - Favicon fetching              |
|                           |                                   |  - File picker dialogs           |
|  Services/                |                                   |  - Store app enumeration         |
|    CompanionClient.cs     |                                   |  - WPF editor hosting            |
|  Models/                  |                                   |                                  |
|    LaunchItem.cs          |                                   |  Editor/ (WPF)                   |
+---------------------------+                                   |    EditorWindow, EditorViewModel  |
              |                                                 |    EditorModel, EditorManager     |
              |  references                                     |    StoreAppPickerWindow           |
              v                                                 |    MessageDialog, TileViewModel   |
+---------------------------+                                   |    RelayCommand, EditorTheme.xaml |
|  LaunchDeck.Shared         |                                   +----------------------------------+
|  (.NET Standard 2.0)      |                                                    |  references
|                           |                                                    v
|  LaunchDeckConfig         |                              +---------------------------+
|  LaunchItemConfig         |                              |  LaunchDeck.Shared         |
|  LaunchItemType (enum)    |                              |  (.NET Standard 2.0)      |
|  ConfigLoadResult         |                              |                           |
|  ConfigLoadStatus (enum)  |                              |  (same classes as left)   |
|  ConfigLoader (static)    |                              |                           |
|    Load, Save, ParseJson  |                              |                           |
+---------------------------+                              +---------------------------+
```

## Why Two Processes?

UWP apps run in a sandbox. They cannot:
- Launch arbitrary EXEs (`Process.Start`)
- Read files outside their package folder
- Show Win32 file picker dialogs
- Extract icons from EXE files

The companion is a full-trust .NET Framework 4.8 Win32 process that does all of this on behalf of the widget via App Service messages.

## Projects

| Project | Framework | Purpose |
|---------|-----------|---------|
| `LaunchDeck.Widget` | UWP (`Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14) | Game Bar widget UI |
| `LaunchDeck.Companion` | .NET Framework 4.8 (WinExe) | Full-trust helper process |
| `LaunchDeck.Shared` | .NET Standard 2.0 | Config models and tile layout, shared by both |
| `LaunchDeck.Package` | WAPPROJ | MSIX packaging, manifest, assets |
| `LaunchDeck.Tests` | .NET Framework 4.8 (xunit) | Unit tests for companion/shared |

## IPC Protocol

All communication uses `ValueSet` messages over `AppServiceConnection`. Every request has an `action` field, every response has a `status` field.

### Actions

| Action | Direction | Purpose | Key Fields |
|--------|-----------|---------|------------|
| `launch` | Widget -> Companion | Launch an app | `type`, `path`, `args` |
| `load-config` | Widget -> Companion | Read config.json | `configPath` (optional) |
| `extract-icon` | Widget -> Companion | Get icon from EXE | `path` |
| `fetch-favicon` | Widget -> Companion | Get favicon for URL | `url` |
| `load-custom-icon` | Widget -> Companion | Load a user-specified icon file | `path` |
| `extract-store-icon` | Widget -> Companion | Get icon for a Store/UWP app | `aumid` |
| `open-editor` | Widget -> Companion | Open WPF config editor | `configPath` |
| `log` | Widget -> Companion | Write a log message to `companion.log` | `message` |
| `config-updated` | Companion -> Widget | Notify widget that config was saved in editor | (none) |

### Response Statuses

- `ok` / `success` -- action completed
- `error` -- failed, `error` field has message
- `filenotfound` -- config file missing (load-config)
- `parseerror` -- config JSON could not be deserialized (load-config)

## Key Constraints

### UWP Sandbox
- Widget cannot access real filesystem -- all file I/O goes through companion
- `Environment.SpecialFolder.LocalApplicationData` returns virtualized path in UWP (`Packages\<id>\LocalState`). `GetDefaultConfigPath()` detects and strips this.
- Widget is only activated via `ms-gamebarwidget://` protocol. Direct launch (`OnLaunched`) calls `Exit()`.

### Companion Lifecycle
- Launched by widget via `FullTrustProcessLauncher` on load
- Named mutex (`Local\LaunchDeckCompanion`) prevents duplicate instances. A second companion asks the first to reconnect and then exits, or replaces it if it does not answer; see [IPC](IPC.md#connection-lifecycle)
- Logs diagnostics to `%LOCALAPPDATA%\LaunchDeck\companion.log` via `Log.cs`
- Exits when the App Service connection closes or the widget process ends, but not before an open editor is closed
- Runs the editor in a second process of the same executable (`--editor <config path>`), which ends when the editor is closed. WPF does not return its memory, so an editor inside the companion would keep it for as long as the widget runs. `EditorProcess` starts it and `EditorManager` is the code inside it. Named events, one set per config path, bring an open editor to the front and report a save. A named mutex allows one editor per config, also after the companion was restarted
- `ShutdownListener` has a hidden window through which Windows asks the companion to close, for example to update or remove the package. The editor's process has its own, which refuses while there are unsaved changes. Windows then waits 30 seconds, in which the user can save, before it ends the process
- On the widget side, the `ServiceClosed` handler sets `CompanionConnection = null` and calls `TryRelaunchCompanion()` with exponential backoff (1s, 2s, 4s) to re-establish the connection
- `OutputType=WinExe` -- no console window

### Game Bar Integration
- Widget registered as `microsoft.gameBarUIExtension` in `LaunchDeck.Package/Package.appxmanifest` (not the UWP project's own manifest)
- Hardcoded dark theme (`#202020` background, `RequestedTheme="Dark"`) -- subscribes to Game Bar `RequestedOpacityChanged`, `VisibleChanged`, `GameBarDisplayModeChanged` and `WindowStateChanged` events (opacity adjusts background alpha; showing the widget reloads the config, hiding it closes any open tooltip; the last two restore a widget that a launch minimized) but not theme events
- The companion launches items and, with `focusLaunchedApps` on (the default), brings the launched app to the front when possible. It waits briefly first, so Game Bar can close its overlay. With the setting off, URL items and EXE items without arguments go through `XboxGameBarWidget.LaunchUriAsync` instead, so Game Bar closes itself; the companion is the fallback. Launches carry a correlation ID in the log. Successful companion launches minimize the widget when it is not pinned, and it restores itself the next time Game Bar opens. See [Launch and Dismiss](UI.md#launch-and-dismiss).
- User-facing package, widget, and editor strings are resource-backed. The package and UWP widget use `Strings\<language>\Resources.resw`; the WPF companion editor uses `Resources\Strings*.resx`.
- Deploy via `deploy.ps1` (`Add-AppxPackage -Register`) or VS (F5)

## Config

Location: `%LOCALAPPDATA%\LaunchDeck\config.json`

Three item types: `exe` (local executables), `url` (web URLs), `store` (UWP/Store apps via `shell:AppsFolder\{AUMID}`). See `config.sample.json` for format.

`ConfigLoader.ParseJson` in `LaunchDeck.Shared` is the normalization boundary. Every config read, in the companion or the widget, passes through it and comes out as a normalized, validated version 2 config, so code past it never handles version 1, missing IDs or a missing page. `ConfigLoader.Save` applies the same rules before atomically replacing the file.

## Tile Layout

`GridLayout` and `LayoutEditor` in `LaunchDeck.Shared` decide where tiles go. They use no UI framework types, so the widget (UWP) and the editor (WPF) can render the same result. Both render from `GridLayout`, and the editor moves items with `LayoutEditor`.

**Columns.** `GridLayout.Measure` uses as many columns as fit in `viewport width - 2 * padding`, from two up to `maxColumns`. The full column count is centered, so tiles do not shift as items are added. A window too narrow for two columns still gets two, and `ContentWidth` then exceeds the window. Settings outside `ConfigLimits` are rejected with the same errors as config validation. With the default settings:

| Window width | Columns | First column starts at |
|--------------|---------|------------------------|
| 300 | 3 | 22 |
| 400 | 4 | 28 |
| 600 | 4 (6 if `maxColumns` allows) | 128 (40) |

**Placement.** `GridLayout.Arrange` is first-fit: in item order, each tile takes the first free space that holds it, scanning left to right and then down. A small tile can therefore fill a hole before a larger tile that precedes it in the list. Rows grow downward and coordinates are never stored. A tile wider than the visible columns is narrowed on screen and keeps its stored span.

**Editing.** `PageLayout.GetInsertionIndex` turns a drop point into a list index. `LayoutEditor.PlanMove` and `PlanResize` check an edit and return a `LayoutChange` with the before and after state, or a `LayoutEditError`, without touching the config. `LayoutEditor.Apply` performs the change, and applying `change.Reverse()` undoes it. Reflowing is calling `Arrange` again. Because a small tile can fill an earlier hole, a dropped tile may land before the drop point.

**Widget state.** `WidgetState` combines the loaded config, the current page, the widget width and the focused tile into what the widget shows, and `TileMetrics` sizes the icon and label inside a tile. `FocusNavigator` decides where arrow keys and a controller move focus. `WidgetDiagnostics` describes the result for the log. All four are free of UI types. See [UI](UI.md#state-and-rendering).

**Time budget.** Arranging 1,000 tiles must take less than 16 ms, one 60 Hz frame. The tests enforce this.

## See Also

- [IPC Protocol](IPC.md) -- full message format and action reference for widget-companion communication
- [Configuration](CONFIG.md) -- config file schema, item types, icon resolution, and load/save details
- [UI](UI.md) -- widget XAML layout, theming, tile interactions, and Game Bar activation
- [Deployment](DEPLOYMENT.md) -- build pipeline, MSIX packaging, manifest structure, and troubleshooting
- [Testing](TESTING.md) -- test coverage, test patterns, and manual testing procedure
