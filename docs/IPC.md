# IPC Protocol Reference

Inter-process communication protocol between the LaunchDeck UWP widget and the .NET Framework 4.8 Win32 companion process.

## Transport

Communication uses **Windows App Service** (`Windows.ApplicationModel.AppService`). Messages are `ValueSet` dictionaries (string keys, object values). All values used in this protocol are strings.

- **Service name:** `com.launchdeck.service`
- **Registration:** Declared in `Package.appxmanifest` under `<uap:Extension Category="windows.appService">`
- **Direction:** Primarily request/response (widget sends requests, companion responds via `SendResponseAsync`). The companion can also send unsolicited push messages to the widget (e.g., `config-updated`).

The App Service runs in-process with the widget (background task), giving the companion a direct pipe into the widget's process. Both processes live in the same MSIX package.

## Connection Lifecycle

### Companion (client) -- Program.cs

1. On startup, the companion acquires a single-instance mutex (`Local\LaunchDeckCompanion`). If another companion holds it:
   - The new one asks it to reopen its connection. A companion of the same version agrees, and the new one exits.
   - A companion that is just exiting doesn't answer. The new one takes over as soon as the mutex is released.
   - Without an answer in 3 seconds, the new one asks it to exit, for example because it is from an older version.
   - If the mutex is still not free, the new one ends the other companion processes, except open editors. If that does not help either, it exits.
2. Creates an `AppServiceConnection` with:
   - `AppServiceName = "com.launchdeck.service"`
   - `PackageFamilyName = Package.Current.Id.FamilyName`
3. Registers `RequestReceived` handler for inbound messages.
4. Registers `ServiceClosed` handler for step 6.
5. Calls `OpenAsync()`. If the status is not `AppServiceConnectionStatus.Success`, exits once no editor is open.
6. Waits until `ServiceClosed` fires or the widget process ends, because Windows does not always report `ServiceClosed`. It then waits until no editor is open, and exits. It exits at once if another companion asks it to, or if Windows does. The editor is a separate process and stays open then if it has unsaved changes. If another companion asks it to reconnect, it goes back to step 2.

### Widget (server) -- App.xaml.cs

1. The system calls `OnBackgroundActivated` when the companion opens the connection.
2. The widget checks `args.TaskInstance.TriggerDetails` for `AppServiceTriggerDetails`.
3. Ignores a connection from another package. Any app can open the service, and it would otherwise receive what the user launches.
4. Stores the `AppServiceConnection` in the static `App.CompanionConnection` property, making it available to all widget code.
5. Registers a `ServiceClosed` handler on the connection that nulls `CompanionConnection`, unless a newer connection has replaced it, and calls `TryRelaunchCompanion()` — this is the actual reconnection trigger when the companion process exits or the pipe breaks.
6. Registers a `Canceled` handler on the background task that disposes the `AppServiceConnection` (to trigger `ServiceClosed` on the companion side), clears `CompanionConnection`, and completes the deferral.
7. On app suspension (`OnSuspending`), `CompanionConnection` is set to `null`.

### Connection Teardown

The connection ends when either:

- The companion process exits (widget receives task cancellation).
- The widget suspends or is closed. The companion receives `ServiceClosed`, or notices that the widget process has ended.
- The system reclaims the background task.

If the connection drops, the widget calls `TryRelaunchCompanion()` which retries with exponential backoff (1s, 2s, 4s delays between attempts). When the companion reconnects, the widget fires the `CompanionConnected` event, which triggers a config reload so the grid is refreshed automatically.

## Message Format

### Request (widget to companion)

Every request is a `ValueSet` with a required `action` key:

| Key      | Type   | Required | Description                    |
|----------|--------|----------|--------------------------------|
| `action` | string | yes      | Identifies the handler to invoke |

Additional keys depend on the action (see below).

### Response (companion to widget)

Every response includes a `status` key:

| Key      | Type   | Always present | Values                                       |
|----------|--------|----------------|----------------------------------------------|
| `status` | string | yes            | `"ok"`, `"error"`, or a `ConfigLoadStatus` name |
| `error`  | string | no             | Human-readable error message (present when `status` is `"error"`, `"parseerror"` or `"loaderror"`) |

### Error Handling

**Companion-side:** The `OnRequestReceived` handler wraps all dispatch logic in a try/catch. Any unhandled exception produces:

```
{ "status": "error", "error": "<exception message>" }
```

Unknown action values produce:

```
{ "status": "error", "error": "Unknown action: <value>" }
```

**Widget-side:** `CompanionClient` methods check two layers before returning results:

1. `App.CompanionConnection == null` -- companion not connected. Returns a typed failure (e.g., `false`, `null`, or a tuple with error info).
2. `response.Status != AppServiceResponseStatus.Success` -- transport-level failure. Returns a typed failure.
3. Response `status` field -- action-level success/failure.

No exceptions are thrown to callers. All methods return result tuples or nullable values.

## Actions

### `launch`

Launches an EXE or URL via `Process.Start` with `UseShellExecute = true`, or a Store app via `StoreAppActivator`. Unless `focusLaunchedApp` is `"true"`, which the widget sends by default, the companion does not call `SetForegroundWindow`, `ShowWindow`, or any other foreground-forcing API after launch; foreground ownership is left to Windows, Game Bar, and the launched application.

**Note:** With `focusLaunchedApps` on, which is the default, the widget uses this action for every item. With it off, URL items and EXE items without arguments go to `XboxGameBarWidget.LaunchUriAsync` first, and this action is used if that does not launch them. Store items and EXE items with arguments always use this action. See [Launch and Dismiss](UI.md#launch-and-dismiss).

**Request:**

| Key      | Type   | Required | Description                                           |
|----------|--------|----------|-------------------------------------------------------|
| `action` | string | yes      | `"launch"`                                            |
| `type`   | string | yes      | Launch type: `"exe"`, `"url"`, or `"store"`           |
| `path`   | string | yes      | Executable path, URL, or `shell:AppsFolder\<AUMID>` for a Store app    |
| `args`   | string | no       | Command-line arguments (only used for `"exe"` type)   |
| `focusLaunchedApp` | string | no | `"true"` to foreground the launched app when possible. Defaults to `"false"` if omitted from the raw IPC request; the widget sends `"true"` by default through config. |
| `launchId` | string | no | Correlation id for widget and companion launch/focus log lines. Generated by the companion if omitted. |
| `focusDelayMs` | string | no | Delay before foreground focus is attempted. Used to let Game Bar finish overlay dismissal before focus APIs run. |

An EXE starts in its own folder, as from File Explorer. A command that is not a full path, such as `calc.exe`, starts in the companion's.

**Response:**

| Key      | Type   | Condition        | Description           |
|----------|--------|------------------|-----------------------|
| `status` | string | always           | `"ok"` or `"error"`  |
| `launchId` | string | always | Correlation id used in logs |
| `error`  | string | on failure       | Exception message     |

**Example request:**

```
ValueSet {
    ["action"] = "launch",
    ["type"]   = "exe",
    ["path"]   = "C:\\Games\\game.exe",
    ["args"]   = "--fullscreen",
    ["focusLaunchedApp"] = "false",
    ["launchId"] = "7ca4616fec6b457a84b6a036ed760cb8",
    ["focusDelayMs"] = "350"
}
```

**Example success response:**

```
ValueSet { ["status"] = "ok", ["launchId"] = "7ca4616fec6b457a84b6a036ed760cb8" }
```

**Example error response:**

```
ValueSet { ["status"] = "error", ["launchId"] = "7ca4616fec6b457a84b6a036ed760cb8", ["error"] = "The system cannot find the file specified." }
```

**Widget client:** `CompanionClient.LaunchAsync(string type, string path, string? args, bool focusLaunchedApp, string? launchId, int focusDelayMs)` returns `(bool Success, string? Error)`. The widget shows the error below the tiles.

---

### `extract-icon`

Extracts the associated icon from an EXE file and returns it as base64-encoded PNG data. Uses SHA-256 hash of the input path for cache filenames. Returns a cached result if the cache file is newer than the EXE.

**Request:**

| Key      | Type   | Required | Description              |
|----------|--------|----------|--------------------------|
| `action` | string | yes      | `"extract-icon"`         |
| `path`   | string | yes      | Full path to the EXE file |

**Response:**

| Key        | Type   | Condition  | Description                                   |
|------------|--------|------------|-----------------------------------------------|
| `status`   | string | always     | `"ok"` or `"error"`                           |
| `iconData` | string | on success | Base64-encoded PNG image data                 |

**Example request:**

```
ValueSet {
    ["action"] = "extract-icon",
    ["path"]   = "C:\\Games\\game.exe"
}
```

**Example success response:**

```
ValueSet {
    ["status"]   = "ok",
    ["iconData"] = "iVBORw0KGgo..."
}
```

**Widget client:** `CompanionClient.ExtractIconAsync(string exePath)` returns `byte[]?` (PNG data on success, `null` on failure).

---

### `fetch-favicon`

Downloads a website's favicon via Google's favicon service (`https://www.google.com/s2/favicons?domain=<host>&sz=64`) and returns it as base64-encoded PNG data. Uses SHA-256 hash of the URL for cache filenames. Returns a cached result if the cache file exists and is less than 7 days old; older cache files are re-fetched. Gives up after 10 seconds. Only the host name is sent, and only for `http` and `https` addresses with a public host name: not for IP addresses, names without a dot, or private domains such as `.local` and `.internal`.

**Request:**

| Key      | Type   | Required | Description                    |
|----------|--------|----------|--------------------------------|
| `action` | string | yes      | `"fetch-favicon"`              |
| `url`    | string | yes      | The website URL to fetch favicon for |

**Response:**

| Key        | Type   | Condition  | Description                                |
|------------|--------|------------|--------------------------------------------|
| `status`   | string | always     | `"ok"` or `"error"`                        |
| `iconData` | string | on success | Base64-encoded PNG image data              |

**Example request:**

```
ValueSet {
    ["action"] = "fetch-favicon",
    ["url"]    = "https://store.steampowered.com"
}
```

**Example success response:**

```
ValueSet {
    ["status"]   = "ok",
    ["iconData"] = "iVBORw0KGgo..."
}
```

**Widget client:** `CompanionClient.FetchFaviconAsync(string url)` returns `byte[]?` (PNG data on success, `null` on failure).

---

### `load-custom-icon`

Loads a custom icon image file from disk and returns it as base64-encoded PNG data. Supports PNG, JPG, BMP, and ICO formats. ICO files are converted to PNG. JPG and BMP are converted to PNG. Images larger than 256 pixels, except ICO files, are scaled down to that.

**Request:**

| Key      | Type   | Required | Description                              |
|----------|--------|----------|------------------------------------------|
| `action` | string | yes      | `"load-custom-icon"`                     |
| `path`   | string | yes      | Full path to the image file              |

**Response:**

| Key        | Type   | Condition  | Description                              |
|------------|--------|------------|------------------------------------------|
| `status`   | string | always     | `"ok"` or `"error"`                      |
| `iconData` | string | on success | Base64-encoded PNG image data            |

**Supported formats:** `.png`, `.jpg`, `.jpeg`, `.bmp`, `.ico`

**Widget client:** `CompanionClient.LoadCustomIconAsync(string iconPath)` returns `byte[]?` (PNG data on success, `null` on failure).

---

### `extract-store-icon`

Extracts the icon from an installed Store/UWP app package by parsing its `AppxManifest.xml` and reading the logo PNG. Handles scale qualifiers (`.targetsize-48`, `.scale-200`, etc.) to find the best available icon.

**Request:**

| Key      | Type   | Required | Description                                           |
|----------|--------|----------|-------------------------------------------------------|
| `action` | string | yes      | `"extract-store-icon"`                                |
| `aumid`  | string | yes      | Application User Model ID (e.g., `PackageFamily!AppId`) |

**Response:**

| Key        | Type   | Condition  | Description                              |
|------------|--------|------------|------------------------------------------|
| `status`   | string | always     | `"ok"` or `"error"`                      |
| `iconData` | string | on success | Base64-encoded PNG image data            |

The AUMID is extracted from the config path by stripping the `shell:AppsFolder\` prefix.

**Example request:**

```
ValueSet {
    ["action"] = "extract-store-icon",
    ["aumid"]  = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"
}
```

**Example success response:**

```
ValueSet {
    ["status"]   = "ok",
    ["iconData"] = "iVBORw0KGgo..."
}
```

**Widget client:** `CompanionClient.ExtractStoreIconAsync(string aumid)` returns `byte[]?` (PNG data on success, `null` on failure).

---

### `load-config`

Loads the LaunchDeck configuration from a JSON file on disk. The default path is `%LOCALAPPDATA%\LaunchDeck\config.json` (with UWP virtualization stripped).

**Request:**

| Key          | Type   | Required | Description                                                |
|--------------|--------|----------|------------------------------------------------------------|
| `action`     | string | yes      | `"load-config"`                                            |
| `configPath` | string | no       | Override path to config file. Defaults to standard location. |

**Response:**

| Key          | Type   | Condition                      | Description                                          |
|--------------|--------|--------------------------------|------------------------------------------------------|
| `status`     | string | always                         | `"success"`, `"filenotfound"`, `"parseerror"` or `"loaderror"` |
| `configPath` | string | always                         | The resolved config file path that was used          |
| `json`       | string | when status is `"success"`     | Normalized version 2 `LaunchDeckConfig` as compact JSON |
| `error`      | string | when status is `"parseerror"` or `"loaderror"` | Parse or validation error message, or why the file could not be opened |

The `status` values map to the `ConfigLoadStatus` enum (`Success`, `FileNotFound`, `ParseError`, `LoadError`), lowercased via `ToString().ToLowerInvariant()`.

**Example request (default path):**

```
ValueSet { ["action"] = "load-config" }
```

**Example request (custom path):**

```
ValueSet {
    ["action"]     = "load-config",
    ["configPath"] = "D:\\configs\\launchdeck.json"
}
```

**Example success response:**

```
ValueSet {
    ["status"]     = "success",
    ["configPath"] = "C:\\Users\\user\\AppData\\Local\\LaunchDeck\\config.json",
    ["json"]       = "{\"schemaVersion\":2,\"focusLaunchedApps\":true,\"defaultPageId\":\"home\",\"layout\":{\"maxColumns\":4,\"cellSize\":80,\"gap\":8,\"padding\":8,\"showLabels\":true},\"pages\":[{\"id\":\"home\",\"name\":\"Home\",\"items\":[{\"id\":\"item-1\",\"name\":\"Notepad\",\"type\":\"Exe\",\"path\":\"notepad.exe\",\"args\":null,\"icon\":null,\"columnSpan\":1,\"rowSpan\":1}]}]}"
}
```

**Example file-not-found response:**

```
ValueSet {
    ["status"]     = "filenotfound",
    ["configPath"] = "C:\\Users\\user\\AppData\\Local\\LaunchDeck\\config.json"
}
```

**Example parse-error response:**

```
ValueSet {
    ["status"]     = "parseerror",
    ["configPath"] = "C:\\Users\\user\\AppData\\Local\\LaunchDeck\\config.json",
    ["error"]      = "'i' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0."
}
```

**Widget client:** `CompanionClient.LoadConfigAsync()` returns a tuple `(ConfigLoadStatus Status, LaunchDeckConfig? Config, string? ConfigPath, string? Error)`.

**Config JSON schema:** see [Configuration](CONFIG.md#json-schema). A version 1 file is upgraded in memory, so the response always has `pages`.

---

### `open-editor`

Widget requests the companion to open the WPF config editor window. The companion starts it in a process of its own and answers as soon as that process has started.

**Request:**

| Key          | Type   | Required | Description                           |
|--------------|--------|----------|---------------------------------------|
| `action`     | string | yes      | `"open-editor"`                       |
| `configPath` | string | yes      | Path to the config file to edit       |

**Response:**

| Key      | Type   | Condition | Description          |
|----------|--------|-----------|----------------------|
| `status` | string | always    | `"ok"` or `"error"`  |

If the editor is already open, the companion focuses the existing window instead of opening a second one. In both cases it then brings the editor in front of the window in use, trying for up to 3 seconds after it has answered, and logs the result.

**Example request:**

```
ValueSet {
    ["action"]     = "open-editor",
    ["configPath"] = "C:\\Users\\user\\AppData\\Local\\LaunchDeck\\config.json"
}
```

**Example response:**

```
ValueSet { ["status"] = "ok" }
```

**Widget client:** `CompanionClient.OpenEditorAsync()` returns `bool` (`true` on success).

---

### `config-updated`

Companion notifies the widget that config has been saved from the editor. It is sent only after the file was replaced successfully.

**Direction:** Companion → Widget (unsolicited push message)

This is a bidirectional use of the `AppServiceConnection` — the companion initiates the message, not the widget.

**Message:**

| Key      | Type   | Description                          |
|----------|--------|--------------------------------------|
| `action` | string | `"config-updated"`                   |

**Example message:**

```
ValueSet { ["action"] = "config-updated" }
```

The widget handles this by calling `LoadConfigAsync()` to refresh the grid with the updated configuration.

---

### `log`

Widget sends a log message to the companion, which writes it to `%LOCALAPPDATA%\LaunchDeck\companion.log`.

**Request:**

| Key       | Type   | Required | Description                |
|-----------|--------|----------|----------------------------|
| `action`  | string | yes      | `"log"`                    |
| `message` | string | yes      | The log message to write   |

**Response:**

| Key      | Type   | Condition | Description          |
|----------|--------|-----------|----------------------|
| `status` | string | always    | `"ok"` or `"error"`  |

**Example request:**

```
ValueSet {
    ["action"]  = "log",
    ["message"] = "Config loaded with 5 items"
}
```

**Example response:**

```
ValueSet { ["status"] = "ok" }
```

---

## Key Flows

### Startup and Connection

```
Widget Process                          Companion Process
     |                                        |
     |  (Game Bar activates widget)           |
     |  OnActivated (protocol activation)     |
     |  Creates Frame, navigates to widget    |
     |                                        |
     |                         (MSIX launches companion as full-trust process)
     |                                        |
     |                                  Acquires mutex
     |                                  Creates AppServiceConnection
     |                                  Calls OpenAsync()
     |                                        |
     |  OnBackgroundActivated                 |
     |  Stores AppServiceConnection    <------+
     |  Sets App.CompanionConnection          |
     |                                  Waits for close, exit or reconnect
     |                                        |
     |  (widget UI ready, connection live)    |
```

### Launch Flow

```
Widget UI                CompanionClient              Companion
   |                           |                          |
   | User clicks tile          |                          |
   |  LaunchAsync(type, path)  |                          |
   |-------------------------->|                          |
   |                           | SendMessageAsync         |
   |                           |  { action: "launch",     |
   |                           |    type, path, args }    |
   |                           |------------------------->|
   |                           |                          | LaunchHandler.Launch()
   |                           |                          | Process.Start()
   |                           |                          |
   |                           |    { status: "ok" }      |
   |                           |<-------------------------|
   |           true            |                          |
   |<--------------------------|                          |
```

### Config Load Flow

```
Widget UI                CompanionClient              Companion
   |                           |                          |
   | Page loaded               |                          |
   |  LoadConfigAsync()        |                          |
   |-------------------------->|                          |
   |                           | SendMessageAsync         |
   |                           |  { action: "load-config" }
   |                           |------------------------->|
   |                           |                          | ConfigLoader.Load()
   |                           |                          | Read & parse JSON
   |                           |                          |
   |                           | { status: "success",     |
   |                           |   configPath: "...",     |
   |                           |   json: "{...}" }        |
   |                           |<-------------------------|
   |                           | Deserialize JSON         |
   | (Status, Config,         |                          |
   |  ConfigPath, Error)       |                          |
   |<--------------------------|                          |
```

### Open Editor Flow

```
Widget UI                CompanionClient              Companion
   |                           |                          |
   | User clicks gear button   |                          |
   |  OpenEditorAsync()        |                          |
   |-------------------------->|                          |
   |                           | SendMessageAsync         |
   |                           |  { action: "open-editor",|
   |                           |    configPath: "..." }   |
   |                           |------------------------->|
   |                           |                          | Opens WPF EditorWindow
   |                           |                          | (or focuses existing window)
   |                           |  { status: "ok" }        |
   |                           |<-------------------------|
   |           true            |                          |
   |<--------------------------|                          |
   |                           |                          |
   |                           |       (user edits config in editor)
   |                           |                          |
   |                           |       User clicks "Save"
   |                           |                          | ConfigLoader.Save(path, config)
   |                           |                          |
   |   { action: "config-updated" }                       |
   |<-----------------------------------------------------|
   |                           |                          |
   | LoadConfigAsync()         |                          |
   | (refresh grid)            |                          |
```

## File Paths

| Path                                           | Purpose                        |
|------------------------------------------------|--------------------------------|
| `%LOCALAPPDATA%\LaunchDeck\config.json`         | Default configuration file     |
| `%LOCALAPPDATA%\LaunchDeck\icons\`              | Cached icon PNGs               |
| `%LOCALAPPDATA%\LaunchDeck\icons\<hash>.png`    | Individual cached icon (SHA-256 hash of source path/URL, first 16 hex chars) |
| `%LOCALAPPDATA%\LaunchDeck\companion.log`       | Companion process diagnostic log                |

## Source Files

| File                                              | Role                                |
|---------------------------------------------------|-------------------------------------|
| `LaunchDeck.Widget/App.xaml.cs`                    | Connection setup (server/receiver)  |
| `LaunchDeck.Widget/LaunchDeckWidget.xaml.cs`       | Main widget page, orchestrates IPC calls |
| `LaunchDeck.Widget/Services/CompanionClient.cs`    | Widget-side request helpers         |
| `LaunchDeck.Companion/Program.cs`                  | Connection setup + action dispatch  |
| `LaunchDeck.Companion/LaunchHandler.cs`            | Process launch logic                |
| `LaunchDeck.Companion/IconExtractor.cs`            | Icon extraction and favicon fetch   |
| `LaunchDeck.Companion/Log.cs`                      | File logger for companion diagnostics |
| `LaunchDeck.Companion/StoreAppEnumerator.cs`       | Enumerates installed Store/UWP packages for icon extraction |
| `LaunchDeck.Companion/Editor/EditorManager.cs`     | The editor's process: window lifecycle and activation |
| `LaunchDeck.Companion/Editor/EditorProcess.cs`     | Starts the editor's process and passes on its saves |
| `LaunchDeck.Shared/ConfigLoader.cs`                | Config reader and saver             |
| `LaunchDeck.Package/Package.appxmanifest`          | App Service declaration             |

## See Also

- [Architecture](ARCHITECTURE.md) -- system overview and project structure
- [Configuration](CONFIG.md) -- config file schema loaded by the `load-config` action
- [Deployment](DEPLOYMENT.md) -- App Service manifest setup and MSIX packaging
