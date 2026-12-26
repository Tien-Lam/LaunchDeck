# Testing Guide

## Overview

LaunchDeck uses **xUnit 2.9** on **.NET Framework 4.8** (`net48`) for automated testing. Tests live in the `LaunchDeck.Tests` project, which references both `LaunchDeck.Shared` and `LaunchDeck.Companion`.

## Running Tests

```bash
dotnet test LaunchDeck.Tests/
```

To run with verbose output:

```bash
dotnet test LaunchDeck.Tests/ --logger "console;verbosity=detailed"
```

To run a specific test class:

```bash
dotnet test LaunchDeck.Tests/ --filter "FullyQualifiedName~LaunchHandlerTests"
```

Pull-request CI runs the policy tests, warning-as-error builds for Shared,
Companion, and Tests, then xUnit with a TRX logger. The `build-and-test` job
summary reports every command outcome and test totals. Its
`launchdeck-ci-evidence-<run-attempt>` artifact retains the summary,
per-command logs, and TRX results for 14 days on both successful and failed
jobs.

Platform note: the csproj supports `x64`, `x86`, and `ARM64`, but the test project
references the WPF Companion and runs on .NET Framework 4.8.
Execute the tests on Windows. macOS can cross-compile the test assembly with
`EnableWindowsTargeting=true`, but cannot run its test host.

From macOS or Linux, the manual **Build MSIX** workflow runs the tests on a
Windows runner before packaging:

```bash
gh workflow run build-msix.yml --ref main \
  -f platform=x64 \
  -f configuration=Debug
```

The workflow uploads an artifact only after the tests and full Windows build
succeed.

## Launch Focus Diagnostics

The companion has a diagnostic mode for reproducing launch/focus timing issues without opening Game Bar:

```powershell
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File .\tools\Diagnose-LaunchFocus.ps1 `
  -Type exe `
  -Path "C:\Program Files\Google\Chrome\Application\chrome.exe" `
  -Focus `
  -FocusDelayMs 350 `
  -TimeoutMs 2500 `
  -PostFocusObserveMs 900
```

Reports are written to `%LOCALAPPDATA%\LaunchDeck\Diagnostics\launch-focus-*.json` and include the launched process, focus attempts, foreground process/window before and after focus, and whether the target retained focus after observation.

To reproduce the Game Bar overlay race, use the focus-steal simulation. This intentionally failing command models the old timing, where the focus API can report success before another foreground window takes focus back:

```powershell
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File .\tools\Diagnose-LaunchFocus.ps1 `
  -Type exe `
  -Path "C:\Program Files\Google\Chrome\Application\chrome.exe" `
  -Focus `
  -FocusDelayMs 0 `
  -TimeoutMs 2500 `
  -PostFocusObserveMs 900 `
  -SimulateFocusStealAfterMs 150 `
  -SimulateFocusStealDurationMs 3000
```

The expected result is exit code `1`, `Focus.Success: true`, and `FocusRetained: false`. The fixed timing should retain Chrome focus:

```powershell
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File .\tools\Diagnose-LaunchFocus.ps1 `
  -Type exe `
  -Path "C:\Program Files\Google\Chrome\Application\chrome.exe" `
  -Focus `
  -FocusDelayMs 350 `
  -TimeoutMs 2500 `
  -PostFocusObserveMs 900 `
  -SimulateFocusStealAfterMs 150 `
  -SimulateFocusStealDurationMs 3000
```

The expected result is exit code `0`, `Focus.Success: true`, and `FocusRetained: true`.

## Test Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| xunit | 2.9.3 | Test framework |
| xunit.runner.visualstudio | 3.1.4 | VS Test Explorer integration |
| Microsoft.NET.Test.Sdk | 17.14.1 | Test host |
| coverlet.collector | 6.0.4 | Code coverage collection |

No mocking framework is used. All tests are direct unit tests against concrete implementations.

## Test Coverage by Area

### ConfigModelsTests

Tests loading version 1 files and saving through `ConfigLoader`.

| Test | What it verifies |
|------|-----------------|
| `Deserialize_ValidConfig_ReturnsItems` | Parses a config with two items; checks name, type, path, and that optional fields default to null |
| `Deserialize_WithOptionalFields_ParsesCorrectly` | Parses `args` and `icon` optional fields |
| `Deserialize_FocusLaunchedApps_ParsesCorrectly` | Parses the top-level `focusLaunchedApps` setting |
| `Deserialize_FocusLaunchedApps_CanBeDisabled` | Parses explicit `focusLaunchedApps: false` while the model default remains enabled |
| `Deserialize_EmptyItems_ReturnsEmptyList` | Empty items array produces an empty list, not null |
| `Deserialize_AllTypes_ParsesCorrectly` | All three `LaunchItemType` enum values (`Exe`, `Url`, `Store`) deserialize from JSON strings |
| `ConfigLoader_MissingFile_ReturnsFileNotFound` | `ConfigLoader.Load` returns `FileNotFound` status for a nonexistent path |
| `ConfigLoader_ValidFile_ReturnsSuccess` | Writes a temp file, loads it, asserts `Success` status and correct item count |
| `ConfigLoader_MalformedJson_ReturnsParseError` | Malformed JSON returns `ParseError` status with a non-null error message |
| `ConfigLoader_Save_WritesValidJson` | Round-trips a config through `Save` then `Load`; verifies data integrity |
| `ConfigLoader_Save_PreservesAllFields` | Round-trip preserves optional fields (`Args`, `Icon`) |

Source under test: `LaunchDeck.Shared/ConfigModels.cs`, `LaunchDeck.Shared/ConfigLoader.cs`

### ConfigSchemaV2Tests

Tests the version 2 format: lossless version 1 upgrade, default layout, both name casings, serializer and parser agreement, deterministic ID repair, and the error text for each malformed field and broken rule. It also checks that `config.sample.json` is valid.

### ConfigSaveTests

Tests that loading never rewrites the file, that a file in use is a `LoadError`, that a save keeps the previous version, and that a failure while writing the backup or replacing the config leaves the original intact with no temporary files. Failures are injected through the internal `ConfigLoader.Save` overload.

### EditorSaveTests

Tests that the editor keeps other pages, layout and IDs, that an unreadable config is explained, that a config in use is not replaced, that one changed by another program is only replaced after asking, that a damaged one can be replaced without another change, and that a failed or declined save stays dirty and does not send `config-updated`.

### ConfigUpgradeScenarioTests

Follows a version 1 file through the editor, a save and the JSON sent to the widget, and checks IDs, page order, spans, the default page, launch fields and settings at the end. A second test damages the saved file and recovers it from the backup. Game Bar itself, installing the package and the redirected config folder are left to the manual checks.

### GridLayoutTests

Tests responsive columns at 300, 400 and 600 pixels, unusable widths, exact pixel bounds, first-fit placement, narrowing of wide tiles, span errors and drop positions. A seeded random test compares 500 mixed-span pages with a separate brute-force search, which also proves there is no overlap or out-of-bounds tile. The time budget test uses the best of five runs: 1,000 tiles in 16 ms, and 50,000 wide tiles in 500 ms to catch a quadratic search.

Source under test: `LaunchDeck.Shared/GridLayout.cs`

### LayoutEditorTests

Tests reordering, resizing, moves between pages, undo, and that every rejected edit returns its own error and leaves the config unchanged.

Source under test: `LaunchDeck.Shared/LayoutEditor.cs`

### WidgetStateTests

Tests what the widget shows after loads, failures, resizes, page switches and focus changes: the remembered page, the fallback when it is deleted, empty pages, and the remembered tile on each page. Also tests mixed tile sizes at 300, 400 and 600 pixels, and that a stale load, a late focus event or an icon for replaced tiles is ignored.

Source under test: `LaunchDeck.Shared/WidgetState.cs`

### WidgetFocusTests

Tests arrow-key and controller navigation between tiles, page tabs and the edit button, where focus goes after a redraw, and how far the tabs scroll to show the focused one. A seeded random test checks 400 mixed-span pages with 2 to 8 columns: every tile must be reachable from every other, and repeating one direction must never loop.

Source under test: `LaunchDeck.Shared/FocusNavigator.cs`

### WidgetDiagnosticsTests

Tests the layout line that the widget logs: its numbers, the errors of a rejected config, and that names, paths and arguments are left out.

Source under test: `LaunchDeck.Shared/WidgetDiagnostics.cs`

### WidgetLocalizationTests

Tests that every widget language has every string with the same placeholders, and that each key used in the widget's code exists. It reads copies of the widget's `.resw` and `.cs` files, because the UWP project can't be referenced.

### TileMetricsTests

Tests the icon and label arrangement for each tile size, and that both fit every allowed cell size, gap and span.

Source under test: `LaunchDeck.Shared/TileMetrics.cs`

### LogTextTests

Tests that the log describes a launched item without its folder, or the user name, path and query of a URL.

Source under test: `LaunchDeck.Shared/LogText.cs`

### WidgetOpacityTests

Tests the background alpha for the opacity that Game Bar asks for, as a fraction and as a percentage.

Source under test: `LaunchDeck.Shared/WidgetOpacity.cs`

### LaunchRouteTests

Tests which items go to Game Bar and which go to the companion, with `focusLaunchedApps` on and off.

Source under test: `LaunchDeck.Shared/LaunchRoute.cs`

### LaunchHandlerTests

Tests the companion process launch logic (`LaunchDeck.Companion.LaunchHandler`) -- `BuildProcessStartInfo` static method and `Launch` failure path.

| Test | What it verifies |
|------|-----------------|
| `BuildProcessStartInfo_Exe_SetsFileName` | EXE type sets `FileName`, empty `Arguments`, `UseShellExecute = true` |
| `BuildProcessStartInfo_ExeWithArgs_SetsArguments` | EXE type with args populates `Arguments` correctly |
| `BuildProcessStartInfo_Url_SetsFileNameToUrl` | URL type sets `FileName` to the URL, `UseShellExecute = true` |
| `BuildProcessStartInfo_Store_SetsFileNameToProtocol` | Store type sets `FileName` to the protocol URI |
| `BuildProcessStartInfo_UnknownType_ThrowsArgumentException` | Unknown type string throws `ArgumentException` |
| `Launch_InvalidPath_ReturnsFailureWithError` | Launching a nonexistent EXE returns `success = false` with a non-null error message |
| `BuildProcessStartInfo_IsCaseInsensitive` (Theory, 4 cases) | Type string matching is case-insensitive (`"EXE"`, `"Exe"`, `"URL"`, `"Store"`) |
| `BuildProcessStartInfo_UrlAndStore_IgnoresArgs` (Theory, 2 cases) | URL and Store types ignore the `args` parameter (empty `Arguments`) |
| `TryExtractStoreAumid_FromAppsFolderPath_ReturnsAumid` | The app ID is read from a `shell:AppsFolder\...` path |
| `TryExtractStoreAumid_FromBareAumid_ReturnsAumid` | An app ID without the prefix is accepted as it is |
| `BuildProcessStartInfo_Exe_StartsInTheProgramsFolder` | An EXE starts in its own folder |
| `BuildProcessStartInfo_ExeThatIsNotAFile_KeepsTheDefaultFolder` | Commands and quoted paths don't throw |

Source under test: `LaunchDeck.Companion/LaunchHandler.cs`

### ShutdownListenerTests

Tests how the companion answers when Windows asks it to close (`LaunchDeck.Companion.ShutdownListener`): it closes only once Windows confirms, and refuses while the editor has unsaved changes.

### EditorProcessTests

Starts the real companion executable as the editor. Checks that a second request restores the open editor instead of opening another, that a save in the editor is reported to the companion, that a new companion can tell an editor from a companion that hangs, and that the process ends when the editor is closed.

Source under test: `LaunchDeck.Companion/Editor/EditorProcess.cs`, `EditorManager.cs`

### FocusTargetResolverTests

Tests how the companion decides which process to bring to the front (`LaunchDeck.Companion.FocusTargetResolver`): the process name of an EXE item, and the browser's path in the registered open command for a URL.

### LaunchDiagnosticsTests

Tests the diagnostic command-line parser for companion launch/focus investigations.

| Test | What it verifies |
|------|-----------------|
| `TryParse_WithFocusOptions_ParsesLaunchDiagnostic` | Parses focus delay, timeout, post-focus observation, focus-steal simulation, launch id, and report path |
| `TryParse_MissingPath_ReturnsFalse` | Rejects diagnostics without a target path |
| `TryParse_NoFocus_DisablesFocus` | `--no-focus` overrides a prior `--focus true` flag |

Source under test: `LaunchDeck.Companion/LaunchDiagnostics.cs`

### LocalizationTests

Tests companion editor resource lookup and culture fallback.

| Test | What it verifies |
|------|-----------------|
| `Strings_Get_ReturnsNeutralString` | English neutral resource lookup works |
| `Strings_Get_ReturnsLocalizedString` | Spanish satellite resources are selected by `CurrentUICulture` |
| `Strings_Get_ReturnsTraditionalChineseForRegionCulture` | Region-specific Traditional Chinese cultures fall back to `zh-Hant` resources |
| `Strings_Get_ReturnsAudienceCountryLocalizations` (Theory, 3 cases) | Brazilian Portuguese, Russian, and Ukrainian satellite resources are selected by `CurrentUICulture` |
| `Strings_Format_UsesLocalizedTemplate` | Formatted localized templates use the active UI culture |
| `EveryLanguage_TranslatesEveryStringWithTheSamePlaceholders` (Theory, 9 cases) | No language is missing a string, has an unused one, or drops a `{0}` placeholder |
| `EveryStringTheXamlNames_Exists` | Every key used in the editor's XAML is defined |
| `Shortcuts_AreNamedAsOnTheKeyboard` (Theory, 4 cases) | Shortcut hints use the language's key names |

Source under test: `LaunchDeck.Companion/Localization/Strings.cs`

### IconExtractorTests

Tests icon caching and extraction utilities (`LaunchDeck.Companion.IconExtractor`).

| Test | What it verifies |
|------|-----------------|
| `GetCacheFileName_ReturnsDeterministicHash` | Same path produces the same cache filename; filename ends with `.png` |
| `GetCacheFileName_DifferentPaths_DifferentNames` | Different EXE paths produce different cache filenames |
| `ExtractFromExe_ValidExe_SavesPng` | Extracts an icon from `notepad.exe` to a temp directory; verifies the output file exists |
| `ExtractFromExe_NonexistentExe_ReturnsFailure` | Nonexistent EXE path returns `Success = false` |
| `GetFaviconUrl_ExtractsDomain` | Extracts the domain from a full URL for favicon lookup |

Source under test: `LaunchDeck.Companion/IconExtractor.cs`

Note: `ExtractFromExe_ValidExe_SavesPng` depends on `C:\Windows\notepad.exe` being present on the machine. This test will fail in environments without a standard Windows installation (e.g., minimal containers).

### EditorModelTests

Tests the editor's data model: adding, removing and moving items on the current page, what is selected afterwards, which actions count as changes, warnings for every page, and saving every page.

Source under test: `LaunchDeck.Companion/Editor/EditorModel.cs`

### EditorViewModelTests

Tests that the preview matches the shared layout engine, that a tile keeps its identity when it moves, that an edit can only reach the item it was typed for, that nothing is written before a save, and that late or canceled icons are ignored. Icons are loaded by a fake that finishes when the test says so.

Source under test: `LaunchDeck.Companion/Editor/EditorViewModel.cs`, `TileViewModel.cs`, `TileIconLoader.cs`, `IconSource.cs`

### EditorHistoryTests

Tests that every kind of edit can be undone and redone, by comparing the saved file. Also covers typing as one step, the clean point after a save, what is selected after an undo, the 100-step limit, and that the copies include every config field.

Source under test: `LaunchDeck.Companion/Editor/EditorHistory.cs`, `EditorModel.cs`

### EditorGestureTests

Tests what drags, resizes, shortcuts, renames and name suggestions do, by calling the view model as the window does. A drag must preview exactly what dropping gives, and canceling must change nothing.

Source under test: `LaunchDeck.Companion/Editor/EditorViewModel.cs`, `TileSize.cs`, `NameSuggestion.cs`, `AutoScroll.cs`

### EditorPageTests

Tests adding, renaming, duplicating, reordering and deleting pages, the page that opens first, moving items between pages, and the layout settings. After every kind of move, each item must be on exactly one page. The previewed widths must match the package manifest.

Source under test: `LaunchDeck.Companion/Editor/EditorModel.cs`, `EditorViewModel.cs`, `PageViewModel.cs`

### EditorPerformanceTests

Tests that editing a config of 20 pages with 100 items each stays within 50 ms per action, using the best of six runs, and that a deleted tile and its icon are freed while undo can still bring the item back. `EditorWindowTests` has the budget for drawing a page of 100 tiles.

Source under test: `LaunchDeck.Companion/Editor/EditorViewModel.cs`, `EditorHistory.cs`, `TileIconLoader.cs`

### GamepadTests

Tests which direction the stick counts as, that a held direction repeats and a held button doesn't, that a button held from before is ignored, and which control is found in a direction. `EditorWindowTests` checks that a controller reaches every control.

Source under test: `LaunchDeck.Companion/Editor/Gamepad.cs`, `SpatialFocus.cs`

### EditorWindowTests

Opens the real editor window off-screen and checks tile positions, selection, the minimum window size, that the window fits a small screen, that a narrow window shows either the preview or the panel, and that the companion is set up for touch. It simulates a finger that scrolls and drags, controller buttons and the on-screen keyboard. It also checks that every control has a name for screen readers, the Tab order, and that the focus follows moved tiles. Any WPF binding error fails the test, because a mistyped binding compiles and only shows up at run time. Window tests share one WPF thread (`WpfThread`), since a process can only have one WPF `Application`.

Source under test: `LaunchDeck.Companion/Editor/EditorWindow.xaml` and its code-behind, `EditorTheme.xaml`

### ConfigLoaderPathTests

Tests `ConfigLoader.GetDefaultConfigPath` and `ConfigLoader.StripPackagePath` -- the path resolution logic that ensures the UWP widget and Win32 companion resolve the same config file.

| Test | What it verifies |
|------|-----------------|
| `GetDefaultConfigPath_EndsWithExpectedPath` | Default path ends with `LaunchDeck\config.json` |
| `StripPackagePath_RemovesPackagesSegment` | Strips the `Packages\<id>\LocalState` suffix from a UWP-virtualized path |
| `StripPackagePath_LeavesNormalPathUnchanged` | Non-virtualized paths pass through unchanged |
| `StripPackagePath_IsCaseInsensitive` | Detects the `Packages` segment regardless of casing |

Source under test: `LaunchDeck.Shared/ConfigLoader.cs`

### ConfigParseTests

Tests `ConfigLoader.ParseJson` -- the manual `JsonDocument` parser that the widget and companion both use instead of `JsonSerializer.Deserialize`. .NET Native's AOT compiler silently ignores `[JsonPropertyName]` attributes, so config is read with this hand-written parser instead.

| Test | What it verifies |
|------|-----------------|
| `ParseJson_LowercaseProperties_ParsesCorrectly` | Parses lowercase JSON property names (the format the companion produces) |
| `ParseJson_PascalCaseProperties_ParsesCorrectly` | Parses PascalCase JSON property names |
| `ParseJson_FocusLaunchedApps_ParsesLowercaseAndPascalCase` | Parses the top-level focus setting in both supported casings |
| `ParseJson_FocusLaunchedApps_DefaultsTrueWhenMissing` | Missing focus setting defaults to enabled |
| `ParseJson_FocusLaunchedApps_CanBeDisabled` | Explicit `focusLaunchedApps: false` disables foreground forcing |
| `ParseJson_ExeType_CaseInsensitive` | `"exe"` and `"EXE"` both parse to `LaunchItemType.Exe` |
| `ParseJson_UrlType_CaseInsensitive` | `"url"` and `"Url"` both parse to `LaunchItemType.Url` |
| `ParseJson_StoreType_CaseInsensitive` | `"store"` and `"STORE"` both parse to `LaunchItemType.Store` |
| `ParseJson_AllThreeTypes_InOneConfig` | A config with all three item types parses all correctly |
| `ParseJson_EmptyItemsArray_ReturnsEmptyConfig` | Empty `items` array returns an empty config, not null |
| `ParseJson_MissingItemsProperty_ReturnsEmptyConfig` | JSON without an `items` property returns an empty config |
| `ParseJson_NullItems_ReturnsEmptyConfig` | Explicit `null` for `items` returns an empty config |
| `ParseJson_OptionalFields_NullWhenAbsent` | `Args` and `Icon` are null when not present in JSON |
| `ParseJson_OptionalFields_NullWhenExplicitlyNull` | `Args` and `Icon` are null when explicitly set to `null` in JSON |
| `ParseJson_OptionalFields_PresentWhenProvided` | `Args` and `Icon` are populated when present |
| `ParseJson_MultipleItems_AllParsed` | Four items with mixed types and optional fields all parse correctly |
| `ParseJson_MatchesJsonSerializerOutput` | Round-trips a config through `JsonSerializer.Serialize` then `ParseJson`; verifies identical data |

Source under test: `LaunchDeck.Shared/ConfigLoader.cs`

### IconExtractorCacheTests

Tests the icon cache hit/stale/miss behavior for both EXE icons and favicons (`LaunchDeck.Companion.IconExtractor`).

| Test | What it verifies |
|------|-----------------|
| `GetIconCacheDir_CreatesDirectory` | Returns a path ending in `icons` and ensures the directory exists |
| `ExtractFromExe_CacheHit_ReturnsCachedFile` | Second extraction returns the same cached file without rewriting it |
| `ExtractFromExe_StaleCache_ReExtracts` | Cache file older than the source EXE is regenerated |
| `FetchFaviconAsync_PrivateHost_IsNotLookedUp` | A private host fails at once, without a request |
| `HasPublicHost_OnlyForPublicWebsites` | Private host names are not sent to the favicon service |
| `FetchFaviconAsync_FreshCache_ReturnsCachedFile` | Favicon within the 7-day TTL is returned from cache without re-fetching |
| `FetchFaviconAsync_StaleCache_DoesNotReturnStaleFile` | Favicon older than 7 days is not served stale; re-fetch failure returns failure |

Source under test: `LaunchDeck.Companion/IconExtractor.cs`

Note: EXE cache tests depend on `C:\Windows\notepad.exe`. Favicon tests use temp directories with synthetic cache files.

### IconExtractorCustomIconTests

Tests `IconExtractor.LoadCustomIcon` -- loading user-selected icon files (PNG, ICO) and converting them to PNG bytes for IPC transport.

| Test | What it verifies |
|------|-----------------|
| `LoadCustomIcon_PngFile_ReturnsBytesAndSuccess` | A valid PNG file returns success with non-empty byte data |
| `LoadCustomIcon_IcoFile_ConvertsToPngBytes` | An ICO file is converted to PNG bytes (verified by PNG magic bytes `89 50 4E 47`) |
| `LoadCustomIcon_ReturnsAPngOfAtMost256Pixels` | PNG, JPG and BMP become a PNG of at most 256 pixels with the same proportions |
| `LoadCustomIcon_NonexistentFile_ReturnsFailure` | A nonexistent path returns failure with null data |
| `LoadCustomIcon_UnsupportedExtension_ReturnsFailure` | A `.txt` file returns failure (unsupported extension) |

Source under test: `LaunchDeck.Companion/IconExtractor.cs`

Note: `LoadCustomIcon_IcoFile_ConvertsToPngBytes` extracts an icon from `C:\Windows\notepad.exe` to create the test ICO file.

### IconExtractorStoreTests

Tests `IconExtractor.ExtractStoreAppIcon` -- extracting icons from installed Store apps by AUMID.

| Test | What it verifies |
|------|-----------------|
| `ExtractStoreAppIcon_KnownApp_ReturnsIconData` | Finds an installed app with an icon and extracts it successfully (skips if none available) |
| `ExtractStoreAppIcon_InvalidAumid_ReturnsFailure` | A nonexistent package AUMID returns failure |
| `ExtractStoreAppIcon_MalformedAumid_ReturnsFailure` | A malformed AUMID (no `!` separator) returns failure |

Source under test: `LaunchDeck.Companion/IconExtractor.cs`

Note: `ExtractStoreAppIcon_KnownApp_ReturnsIconData` uses `StoreAppEnumerator` to find a real installed app, so it is environment-dependent and will skip if no apps have resolvable icons.

### StoreAppEnumeratorTests

Tests `StoreAppEnumerator.GetInstalledApps` and `GetPackageFamilyName` -- enumerating installed Store/UWP apps and parsing AUMIDs.

| Test | What it verifies |
|------|-----------------|
| `GetInstalledApps_ReturnsNonEmptyList` | At least one app is returned on a standard Windows installation |
| `GetInstalledApps_AllAppsHaveNameAndAumid` | Every returned app has a non-empty `Name`, non-empty `Aumid`, and `Aumid` contains `!` |
| `GetInstalledApps_ExcludesFrameworkPackages` | Framework packages (`Microsoft.NET`, `Microsoft.VCLibs`) are filtered out |
| `ReadApps_ListsEachVisibleAppWithItsLogo` | A package with several apps lists each one that has a Start menu entry |
| `GetLogo_IsTheOneOfThatApp` | An item gets the icon of its own app, not of the package's first one |
| `GetInstalledApps_IsSortedByName` | Results are sorted alphabetically by display name (case-insensitive) |
| `GetInstalledApps_ContainsKnownApp` | At least one Microsoft app is present in the results |
| `ParseAumid_ExtractsPackageFamilyName` | Extracts the package family name from a well-formed AUMID (`SpotifyAB.SpotifyMusic_zpdnekdrzrea0`) |
| `ParseAumid_InvalidFormat_ReturnsNull` | An AUMID without `!` returns null |

Source under test: `LaunchDeck.Companion/StoreAppEnumerator.cs`

Note: Most tests in this class are environment-dependent -- they query the real Windows package manager and will produce different results on different machines.

## Test Patterns

This project uses a straightforward approach to testing:

- **Direct unit tests only.** No mocking framework (e.g., Moq, NSubstitute) is used. All tests call static methods or construct concrete objects directly.
- **Arrange-Act-Assert.** Each test follows a clear setup, execution, and assertion structure.
- **Temp files for I/O tests.** Tests that exercise file I/O (`ConfigLoader.Load`, `ConfigLoader.Save`, `IconExtractor.ExtractFromExe`) create temp files/directories and clean up in a `try/finally` block.
- **Known OS fixtures.** Some tests rely on `C:\Windows\notepad.exe` being present, which is a safe assumption on standard Windows installations but makes these tests non-portable.
- **Tuple return types for results.** Production code uses value tuples (e.g., `(bool Success, string? Error)`) and result objects (`ConfigLoadResult`) rather than exceptions for expected failure cases, and tests verify both the success and failure paths.

## What Cannot Be Unit Tested

Several areas of the codebase are not covered by automated tests due to runtime and environmental constraints:

### UWP Widget UI (`LaunchDeck.Widget`)

The widget project is a UWP XAML app that runs inside the Xbox Game Bar host
process. It requires the Game Bar runtime to instantiate `XboxGameBarWidget`
objects and render XAML. There is no headless UWP test host that can simulate
that hosting and rendering environment. Page state, placement, responsive
layout, tile metrics, focus navigation and log text are therefore in Shared and
unit tested. What stays manual, in the final phase, is the Game Bar and XAML
behavior: drawing, real focus and controller input, scrolling, pinning and launches.

### App Service IPC

Communication between the widget and companion process uses Windows App Services (`Windows.ApplicationModel.AppService`). This requires:
- Both processes to be deployed via the MSIX package
- The App Service connection to be brokered by the OS package manager
- The companion to be registered as a background task

None of these conditions can be replicated in an xUnit test runner. The IPC layer must be tested end-to-end by deploying the full package.

### Icon Extraction (full pipeline)

While `GetCacheFileName` and `GetFaviconUrl` are pure functions that are unit-testable, the actual icon extraction from EXE files (`ExtractFromExe`) uses Win32 shell APIs and requires real EXE files on disk. The existing test covers `notepad.exe` as a known fixture, but this is an integration test by nature -- it touches the filesystem and calls platform APIs.

### Game Bar Integration

Registering the widget with Game Bar, handling activation, and managing the widget lifecycle all depend on the Game Bar host. These paths can only be tested by deploying the MSIX package and opening Game Bar.

### Process Launching (`LaunchHandler.Launch` -- success path)

The `Launch` method calls `Process.Start`, which actually spawns a process. `BuildProcessStartInfo` is tested in isolation, and the failure path (nonexistent EXE) is covered by `Launch_InvalidPath_ReturnsFailureWithError`. However, verifying that a process was actually launched successfully is a side-effectful integration concern that is not covered.

## Testing Boundaries

| Layer | Testable? | How |
|-------|-----------|-----|
| `LaunchDeck.Shared` (config models, loader, serialization, JSON parsing, path resolution, tile layout) | Yes | xUnit unit tests |
| `LaunchDeck.Companion` (launch logic, icon cache naming, favicon URL, editor model and view models) | Yes | xUnit unit tests |
| `LaunchDeck.Companion` (editor window layout and bindings) | Yes | xUnit, with the real window shown off-screen |
| `LaunchDeck.Companion` (icon cache hit/stale behavior, custom icon loading) | Yes | xUnit with temp directories |
| `LaunchDeck.Companion` (store app enumeration, AUMID parsing) | Yes | xUnit (environment-dependent) |
| `LaunchDeck.Companion` (icon extraction from real EXEs, store app icon extraction) | Partially | xUnit with known OS fixtures (`notepad.exe`) and installed apps |
| `LaunchDeck.Companion` (process launching -- success path) | No | Side-effectful; tested manually |
| Widget state, placement, responsive calculations, and focus-neighbor decisions extracted from UWP | Yes | xUnit against Shared/testable view-model logic |
| `LaunchDeck.Widget` (Game Bar hosting, XAML rendering, real input and focus) | No | Requires Game Bar runtime; final-phase manual validation |
| App Service IPC (widget <-> companion) | No | Requires MSIX deployment; manual only |
| MSIX packaging and activation | No | Requires deployment; manual only |

## GitHub Evidence and Sequencing

Testing work is tracked in the
[LaunchDeck project board](https://github.com/users/Tien-Lam/projects/3)
and follows [the development workflow](WORKFLOW.md).

Before an implementation issue moves to `In Review`, add a GitHub issue comment with:

- the immutable commit SHA and its tree SHA after confirming the working tree is
  clean;
- every automated command or CI check and its pass/fail result;
- anything not run, why it was not run, and the issue that tracks it;
- discovered risks, follow-ups, and blocker relations.

After recording that immutable evidence, automatically start a separate review
session with no inherited conversation history. Give it the issue and acceptance
criteria, repository instructions, and exact commit SHA; the reviewer resolves
the tree independently, reports findings without editing, and records its
session, findings, and dispositions on the GitHub issue. An in-scope finding
returns the issue to `In Progress`. Any content change requires another commit,
the relevant automated checks, and a new clean-context review session. The issue
can be completed only when the latest review says `no findings` and its tree
matches the proposed final tree.

Tests and builds that can run without a person interacting with the installed
product belong in agentic milestones. This includes Shared builds, Windows
cross-compilation, xUnit, CI, and an explicitly authorized remote MSIX build.

Installation, Game Bar activation, mouse/touch/controller interaction, hardware
coverage, and subjective UX acceptance are labeled `Manual validation`. They
must be sub-issues of the final milestone in their project and blocked by the
automated hardening gate. Do not perform them early or use them to block
otherwise ready agentic work.

When manual validation finds a failure, create a linked `Bug` sub-issue, make it
a blocker where required, and keep the acceptance issue focused on evidence.

## Manual Testing Procedure

For areas that cannot be automated, follow this procedure only from the
applicable final-phase `Manual validation` issue. Record the artifact, commit,
environment, checklist results, and linked defects on that GitHub issue.

### Prerequisites

- Visual Studio 2022 with UWP workload and Windows SDK 10.0.26100.0
- Windows 10/11 with Xbox Game Bar enabled
- Developer Mode enabled in Windows Settings

### Deploy and Launch

1. Open `LaunchDeck.sln` in Visual Studio.
2. Set `LaunchDeck.Package` as the startup project.
3. Set platform to `x64` and configuration to `Debug`.
4. Press F5 (or Deploy without debugging via Ctrl+F5).
5. Open Xbox Game Bar with `Win+G`.
6. Find the LaunchDeck widget in the widget menu and pin it.

### Manual Test Checklist

- **Config loading:** Place a valid `config.json` in `%LOCALAPPDATA%\LaunchDeck\config.json`. Verify the widget displays the configured items in a grid.
- **Tile sizes and resizing:** Configure 1x1, 2x1 and 2x2 items. Resize the widget between 300 and 600 pixels wide and verify that tiles reflow without clipping, icons stay loaded, and the edit button never covers a tile.
- **Pages:** Configure several pages, including an empty one and one with a long name. Verify that the tabs switch pages at 300 pixels wide, that hiding and showing the widget keeps the page, and that closing and reopening it returns to the default page.
- **Keyboard and controller:** Using only arrow keys, then only a controller, verify that every tile, page tab and the edit button can be reached and activated, and that Up from a tab returns to the last focused tile. With more tabs than fit, verify at 300 and 400 pixels that each tab and its focus border are completely visible when you move to it from either side.
- **Pinned background:** In Game Bar settings > Personalisation, set "Pinned (click-through disabled)" to the lowest transparency. Pin the widget and close Game Bar. Verify the background is solid. Raise the transparency and verify the background follows it while the tiles stay solid.
- **Tooltips:** Point at the edit button until its tooltip shows, then press Win+G. Verify the tooltip disappears with the widget and shows again after you reopen Game Bar. Repeat with a page tab that has a long name.
- **EXE launch:** Click an EXE-type item. Verify the application starts.
- **Focus behavior:** With the default "Bring launched apps to the front" setting on, launch EXE, URL, and Store items from an active game. Verify EXE launches are foregrounded when Windows exposes a process/window, and verify Store apps still dismiss Game Bar consistently. Turn the setting off, save, then launch an EXE, a URL and a Store item again. Verify each one opens once, and that LaunchDeck does not pull focus back after the target starts.
- **Launch with the editor open:** With the editor open and in front, launch a Store item such as Calculator, then again with one Calculator already open. Verify the new window opens in front of the editor.
- **Widget after a launch:** Launch an EXE item from the unpinned widget, then press Win+G. Verify the widget shows again. Minimize it yourself, close and reopen Game Bar, and verify it stays minimized.
- **Update and removal:** Update or remove the package while the widget is in use. Verify it takes a few seconds and that Windows logs no hang for `LaunchDeck.Companion`. Repeat with unsaved changes in the editor, and verify you get time to save.
- **URL launch:** Click a URL-type item. Verify the browser opens to the correct URL.
- **Store app launch:** Click a store-type item. Verify the store app launches.
- **Editor comes to the front:** With another program in front, open Game Bar and click the gear button. Verify the editor appears in front of that program. Repeat with the editor already open behind it, and with a maximized editor, which must stay maximized.
- **Editor process:** Open the editor, and check in Task Manager that a second `LaunchDeck.Companion` runs. Close the editor and verify that only the first remains.
- **Add EXE via editor:** Open the editor (gear button), click "+ Add item" > "EXE Application". Verify a new tile is added and selected. Set a name and browse for an EXE, then click "Save". Verify the item appears in the widget grid.
- **Add Store App via editor:** Click "+ Add item" > "Store App". Verify a new tile is added and selected. Click Browse in the panel to open the Store App Picker. Select an app and verify Name and Path are populated. Save and verify the item appears.
- **Drag and resize:** Drag a tile to another place and drag its corner handle. Verify the preview shows the result before you release, Escape cancels, and the preview scrolls near its edges.
- **Manage pages:** Add, rename, reorder, duplicate and delete pages in the editor. Drag a tile onto another page. Choose which page opens first, save, and verify the widget follows.
- **Layout settings:** Change the columns, tile size, spacing and names on tiles, and preview at 300, 400 and 600 pixels. Save and verify the widget looks like the preview at the same width.
- **Editor with a keyboard and Narrator:** Add, name, move, resize and delete a tile without the mouse. Verify that Narrator reads the tile, its size, its problems and the dialogs.
- **Editor with touch:** Select tiles, scroll the preview, and move and resize with the buttons. Drag the resize handle and the sliders. Hold a tile, then drag it, also onto another page's tab, and hold one without moving to open its menu. Tap the Name and Path fields and "Custom icon", and verify that the on-screen keyboard doesn't cover the field, also on a small screen.
- **Editor with a controller:** With only a controller, open the editor from Game Bar, add, name, move, resize and delete a tile, choose an EXE in the file dialog, change the settings and save. Verify that the focus is always visible, and that the buttons do nothing in the editor while a game or Game Bar is in front.
- **Editor on a small screen:** Make the editor window as small as it goes, or use a handheld. Verify that selecting a tile shows a bar below the preview, that "Edit" and the settings button replace the preview and Escape brings it back, and that nothing is cut off.
- **Unsaved changes prompt:** Make a change (add, edit, delete, or reorder), then close the window. Verify a themed dialog appears with Save / Don't Save / Cancel options.
- **Store App Picker scrolling:** Open the Store App Picker and verify smooth scrolling with touch, keyboard arrows, and mouse wheel.
- **Icon display:** Verify EXE items show extracted icons and URL items show favicons.
- **Custom icon:** In the editor, set a custom icon (PNG or ICO) on an item. Save and verify the custom icon displays in the widget grid instead of the auto-extracted icon.
- **Error handling:** Remove or corrupt `config.json`. Verify the widget shows an appropriate error state rather than crashing.
- **IPC resilience:** Kill the companion process while the widget is open. Verify the widget handles the disconnection gracefully.

### Debugging

The companion process writes diagnostic logs to `%LOCALAPPDATA%\LaunchDeck\companion.log`. Check this file when troubleshooting IPC failures, icon extraction issues, or launch errors. For editor errors it records only the type and code, because messages often contain file paths with the user's name. For load and save errors, the editor shows the full message.

## Code Coverage

The project includes `coverlet.collector` for coverage data. To generate a coverage report:

```bash
dotnet test LaunchDeck.Tests/ --collect:"XPlat Code Coverage"
```

Coverage results are written to `LaunchDeck.Tests/TestResults/`. Use a tool like `reportgenerator` to produce HTML reports from the generated Cobertura XML.

## See Also

- [Architecture](ARCHITECTURE.md) -- what is testable depends on the two-process architecture
- [Deployment](DEPLOYMENT.md) -- build the solution before running tests
- [Workflow](WORKFLOW.md) -- how automated and manual evidence moves through GitHub
