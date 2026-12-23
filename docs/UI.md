# LaunchDeck UI Documentation

This document describes the UI architecture, theming, layout, interactive behaviors, and activation flow for the LaunchDeck Xbox Game Bar widget.

---

## Dark Theme Approach

LaunchDeck uses a hardcoded dark theme following the ToothNClaw Game Bar widget pattern:

- `App.xaml` sets `RequestedTheme="Dark"` at the Application level.
- `LaunchDeckWidget.xaml` sets `Background="#202020"` directly on the Page element and repeats `RequestedTheme="Dark"`.
- There is **no** Game Bar theme event handling. The widget does not subscribe to `XboxGameBarWidget.ThemeChanged`. The dark appearance is entirely self-managed.
- The widget **does** subscribe to `XboxGameBarWidget.RequestedOpacityChanged` to honor the Game Bar's opacity slider (see Opacity Support below).
- This avoids flickering and inconsistencies that can occur when trying to dynamically match the Game Bar overlay theme.

---

## Opacity Support

The widget subscribes to `XboxGameBarWidget.RequestedOpacityChanged` and applies the requested opacity to the page background's alpha channel:

1. On widget initialization, the handler is registered and the current opacity is applied.
2. When the Game Bar opacity slider changes, `RequestedOpacityChanged` fires.
3. The handler normalizes `widget.RequestedOpacity` (0-100) to a 0.0-1.0 fraction, converts that to an alpha byte (0-255), and rebuilds the page `Background` brush with `Color.FromArgb(alpha, 0x20, 0x20, 0x20)`.

Only the background becomes transparent — text, icons, and tile content stay fully opaque. Setting `Page.Opacity` directly would wash out all content, so the alpha channel approach is used instead.

---

## Color Palette

All colors are defined as `SolidColorBrush` resources in `LaunchDeckWidget.xaml` `Page.Resources`, except the page background which is set inline.

| Token                          | Hex          | Usage                                      |
|--------------------------------|--------------|--------------------------------------------|
| Page `Background`              | `#202020`    | Page/widget background                     |
| `TileBackground`               | `#2D2D2D`   | Default tile background                    |
| `TileBackgroundHover`          | `#383838`   | Tile background on pointer hover           |
| `TileBackgroundPressed`        | `#252525`   | Tile background when pressed               |
| `LaunchSuccessBrush`           | `#4D107C10` | Launch success overlay (Xbox green at 30%) |
| `LaunchFailureBrush`           | `#4DC42B1C` | Launch failure overlay (red at 30%)        |
| `ButtonBackground`             | `#2D2D2D`   | Edit button resting background             |
| `ButtonBackgroundPointerOver`  | `#383838`   | Edit button hover background               |
| `ButtonBackgroundPressed`      | `#252525`   | Edit button pressed background             |
| `ButtonBorderBrush`            | `#1FFFFFFF` | Edit button border (12% white)             |
| `ButtonBorderBrushPointerOver` | `#1FFFFFFF` | Edit button border on hover (12% white)    |
| `ButtonBorderBrushPressed`     | `#14FFFFFF` | Edit button border when pressed            |
| Secondary text foreground      | `#C5FFFFFF` | Empty state message text (77% white)       |

Click feedback uses `LaunchSuccessBrush` / `LaunchFailureBrush` overlays that fade out over 400ms.

---

## XAML Structure

The page layout follows this hierarchy:

```
Page (Background=#202020, RequestedTheme=Dark)
  Page.Resources (brush definitions)
  Grid (Padding=8)
    ScrollViewer "ItemsScrollViewer"  -- vertical scrolling for overflow
      GridView "ItemsGrid"           -- centered tile grid, XYFocusKeyboardNavigation
        ItemsWrapGrid                -- 4-column horizontal wrap, centered
        DataTemplate                 -- per-tile template (LaunchItem)
    Button "EditButton"              -- circular gear button, bottom-right
    TextBlock "LoadingState"         -- "Loading...", centered, Visibility=Collapsed
    StackPanel "EmptyState"          -- centered message, Visibility=Collapsed
```

### GridView (ItemsGrid)

- Bound to `Items` via `{x:Bind Items}` (an `ObservableCollection<LaunchItem>` on the page).
- `SelectionMode="Single"` with `SingleSelectionFollowsFocus="True"` -- the focused tile is also the selected tile, providing a clear visual indicator for keyboard/controller navigation.
- `IsItemClickEnabled="True"` with handler `OnItemClick`.
- `XYFocusKeyboardNavigation="Enabled"` for reliable arrow key and D-pad navigation.
- `TabNavigation="Once"` -- Tab enters the grid, arrow keys navigate within it.

### ItemsWrapGrid (GridView.ItemsPanel)

- `MaximumRowsOrColumns="4"` -- enforces a 4-column grid.
- `Orientation="Horizontal"` -- items flow left-to-right, wrapping to new rows.
- `ItemWidth="88"` / `ItemHeight="88"` -- each cell occupies 88x88 device-independent pixels.

---

## Tile Template

Each tile is defined inside `GridView.ItemTemplate` as a `DataTemplate` with `x:DataType="models:LaunchItem"`.

```
Grid "TileRoot" (80x80, CornerRadius=8, Padding=4, Background=TileBackground)
  RenderTransform: CompositeTransform (RenderTransformOrigin=0.5,0.5)
  Border "FocusBorder" (CornerRadius=8, TileFocusBorder, Opacity=0, keyboard/controller focus indicator)
  Border "FeedbackOverlay" (CornerRadius=8, Opacity=0, overlay for launch feedback)
  StackPanel (centered, Spacing=4)
    Image (36x36, Stretch=Uniform, Source bound to IconSource)
    TextBlock (FontSize=12, centered, CharacterEllipsis, MaxLines=1)
```

Key properties:
- **Tile size**: 80x80 within an 88x88 cell, giving 4px implicit margin per side.
- **Corner radius**: 8px rounded corners.
- **CompositeTransform**: Enables scale animations on press (RenderTransformOrigin centered at 0.5,0.5).
- **FeedbackOverlay**: A `Border` layered behind content, used for success/failure color feedback animations.
- **Icon**: 36x36, uniform stretch, bound to `LaunchItem.IconSource` with `Mode=OneWay` to pick up async icon loads.
- **Label**: `FontSize="12"`, single line, `TextTrimming="CharacterEllipsis"` for overflow, `TextAlignment="Center"`.

---

## Interactive States

### Hover

Pointer events animate the tile background over 150ms (was instant swap):

- `PointerEntered` handler: animates `TileRoot.Background` to `TileBackgroundHover` (`#383838`) over 150ms using a `ColorAnimation` storyboard.
- `PointerExited` handler: animates back to `TileBackground` (`#2D2D2D`) over 150ms.

### Pressed

Pointer press adds a scale-down effect:

- `PointerPressed` handler: animates background to `TileBackgroundPressed` (`#252525`) and scales the tile to 0.95 via `CompositeTransform.ScaleX`/`ScaleY` over 100ms.
- `PointerReleased` / `PointerExited`: restores scale to 1.0 and returns to the appropriate background state.

### Launch and Dismiss

On `ItemClick`, the widget launches the target app and dismisses the Game Bar overlay:

1. **URL and Store items** use `XboxGameBarWidget.LaunchUriAsync(uri)` so Game Bar owns overlay dismissal.
2. **EXE items without arguments** also use `LaunchUriAsync` with the file path as a URI (guarded by `widget != null`).
3. `focusLaunchedApps` defaults to enabled. When enabled, EXE items use the companion `launch` IPC action so the companion can foreground the launched process when possible. The widget sends a launch correlation id and a short focus delay so Game Bar can finish dismissing the overlay before the companion calls foreground APIs. URL and Store items continue to prefer `LaunchUriAsync` because Game Bar handles activation, focus, and overlay dismissal for them.
4. **EXE items with arguments**, or when the widget reference is null, or if `LaunchUriAsync` fails, fall back to the companion process via the `launch` IPC action. The companion starts the target with `Process.Start`.
5. Successful companion launches minimize the widget when it is not pinned, matching the dismiss behavior users expect from launch actions without removing the widget from Game Bar.
6. When the widget is pinned, no overlay dismissal occurs — the widget stays visible.

### Click Feedback

After the launch completes, the `FeedbackOverlay` border flashes:

1. The handler locates the `GridViewItem` container via `gridView.ContainerFromItem(item)`.
2. It finds the `FeedbackOverlay` border inside the tile template.
3. The overlay's `Background` is set to `LaunchSuccessBrush` or `LaunchFailureBrush`.
4. The overlay's `Opacity` is animated from 1 to 0 over 400ms using a `DoubleAnimation` storyboard.

Note: In overlay mode, the feedback animation may not be visible since `LaunchUriAsync` dismisses Game Bar immediately.

### Controller / Keyboard Focus

Tiles are focusable for gamepad and keyboard navigation:

- `GridView` uses `SelectionMode="Single"` with `SingleSelectionFollowsFocus="True"` — the focused tile is always the selected tile.
- Custom focus visual: a `FocusBorder` element inside each tile (2px `TileFocusBorder` border, `#60FFFFFF`) shows/hides via `GotFocus`/`LostFocus` handlers. System focus visuals are disabled.
- Focused tiles also get the hover background color for additional visual emphasis.
- On initial load/re-activation, `SelectedIndex` is set to 0 before icon loading starts. Keyboard focus is requested only when the widget is visible and not pinned, and any queued focus request is skipped if a launch starts first.
- All tile colors are read from XAML resources via `GetResourceColor()` — no hardcoded values in code-behind.

---

## Edit Button

A circular floating action button for opening the config editor:

| Property            | Value                                       |
|---------------------|---------------------------------------------|
| Content             | Gear glyph (`\uE713`)                       |
| FontFamily          | Segoe MDL2 Assets                            |
| FontSize            | 16                                           |
| Width / Height      | 40 x 40                                      |
| CornerRadius        | 20 (fully circular)                          |
| HorizontalAlignment | Right                                        |
| VerticalAlignment   | Bottom                                       |
| Margin              | `0,0,8,8` (8px from right/bottom)            |
| ToolTip             | "Edit configuration"                         |

**Behavior** (`OnEditClick`):
1. The button is disabled (`EditButton.IsEnabled = false`) to prevent double-clicks during the IPC call.
2. Sends the `open-editor` IPC action to the companion, which opens the WPF config editor window.
3. The button is re-enabled in a `finally` block after the IPC call completes.

---

## Config Editor

The config editor (`EditorWindow`) is a WPF window with three resizable panes: pages, a live preview and an inspector. The preview uses the same `GridLayout` placements and `TileMetrics` sizes as the widget, so a tile looks and sits the same in both.

### Architecture

- **EditorModel** — the config being edited, the current page and the selected item ID. Has no UI types, and makes every change.
- **EditorViewModel** — shows the model. Every command changes the model and then calls `Refresh`, which updates the pages, tiles and commands. Tiles and pages keep their view models, matched by ID, so selection and loaded icons survive a reflow.
- **TileViewModel** — one tile, and the inspector's fields while it is selected. Edits are sent to the model by item ID, so an edit can only reach the item it was typed for.
- **PageViewModel** — one page in the sidebar.
- **TileIconLoader**, **IconSource** — icon loading, see [Editor Icons](#editor-icons).
- **EditorTheme.xaml** — shared resource dictionary with all colors, brushes, and styles (merged by both editor and picker windows)

The window's code-behind only handles clicks and dialogs.

### Layout

- **Header**: title and "Save and Refresh". It is outside the panes, so it is always visible.
- **Pages** (left): every page with its item count. Selecting one shows it in the preview. The "+ Add item" menu (EXE Application / URL / Store App) is below.
- **Preview** (center): the current page at the widget's default width of 400 pixels. Click a tile to select it, or the background to select nothing. An empty page says so.
- **Inspector** (right): the selected item's fields, or the page and app settings when nothing is selected.

The window opens at 1120x700 and can shrink to 820x480. The panes shrink with it and scroll when needed.

### Inspector

- Name, Type (read-only), Path (with Browse for EXE and Store), Arguments (EXE only) and Custom Icon (with Browse). Changes show in the preview as you type.
- Browse for EXE opens a file picker. Browse for Store opens the Store App Picker and fills in both Name and Path.
- Problems that would stop the item from launching are listed at the top.
- Buttons move the item earlier or later in the page, or delete it.
- Adding an item puts it at the end of the page and selects it.
- With nothing selected, `Focus launched apps` sets the top-level `focusLaunchedApps` option, which is on by default.

Nothing is written to disk until "Save and Refresh".

### Editor Icons

Only icons on the current page are loaded, at most four at a time. Icons come from the same sources, in the same order, as the widget's, and a badge (EXE / URL / APP) stands in while there is none. When a path changes or the page is switched, the icon that was loading is dropped. Icon lookup waits 400 ms after an edit, so typing a URL does not request a favicon for each letter. Images larger than 256 pixels are scaled down while decoding.

### Unsaved Changes

Closing the editor with unsaved changes shows a themed confirmation dialog (Save / Don't Save / Cancel). Any item add, edit, delete or reorder, or a changed setting, counts as a change. Selecting items and switching pages does not. Saving clears the dirty flag. If a save fails, or the user declines "Save anyway?", the editor stays open with the changes.

If the existing config cannot be read, the editor starts empty and an error dialog shows why. Saving then keeps the unreadable file as `config.json.invalid`.

### Validation

On save, `EditorModel.Validate()` checks every page for empty names, empty paths, URLs without `http://`/`https://` scheme, and Store paths without `shell:AppsFolder\` prefix. If issues are found, a themed confirmation dialog shows them with a "Save anyway?" option. If the file cannot be written, an error dialog shows the reason and the existing config is unchanged.

### MessageDialog

A custom borderless WPF dialog (`MessageDialog`) replaces the Win32 `MessageBox` for all confirmations. It uses the same dark theme (`EditorTheme.xaml`) with rounded corners and supports four button layouts: Yes/No, OK/Cancel, OK-only, and a `YesNoCancel` layout that uses contextual labels ("Save" / "Don't Save" / "Cancel").

### Theme

All colors and styles are defined in `EditorTheme.xaml`:
- `PageBackground` (`#202020`), `CardBackground` (`#2D2D2D`), `CardBorder` (`#15FFFFFF`)
- `TextPrimary` (white), `TextSecondary` (`#99FFFFFF`), `TextTertiary` (`#66FFFFFF`)
- `TileBackground` (`#2D2D2D`) and `TileBackgroundHover` (`#383838`), as in the widget, and `TileSelection` (`#60CDFF`)
- Styles: `IconButton`, `FieldLabel`, `PageTitle`, `SectionHeader`, `SidebarItem`, `PreviewTile`, `TileCanvas`, `PaneSplitter`

## Store App Picker

The editor includes a "Select Store App" picker dialog (`StoreAppPickerWindow`) for browsing installed Store/UWP apps.

- Opened via the Browse button in the inspector when a Store App item is selected
- Lists all installed Store/UWP apps using `PackageManager.FindPackagesForUser`
- Uses `ListView` with `VirtualizingPanel.ScrollUnit="Pixel"` for smooth scrolling
- Touch support via `ScrollViewer.PanningMode="VerticalOnly"` and larger touch targets (`Padding="8,6"`)
- Keyboard navigation with `KeyboardNavigation.DirectionalNavigation="Contained"`
- Each entry shows a 32x32 icon (from the package manifest) and app name
- Search box filters by app name (case-insensitive substring match)
- Selection via double-click or OK button
- Selected app fills in the item's Name and Path (`shell:AppsFolder\{AUMID}`)
- Uses the same `EditorTheme.xaml` for consistent visuals

---

## Empty and Error States

The `EmptyState` StackPanel is shown when the grid cannot display tiles. It is centered both vertically and horizontally with `Spacing="8"` and `Padding="16"`.

### EmptyStateTitle

- `FontSize="14"`, `FontWeight="SemiBold"`, centered.
- Default text: "No apps configured".

### EmptyStateMessage

- `FontSize="12"`, centered, `TextWrapping="Wrap"`.
- `Foreground="#C5FFFFFF"` (secondary/muted text, 77% white).

### Trigger Conditions

The `ShowEmptyState(title, message)` method hides `ItemsScrollViewer` (and `LoadingState`) and shows `EmptyState`. It is called from `LoadConfigAsync()` under three conditions:

| Condition                     | Title                   | Message                                          |
|-------------------------------|-------------------------|--------------------------------------------------|
| `ConfigLoadStatus.FileNotFound` | "No apps configured"    | "Click the gear button to add apps"              |
| `ConfigLoadStatus.ParseError`   | "Invalid config file"   | "JSON parse error:\n{error}" (also validation errors) |
| Default page has 0 items        | "No apps configured"    | "Click the gear button to add apps"              |

When items are loaded successfully, `ItemsScrollViewer.Visibility` is set to `Visible`, `EmptyState.Visibility` to `Collapsed`, and `LoadingState` is shown while icons load then collapsed.

---

## Widget Window Sizing

Configured in `Package.appxmanifest` under `GameBarWidget > Window > Size`:

| Dimension  | Value (px) |
|------------|------------|
| Width      | 400        |
| Height     | 350        |
| MinWidth   | 300        |
| MinHeight  | 250        |
| MaxWidth   | 600        |
| MaxHeight  | 500        |

Resizing is enabled in both directions:
- `Horizontal`: true
- `Vertical`: true

The widget is marked `PinningSupported`, `HomeMenuVisible`, `ActivateAfterInstall`, and `FavoriteAfterInstall`.

At the default 400x350 size with 8px grid padding, the 4-column layout (4 x 88px = 352px) fits comfortably. At MinWidth 300, some horizontal scrolling or reflow may occur.

---

## Game Bar Activation Flow

Defined in `App.xaml.cs`.

### OnLaunched (direct launch)

```
protected override void OnLaunched(LaunchActivatedEventArgs args)
{
    Current.Exit();
}
```

The widget is not a standalone app. If launched directly (e.g., from Start menu), it exits immediately. It can only be activated through the Game Bar protocol.

### OnActivated (protocol activation)

1. Checks `args.Kind == ActivationKind.Protocol`.
2. Verifies the URI scheme is `ms-gamebarwidget`.
3. Casts to `XboxGameBarWidgetActivatedEventArgs` and checks `widgetArgs != null`.
4. Creates a `Frame`, sets it as `Window.Current.Content`.
5. Instantiates `XboxGameBarWidget` with the activation args, `CoreWindow`, and the frame.
6. Navigates the frame to `LaunchDeckWidget` page.
7. Calls `Window.Current.Activate()`.

### OnBackgroundActivated (App Service)

When the companion process connects via the `com.launchdeck.service` App Service:

1. Captures the `AppServiceConnection` from `AppServiceTriggerDetails` and stores it in both a private field and the static `App.CompanionConnection` property.
2. Calls `CompanionClient.RaiseCompanionConnected()` to notify subscribers that the connection is ready.
3. Registers `CompanionClient.OnCompanionMessage` on `RequestReceived` for incoming IPC messages.
4. Registers a `ServiceClosed` handler that nulls out `CompanionConnection` and calls `TryRelaunchCompanion()` (retries with exponential backoff: 1s, 2s, 4s).
5. Registers a `Canceled` handler that disposes the connection (so the companion side sees the close), nulls references, and completes the deferral.

### Config Reload Triggers

After initial load, the widget re-invokes `LoadConfigAsync()` on three events:

- **`CompanionClient.ConfigUpdated`** — fired when the companion notifies that config was saved (e.g., after the editor closes).
- **`CompanionClient.CompanionConnected`** — fired when a new App Service connection is established (see `OnBackgroundActivated`), ensuring config is loaded even if the companion restarted.
- **`widget.VisibleChanged`** — fired when the Game Bar overlay becomes visible. Only reloads if `Visible` is true. Catches saves that were missed while the widget was suspended.

These subscriptions are registered once in `OnLoaded` (guarded by `_eventsSubscribed`).

### OnSuspending

Nulls the widget and companion connection references, then completes the deferral.

---

## LaunchItem Model

**File**: `LaunchDeck.Widget\Models\LaunchItem.cs`

Implements `INotifyPropertyChanged` for data binding.

| Property       | Type           | Binding     | Description                                     |
|----------------|----------------|-------------|-------------------------------------------------|
| `Name`         | `string`       | `x:Bind`    | Display label shown under the icon               |
| `Type`         | `string`       | --          | Item type: `"exe"`, `"url"`, or `"store"`        |
| `Path`         | `string`       | --          | Launch target (file path, URL, or store URI)     |
| `Args`         | `string?`      | --          | Optional command-line arguments (EXE only)       |
| `CustomIconPath` | `string?`    | --          | Optional user-specified icon file path           |
| `IconSource`   | `BitmapImage?` | `OneWay`    | Resolved icon for display; raises PropertyChanged |

The `IconSource` property is the only one with change notification, since icons are loaded asynchronously after the item is added to the collection. The `Image` element in the tile template binds to it with `Mode=OneWay`.

### Icon Resolution Order

In `LoadIconsAsync()`, icons are resolved per item in priority order:

1. **Custom icon** -- If `CustomIconPath` is set, call `CompanionClient.LoadCustomIconAsync(iconPath)` to load the image file as base64 PNG data via the companion process.
2. **Type-based** -- If no custom icon:
   - `Type == "exe"`: call `CompanionClient.ExtractIconAsync(path)` to extract the EXE's embedded icon.
   - `Type == "url"`: call `CompanionClient.FetchFaviconAsync(path)` to download the site's favicon.
   - `Type == "store"`: extract the AUMID from the `shell:AppsFolder\` path, then call `CompanionClient.ExtractStoreIconAsync(aumid)` to load the app's icon from its package manifest.
3. **Default fallback** -- On failure or null, fall back to a default asset:
   - `"url"` type: `ms-appx:///Assets/DefaultGlobe.png`
   - All others: `ms-appx:///Assets/DefaultApp.png`

### Data Binding

The page exposes `Items` as a public property:

```csharp
public ObservableCollection<LaunchItem> Items { get; } = new();
```

The `GridView.ItemsSource` binds to this via `{x:Bind Items}`. Because it is an `ObservableCollection`, adding or removing items automatically updates the grid without manual refresh.

---

## File Reference

| File                                         | Role                                   |
|----------------------------------------------|-----------------------------------------|
| `LaunchDeck.Widget\LaunchDeckWidget.xaml`       | XAML layout, resources, data templates   |
| `LaunchDeck.Widget\LaunchDeckWidget.xaml.cs`    | Code-behind: loading, events, feedback   |
| `LaunchDeck.Widget\App.xaml`                   | Application theme (`RequestedTheme=Dark`)|
| `LaunchDeck.Widget\App.xaml.cs`                | Activation, App Service, lifecycle       |
| `LaunchDeck.Widget\Models\LaunchItem.cs`       | Tile data model with INotifyPropertyChanged |
| `LaunchDeck.Package\Package.appxmanifest`      | Widget registration, window sizing       |

## See Also

- [Architecture](ARCHITECTURE.md) -- system overview and UWP sandbox constraints that shape the UI
- [Configuration](CONFIG.md) -- config schema that drives what tiles are displayed in the grid
- [IPC Protocol](IPC.md) -- message protocol used when tile clicks trigger app launches
