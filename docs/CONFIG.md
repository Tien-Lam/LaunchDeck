# LaunchDeck Configuration Reference

## Config File Location

The config file lives at:

```
%LOCALAPPDATA%\LaunchDeck\config.json
```

Typical resolved path:

```
C:\Users\<username>\AppData\Local\LaunchDeck\config.json
```

### Private Copy for the Installed App

LaunchDeck is an MSIX package. On Windows 10 1903 and later, Windows [redirects files that a packaged app creates under AppData](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-behind-the-scenes) to a private folder:

```
%LOCALAPPDATA%\Packages\<PackageFamilyName>\LocalCache\Local\LaunchDeck\
```

A config saved by the editor, and its backups, can therefore be in that folder instead of the one above. LaunchDeck sees both as one folder, and Windows opens the private copy first when both exist. When editing, backing up or restoring by hand, look in the private folder first. Uninstalling LaunchDeck deletes it, so copy your config elsewhere before you uninstall.

Which `config.json` is used depends on what is there first:

- If neither folder has one, as on a new installation, the editor saves it in the private folder.
- If you create `config.json` in the normal folder and there is no private copy, LaunchDeck reads it. The editor saves over it there, unless the private folder already exists, for example because LaunchDeck has written its log there. Then the new config and its backup go to the private folder.
- If both folders have one, the private one is used and the other is ignored.

### UWP Virtualized Path Problem

UWP apps (including Game Bar widgets) do not see the real `%LOCALAPPDATA%`. The system virtualizes it to:

```
C:\Users\<username>\AppData\Local\Packages\<PackageFamilyName>\LocalState
```

If the widget called `Environment.GetFolderPath(SpecialFolder.LocalApplicationData)` directly, it would get the virtualized path, and the companion process would resolve a different location. Both would think they are using "local app data" but would point to different directories.

`ConfigLoader.GetDefaultConfigPath()` fixes this by detecting the `\Packages\` segment in the path and stripping everything from that point onward, so both the widget and companion resolve to the same real `%LOCALAPPDATA%\LaunchDeck\config.json`.

Relevant code in `LaunchDeck.Shared/ConfigLoader.cs`:

```csharp
var packagesIdx = localAppData.IndexOf(@"\Packages\", StringComparison.OrdinalIgnoreCase);
if (packagesIdx >= 0)
    localAppData = localAppData.Substring(0, packagesIdx);

return Path.Combine(localAppData, "LaunchDeck", "config.json");
```

If the directory does not exist when saving, `ConfigLoader.Save` creates it automatically.

---

## JSON Schema

This is schema version 2. LaunchDeck still reads version 1 files; see [Upgrading from version 1](#upgrading-from-version-1).

```json
{
  "schemaVersion": 2,
  "focusLaunchedApps": true,
  "defaultPageId": "home",
  "layout": { "maxColumns": 4, "cellSize": 80, "gap": 8, "padding": 8, "showLabels": true },
  "pages": [
    {
      "id": "home",
      "name": "Home",
      "items": [
        {
          "id": "notepad",
          "name": "Notepad",
          "type": "exe",
          "path": "C:\\Windows\\notepad.exe",
          "args": null,
          "icon": null,
          "columnSpan": 1,
          "rowSpan": 1
        }
      ]
    }
  ]
}
```

The editor can change everything here except `layout.padding`, IDs and an existing item's `type`.

Property names match in any casing. Every field is optional except a page's `name`: a missing or `null` field takes its default. A field of the wrong type is an error that names the field, for example `pages[0].items[1].rowSpan must be a whole number.`

### Top-Level Object

| Field               | Type    | Default | Description |
|---------------------|---------|---------|-------------|
| `schemaVersion`     | integer | `1`     | Format version. Saving always writes `2`. Versions above 2 are rejected. |
| `focusLaunchedApps` | boolean | `true`  | When enabled, the companion launches every item and brings the app to the front when it can identify its window. Set to `false` to leave foreground ownership to Windows, Game Bar, and the launched app. |
| `defaultPageId`     | string  | first page | ID of the page shown first. |
| `layout`            | object  | see below | Grid settings shared by every page. |
| `pages`             | array   | one empty Home page | Pages in display order. |
| `items`             | array   | --      | Version 1 only. An error if `pages` is also present and neither is empty. |

### LayoutConfig

Sizes are device-independent pixels. The ranges are the constants in `ConfigLimits`. At the largest sizes, two columns still fit the widget's 300px minimum width.

| Field        | Type    | Default | Range  | Description |
|--------------|---------|---------|--------|-------------|
| `maxColumns` | integer | `4`     | 2-8    | Most columns to use. |
| `cellSize`   | integer | `80`    | 48-120 | Width and height of a 1x1 tile, excluding the gap. |
| `gap`        | integer | `8`     | 0-24   | Space between adjacent tiles. |
| `padding`    | integer | `8`     | 0-16   | Space between the grid and the window edge. |
| `showLabels` | boolean | `true`  | --     | Whether tiles show their names. |

### LaunchPageConfig

| Field   | Type   | Default   | Description |
|---------|--------|-----------|-------------|
| `id`    | string | generated | Stable ID, unique among pages. |
| `name`  | string | required  | Display name. Must not be blank. Two pages may share a name. |
| `items` | array  | `[]`      | `LaunchItemConfig` objects in placement order. |

### LaunchItemConfig

| Field        | Type    | Default   | Description |
|--------------|---------|-----------|-------------|
| `id`         | string  | generated | Stable ID, unique across all pages. |
| `name`       | string  | `""`      | Display name shown on the widget tile. |
| `type`       | string  | `"Exe"`   | One of `"Exe"`, `"Url"`, `"Store"`, in any casing. Saved as PascalCase. |
| `path`       | string  | `""`      | Target to launch. Meaning depends on `type` (see below). |
| `args`       | string? | `null`    | Command-line arguments. Only meaningful for `type: "exe"`. |
| `icon`       | string? | `null`    | Absolute path to a custom icon image file. When set, bypasses all automatic icon resolution. |
| `columnSpan` | integer | `1`       | Columns covered, from 1 to `layout.maxColumns`. When a narrow window shows fewer columns, the tile is narrowed to fit and the stored span is kept. |
| `rowSpan`    | integer | `1`       | Rows covered, from 1 to 4. |

The tile presets are 1x1, 2x1 (`columnSpan` 2) and 2x2.

### Normalization and Validation

`ConfigLoader.ParseJson` is the single reader for the widget and the companion. It runs `ConfigNormalizer`, then `ConfigValidator`. `ConfigLoader.Save` runs both again before writing.

Normalization repairs only what has one sensible answer, and always gives the same result for the same file:

- No pages: one page with ID `home` and name `Home` is added.
- Missing or blank IDs: pages get `page-1`, `page-2` and so on, and items get `item-1`, `item-2` and so on, skipping IDs already in use. Items added in the editor get a random ID instead, so the ID of a removed item is never reused.
- Missing or unknown `defaultPageId`: the first page is used.

Validation rejects duplicate IDs, blank page names, and spans or layout settings out of range. Each message names the page, the item and the rule. After copying an item by hand, delete the copy's `id` to have a new one generated.

### Upgrading from Version 1

A version 1 file has a top-level `items` array and no pages. It is read as one Home page, keeping item order and every field. Reading never changes the file. It is rewritten as version 2 only when you save from the editor, and the version 1 file is then kept as `config.json.bak` until the next save.

### Going Back to Version 1.1.6 or Earlier

LaunchDeck 1.1.6 and earlier cannot read pages and would show a version 2 file as empty. Windows also does not install an older version over a newer one, and uninstalling LaunchDeck deletes its config. To go back:

1. Copy your version 1 file to a folder outside LaunchDeck's. Look in both the [private folder](#private-copy-for-the-installed-app) and `%LOCALAPPDATA%\LaunchDeck`. A version 1 file has a top-level `items` list and no `pages`. It is `config.json` if you have not saved in the new editor yet, and `config.json.bak` if you have saved once. After more saves, it is left only if you made a copy earlier, or if the editor saves to the private folder and your old `config.json` is still in the normal one.
2. Uninstall LaunchDeck.
3. Put the file back as `%LOCALAPPDATA%\LaunchDeck\config.json`. Create the folder if it is missing. Do this before the next step, because the widget can start by itself as soon as LaunchDeck is installed.
4. Install the older version.

### Saving, Backup and Recovery

A save writes `config.json.tmp` in the same directory, flushes it, reads it back, keeps the previous file, and then renames the new file over `config.json` in one step. If any step fails, `config.json` is unchanged, the editor shows the reason and stays open with the changes, and `config-updated` is not sent.

| File | Contents |
|------|----------|
| `config.json.bak` | The previous valid config. Replaced on each save. A save that fails at the last step also replaces it, with a copy of the current config. |
| `config.json.invalid` | An existing `config.json` that could not be read when the editor saved over it. The last good `.bak` is left alone. |

To recover, close the editor, copy `config.json.bak` over `config.json` in the folder where you find it, and reopen the widget. For the installed app that is usually the [private folder](#private-copy-for-the-installed-app).

---

## Item Types

### `exe` -- Launch a Win32 Executable

The `path` field is the absolute filesystem path to an `.exe` file. The optional `args` field provides command-line arguments.

Some programs, such as `calc.exe`, only start another app and then close. With `focusLaunchedApps` on, LaunchDeck cannot bring that app to the front if its process has a different name, so it opens behind Game Bar. If it is a Store app, add it as a `store` item instead.

```json
{
  "name": "Notepad",
  "type": "exe",
  "path": "C:\\Windows\\notepad.exe",
  "args": null,
  "icon": null
}
```

With arguments:

```json
{
  "name": "Dev Server",
  "type": "exe",
  "path": "C:\\Program Files\\nodejs\\node.exe",
  "args": "server.js --port 3000",
  "icon": null
}
```

### `url` -- Open a URL in the Default Browser

The `path` field is a full URL (including scheme). Launched via the system's default browser.

```json
{
  "name": "YouTube",
  "type": "url",
  "path": "https://youtube.com",
  "args": null,
  "icon": null
}
```

### `store` -- Launch a Microsoft Store / UWP App

The `path` field is a `shell:AppsFolder\` URI containing the app's AUMID (Application User Model ID). In the editor, add a Store App item and click Browse to open the Store App Picker, which fills in the AUMID and name.

```json
{
  "name": "Spotify",
  "type": "store",
  "path": "shell:AppsFolder\\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify",
  "args": null,
  "icon": null
}
```

```json
{
  "name": "Xbox",
  "type": "store",
  "path": "shell:AppsFolder\\Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App",
  "args": null,
  "icon": null
}
```

---

## Icon Resolution

Icons are resolved per-item when the widget loads. The resolution follows a chain of fallbacks, evaluated top to bottom. The first successful result wins.

### Resolution Chain

1. **Custom icon** (all types) -- If the item's `icon` field is non-null, the widget sends a `load-custom-icon` IPC request to the companion, which reads the file, converts it to PNG and scales it down to 256 pixels if needed (via `IconExtractor.LoadCustomIcon`), and returns the image data as base64 bytes.

2. **Extracted from EXE** (type `exe` only) -- The widget sends an `extract-icon` IPC request. The companion calls `Icon.ExtractAssociatedIcon(exePath)` to pull the embedded icon from the executable, converts it to PNG, saves it to the icon cache, reads the cached file, and returns the data as base64 bytes.

3. **Fetched favicon** (type `url` only) -- The widget sends a `fetch-favicon` IPC request. The companion fetches a favicon via the Google favicon service: `https://www.google.com/s2/favicons?domain={host}&sz=64`. The result is saved to the icon cache as a PNG, read back, and returned as base64 bytes. Sites without a public host name, such as `http://nas.local` or an IP address, are not looked up.

4. **Extracted from Store app** (type `store` only) -- The widget sends an `extract-store-icon` IPC request with the AUMID. The companion calls `IconExtractor.ExtractStoreAppIcon`, which locates the app's installed package, reads its `AppxManifest.xml` to find the logo path, and returns the icon data as base64 bytes.

5. **Default asset** -- If all of the above fail, the widget falls back to a bundled asset:
   - `ms-appx:///Assets/DefaultGlobe.png` for `url` items
   - `ms-appx:///Assets/DefaultApp.png` for `exe` and `store` items

### Icon Cache

Cached icons are stored at:

```
%LOCALAPPDATA%\LaunchDeck\icons\
```

Note: Unlike the config path, the icon cache directory is resolved by the companion process (a desktop .NET Framework app, not UWP), so `Environment.GetFolderPath` returns the real `%LOCALAPPDATA%` without virtualization issues.

Each cached icon is named using a truncated SHA-256 hash of the input (the EXE path or URL):

```
<first 16 hex chars of SHA256>.png
```

For example, `C:\Windows\notepad.exe` produces a cache file like `a1b2c3d4e5f67890.png`.

**Cache invalidation:**

- **EXE icons**: The cache is invalidated when the EXE's last-write timestamp is newer than the cached PNG's last-write timestamp. This means updating or reinstalling an application causes re-extraction on next load.
- **Favicons**: Cached favicons expire after 7 days. On the next load after expiry, the favicon is re-fetched from Google's favicon service. If the re-fetch fails, the stale cache is not used — the item falls back to the default globe icon, unless the open widget still has the icon from before.

The cache directory is created automatically on first use by `IconExtractor.GetIconCacheDir()`.

---

## How Config Is Loaded

The widget (UWP) cannot read arbitrary filesystem paths due to the UWP sandbox. All config access goes through the companion process (Win32, .NET Framework 4.8) via Windows App Service IPC.

### Load Sequence

1. **Widget starts** -- `LaunchDeckWidget.OnLoaded` fires and calls `Start()`, which calls `EnsureCompanionAsync()`. That launches the companion via `FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync()` and then polls for the App Service connection with 3 retry attempts (100ms polling x 100 iterations per attempt).

2. **Widget requests config** -- `CompanionClient.LoadConfigAsync()` sends a `ValueSet` message:
   ```
   { "action": "load-config" }
   ```
   An optional `"configPath"` key can override the default path.

3. **Companion reads file** -- `HandleLoadConfig` in the companion resolves the config path (using `GetDefaultConfigPath()` if not overridden), calls `ConfigLoader.Load(path)`, and returns a `ValueSet` response:
   ```
   { "status": "success|filenotfound|parseerror|loaderror", "configPath": "...", "json": "...", "error": "..." }
   ```
   - On success: `status` = `"success"`, `json` = serialized config JSON.
   - On file not found: `status` = `"filenotfound"`, no `json` key.
   - On malformed JSON or a broken rule: `status` = `"parseerror"`, `error` = the message.
   - On a file that can't be opened, for example because another program is using it: `status` = `"loaderror"`, `error` = the reason.
   - The returned JSON is always a normalized version 2 config, even when the file is version 1.

4. **Widget processes response** -- `CompanionClient` parses the JSON with `ConfigLoader.ParseJson` into a `LaunchDeckConfig` and returns a tuple of `(ConfigLoadStatus, LaunchDeckConfig?, string?, string?)`.

5. **Widget populates grid** -- `WidgetState` picks the page to show, the default one at first, and calculates the tile positions. `Render` creates a tile and a `LaunchItem` view model for each item, then `LoadIconsAsync` resolves the icons.

6. **Icon resolution** -- For each item, the widget sends IPC requests (`load-custom-icon`, `extract-icon`, `fetch-favicon`, or `extract-store-icon` depending on item type and config) to the companion, which performs the actual I/O and returns base64-encoded icon data. The widget decodes the data into a `BitmapImage`. See the Resolution Chain above for the full fallback order.

### Reload Triggers

The widget reloads the config automatically in response to:

- **`CompanionConnected` event** -- fires when the companion (re)connects via App Service, ensuring the grid is populated after startup or reconnection.
- **`VisibleChanged` event** -- fires when the widget is shown/hidden in Game Bar, so the grid reflects any changes made while the widget was hidden.
- **`config-updated` push** -- the companion sends this after the editor saves, triggering an immediate reload.

### Error States in the Widget

| Condition | Widget behavior |
|-----------|----------------|
| Config file not found | Shows empty state: "No apps configured — Click the gear button to add apps" |
| Malformed JSON or broken config rule | Shows empty state: "Invalid config file" with the error message |
| The only page has no items | Shows empty state: "No apps configured — Click the gear button to add apps" |
| The current page has no items, but there are other pages | Shows empty state: "No apps on this page — Click the gear button to add apps", and keeps the page tabs |
| Config file can't be opened | Shows empty state: "Load error" with the reason |
| Companion not connected | Shows empty state: "Load error — LaunchDeck's helper isn't running. Press the gear button to try again." |
| App Service communication failure | Shows empty state: "Load error — LaunchDeck's helper didn't respond. Press the gear button to try again." |

---

## How Items Are Added (Config Editor)

Users add or edit items by opening the WPF config editor from the widget. Clicking the gear button triggers an IPC request that opens the editor. It runs in a second companion process, which ends when it is closed.

### Flow

1. **User clicks gear button** -- `OnEditClick` in the widget calls `CompanionClient.OpenEditorAsync()`.

2. **Widget sends IPC request**:
   ```
   { "action": "open-editor", "configPath": "<resolved path>" }
   ```

3. **Companion opens WPF editor** -- The companion starts its own executable again with `--editor`. That process shows `EditorWindow`, loading the current config. If the editor is already open, the existing window is focused instead.

4. **User adds/edits items** -- The editor provides a UI for adding, removing, and editing launch items (EXE, URL, Store). A new item is added to the current page and selected, and the panel shows its name, path and optional fields. For Store items, the Browse button opens the Store App Picker, which lists installed UWP/Store apps and fills in the AUMID and name.

5. **User clicks "Save"** -- The editor calls `ConfigLoader.Save(configPath, config)` to validate the config and replace the file atomically. See [Saving, Backup and Recovery](#saving-backup-and-recovery).

6. **Companion notifies widget** -- After a successful save, the companion sends an unsolicited push message to the widget:
   ```
   { "action": "config-updated" }
   ```

7. **Widget reloads** -- The widget's `ConfigUpdated` event handler calls `LoadConfigAsync()`, which reloads the full config from disk (via the companion) and re-resolves all icons.

---

## ConfigLoadResult and ConfigLoadStatus

`ConfigLoadResult` is the return type of `ConfigLoader.Load(path)`, used internally by the companion.

### ConfigLoadResult Fields

| Field          | Type               | Description |
|----------------|--------------------|-------------|
| `Config`       | `LaunchDeckConfig?` | The deserialized config object. Null on failure. |
| `Status`       | `ConfigLoadStatus` | Enum indicating the outcome. |
| `ErrorMessage` | `string?`          | Populated on `ParseError`, where it names the malformed field or broken rule, and on `LoadError`. |

### ConfigLoadStatus Enum Values

| Value          | Meaning |
|----------------|---------|
| `Success`      | File was found, parsed, normalized and validated. `Config` is populated. |
| `FileNotFound` | `File.Exists(path)` returned false. `Config` is null. `ErrorMessage` is null. |
| `ParseError`   | File exists but is not valid JSON, has a field of the wrong type, or breaks a validation rule. `Config` is null. |
| `LoadError`    | The file exists but could not be opened, for example because another program is using it. Also set by the widget when it could not get the config from the companion. `Config` is null. |

---

## Full Example Config

This is [`config.sample.json`](../config.sample.json), which the tests check against the schema.

```json
{
  "schemaVersion": 2,
  "focusLaunchedApps": true,
  "defaultPageId": "home",
  "layout": {
    "maxColumns": 4,
    "cellSize": 80,
    "gap": 8,
    "padding": 8,
    "showLabels": true
  },
  "pages": [
    {
      "id": "home",
      "name": "Home",
      "items": [
        {
          "id": "notepad",
          "name": "Notepad",
          "type": "exe",
          "path": "C:\\Windows\\notepad.exe",
          "args": null,
          "icon": null,
          "columnSpan": 1,
          "rowSpan": 1
        },
        {
          "id": "calculator",
          "name": "Calculator",
          "type": "store",
          "path": "shell:AppsFolder\\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
          "args": null,
          "icon": null,
          "columnSpan": 1,
          "rowSpan": 1
        },
        {
          "id": "youtube",
          "name": "YouTube",
          "type": "url",
          "path": "https://youtube.com",
          "args": null,
          "icon": null,
          "columnSpan": 2,
          "rowSpan": 1
        },
        {
          "id": "github",
          "name": "GitHub",
          "type": "url",
          "path": "https://github.com",
          "args": null,
          "icon": null,
          "columnSpan": 1,
          "rowSpan": 1
        }
      ]
    },
    {
      "id": "play",
      "name": "Play",
      "items": [
        {
          "id": "xbox",
          "name": "Xbox",
          "type": "store",
          "path": "shell:AppsFolder\\Microsoft.GamingApp_8wekyb3d8bbwe!Microsoft.Xbox.App",
          "args": null,
          "icon": null,
          "columnSpan": 2,
          "rowSpan": 2
        },
        {
          "id": "spotify",
          "name": "Spotify",
          "type": "store",
          "path": "shell:AppsFolder\\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify",
          "args": null,
          "icon": null,
          "columnSpan": 1,
          "rowSpan": 1
        }
      ]
    }
  ]
}
```

---

## Key Source Files

| File | Role |
|------|------|
| `LaunchDeck.Shared/ConfigModels.cs` | `LaunchDeckConfig`, `LayoutConfig`, `LaunchPageConfig`, `LaunchItemConfig`, `LaunchItemType`, `ConfigLimits`, `ConfigLoadResult`, `ConfigLoadStatus` |
| `LaunchDeck.Shared/ConfigLoader.cs` | Reading, saving, backup and path resolution |
| `LaunchDeck.Shared/ConfigNormalizer.cs` | Version 1 upgrade, missing IDs and default page |
| `LaunchDeck.Shared/ConfigValidator.cs` | Config rules and error messages |
| `LaunchDeck.Shared/GridLayout.cs` | Turns items, spans and layout settings into tile positions; see [Architecture](ARCHITECTURE.md#tile-layout) |
| `LaunchDeck.Companion/Program.cs` | IPC dispatcher: `HandleLoadConfig`, `HandleOpenEditor` |
| `LaunchDeck.Companion/IconExtractor.cs` | EXE icon extraction, favicon fetching, store app icon extraction, custom icon loading, cache management |
| `LaunchDeck.Companion/StoreAppEnumerator.cs` | Store app enumeration, AUMID/package lookup, logo path resolution |
| `LaunchDeck.Companion/Editor/StoreAppPickerWindow.xaml.cs` | Store App Picker dialog for selecting installed UWP/Store apps |
| `LaunchDeck.Widget/Services/CompanionClient.cs` | Widget-side IPC client: `LoadConfigAsync`, `ExtractIconAsync`, `FetchFaviconAsync`, `LoadCustomIconAsync`, `ExtractStoreIconAsync`, `OpenEditorAsync` |
| `LaunchDeck.Widget/LaunchDeckWidget.xaml.cs` | Widget UI: `LoadConfigAsync`, `LoadIconsAsync`, `OnEditClick` |
| `config.sample.json` | Example version 2 config with all three item types and tile presets |

## See Also

- [Architecture](ARCHITECTURE.md) -- system overview and why config is loaded through the companion
- [IPC Protocol](IPC.md) -- `load-config` and `open-editor` message format for config operations over IPC
- [UI](UI.md) -- how config items drive the tile grid display and icon resolution
