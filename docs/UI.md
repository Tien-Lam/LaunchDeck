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
3. `WidgetOpacity.ToAlpha` converts `widget.RequestedOpacity` to an alpha byte (0-255). Microsoft documents the value as 0 to 100 but uses it as 0 to 1 in its sample, so both are accepted. The handler logs the value and rebuilds the page `Background` brush with `Color.FromArgb(alpha, 0x20, 0x20, 0x20)`.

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
| `FailureBorderBrush`           | `#FF99A4`   | Border of a tile that failed to launch, and the message about it |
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
  Page.Resources (brushes, TileContentTemplate, TileStyle, PageTabStyle)
  Grid "RootGrid"                    -- reports width changes, handles arrow keys and controller directions
    Row 0 (*)
      ScrollViewer "TileScroller"    -- vertical scrolling only
        Canvas "TileCanvas"          -- one Button per item, positioned from the shared layout
      TextBlock "LoadingState"       -- "Loading...", only before the first load finishes
      ScrollViewer "EmptyStateScroller" -- centered message, Visibility=Collapsed
    Row 1 (Auto)
      Border "MessageBar"            -- why a launch or opening the editor failed, otherwise Collapsed
    Row 2 (Auto)
      ScrollViewer "PageTabsScroller" -- horizontal, Collapsed when there is one page
        StackPanel "PageTabs"        -- one ToggleButton per page
      ProgressRing "IconProgress"    -- active while icons load
      Button "EditButton"            -- circular gear button, right-aligned
```

The bottom row is separate, so the tabs, progress ring and edit button never cover a tile. The row is there for the edit button anyway, so tabs add no height.

### State and rendering

`WidgetState` in `LaunchDeck.Shared` holds everything the page shows except icons: the status and error, the current page, the tile positions and the tile that has (or should get) focus. It has no UI types, so it is unit tested. The code-behind reports events to it and draws the result:

| Event | State call | Drawing |
|-------|------------|---------|
| Config loaded or failed | `CompleteLoad` | `Render` replaces all tiles, then icons load |
| Widget resized | `Resize` | `PositionTiles` moves the existing tiles; config and icons are not reloaded |
| Page tab clicked | `SelectPage` | `RenderPage` replaces the tiles, then icons load; the tabs and focus stay |
| Tile focused | `SetFocusedItem` | none |

Each load has a generation number from `BeginLoad`, and a result from an older load is dropped. `View` identifies the tiles on screen. Icon loading stops, and queued focus requests are dropped, as soon as it changes. Only the current page's icons are loaded.

### Pages

With two or more pages, a tab for each one sits in the bottom row, in config order. Names wider than 110px are trimmed; the tooltip and screen-reader name have the full text. If the tabs don't fit beside the edit button, they scroll sideways. A tab that gets focus, other than from a mouse or touch press, is scrolled fully into view, including its focus border. The widget does this itself (`FocusNavigator.ScrollToShow`), because XAML's own scrolling on focus can stop before the end of a tab.

- A newly opened widget shows the default page.
- While the widget stays open, it remembers the page last picked, including when it is hidden, reloaded or disconnected. This is not saved to disk.
- If that page is deleted, the default page is shown.
- An empty page shows a message, and the tabs stay.

### Performance

- Switching page or reloading creates one button for each item on that page. Resizing only moves them. [Placement has a time budget](ARCHITECTURE.md#tile-layout), and drawing a page does no file or IPC work.
- Icons load for the current page only: one at a time for apps, and beside them up to four at a time for URLs without a custom icon, so a slow website doesn't hold up the others. When the tiles are replaced, the requests already sent finish, and their results are dropped.
- Icons that have loaded are kept while the widget is open and shown at once when the tiles are replaced. A reload requests those of the current page again, because they can have changed. Switching page only requests missing ones. The companion answers EXE icons and favicons from its [icon cache](CONFIG.md#icon-resolution).

### Layout log

`WidgetDiagnostics.Describe` writes a `widget-layout` line to `companion.log` after each load and page switch, and when a resize changes the number of columns:

```
widget-layout: load status=Ready schema=2 pages=3 page=games items=12 columns=3 rows=5 narrowed=1
widget-layout: load status=InvalidConfig rejected: layout.cellSize must be from 48 to 120, but is 500
```

`narrowed` counts tiles that are wider than the visible columns. A rejected config logs up to five broken layout or span rules, built only from setting names and numbers. Other errors are not described in the log, because their text can contain a name or path; the widget shows the full message. Item names, paths and arguments are never part of these lines.

### Tile positions

Tiles use the `X`, `Y`, `Width` and `Height` of each `TilePlacement` from `GridLayout` (see [Tile Layout](ARCHITECTURE.md#tile-layout)). These already include the outer padding and centering, so the page adds none of its own. The canvas is `ContentHeight` tall, which drives scrolling.

---

## Tile Template

Each tile is a `Button` with `TileStyle`, so mouse, touch, keyboard, controller and screen readers all activate it through `Click`. Its content is a `LaunchItem` shown by `TileContentTemplate`.

```
Grid "TileRoot" (CompositeTransform for the press scale)
  Border                    -- TileBackground, CornerRadius=8
  Border "FocusFill"        -- hover color, shown while focused
  Border "HoverFill"        -- hover color
  Border "PressedFill"      -- pressed color
  Border "FocusBorder"      -- 2px TileFocusBorder
  Border "SuccessOverlay"   -- launch feedback
  Border "FailureOverlay"   -- launch feedback
  Border "FailureBorder"    -- 2px FailureBorderBrush after a failed launch
  ContentPresenter
    StackPanel (Image, TextBlock)
```

`TileMetrics.Measure` in `LaunchDeck.Shared` arranges the icon and label for the tile's size on screen. With the default 80px cells:

| Tile | Arrangement | Icon | Label |
|------|-------------|------|-------|
| 1x1, 1x2 | Label below icon | 36px | 12px, 1 line |
| 2x1 | Label beside icon | 36px | 12px, up to 2 lines |
| 2x2 | Label below icon | 75px | 14px, up to 2 lines |

- The label goes beside the icon when the tile is at least twice as wide as it is tall.
- The icon is 45% of the shorter side, or less if a small cell would otherwise cut off the label.
- Tiles whose shorter side is 140px or more use the larger label.
- Labels that don't fit end in an ellipsis.
- When `layout.showLabels` is false, the icon is 60% of the shorter side and centered. The name is still exposed to screen readers.

---

## Interactive States

### Hover

The button's `PointerOver` visual state fades in `HoverFill` (`#383838`) over 150ms, and `Normal` fades it out.

### Pressed

The `Pressed` visual state fades in `PressedFill` (`#252525`) and scales the tile to 0.95 over 100ms. It applies to pointer, keyboard and controller presses.

The states animate the opacity of layers inside each tile rather than a brush, because the brushes are shared by every tile.

### Launch and Dismiss

On `Click`, the widget launches the target app and dismisses the Game Bar overlay:

1. With `focusLaunchedApps` on, which is the default, the companion launches every item through the `launch` IPC action and then brings the app to the front when it can identify its window. The widget sends a correlation ID and a short focus delay, so Game Bar can finish closing first.
2. With `focusLaunchedApps` off, URL items and EXE items without arguments go to `XboxGameBarWidget.LaunchUriAsync`, so Game Bar closes itself. `LaunchRoute.PrefersGameBar` makes this choice.
3. The companion launches Store items and EXE items with arguments in both cases, because Game Bar cannot. It also launches an item when `LaunchUriAsync` returns `false` or throws, or when there is no widget object. The log has the result of `LaunchUriAsync`.
4. After a successful companion launch, the widget is minimized when it is not pinned. The next time Game Bar opens, the widget restores itself. A widget that the user minimized stays minimized.
5. When the widget is pinned, no overlay dismissal occurs — the widget stays visible.

### Click Feedback

After the launch completes, the tile goes to the `LaunchSucceeded` or `LaunchFailed` visual state, which shows `SuccessOverlay` or `FailureOverlay` and fades it out over 400ms.

A failed launch also keeps `FailureBorder` on the tile, and `MessageBar` below the tiles says what failed and why. Both stay until the next launch, page switch or save, or until the gear button is pressed or the widget is hidden. Screen readers announce the message. The same bar says when the editor could not be opened.

If the companion is still starting, for example just after the widget was suspended, the launch or the editor waits for it for up to 8 seconds, and the progress ring shows. Repeated presses are ignored during that time. Nothing opens if the widget was hidden or suspended before the companion was ready.

Note: In overlay mode, the feedback animation may not be visible since `LaunchUriAsync` dismisses Game Bar immediately.

### Controller / Keyboard Focus

Tiles are focusable for gamepad and keyboard navigation:

- A 2px `FocusBorder` (`#60FFFFFF`) and the hover color show on the focused tile. System focus visuals are disabled.
- `WidgetState.FocusedItemId` remembers the focused tile on each page by item ID, while the widget is open. If the item is removed, the one that took its place in the list is used, or the last one.
- The Tab key stops once in the tiles, at the remembered tile, and once in the page tabs, at the current page.
- Focus is requested on activation, and after a reload that replaced the focused tile or tab. `FocusNavigator.Restore` picks the same place or the closest one that still exists. The request is skipped if the widget is hidden or pinned, if the tiles have been replaced again, or if a launch starts first.

Arrow keys, the D-pad and the left stick are handled in `OnPreviewKeyDown`, which asks `FocusNavigator.Move` in `LaunchDeck.Shared` where to go:

- **Between tiles**, the nearest tile in that direction on screen wins, whatever its place in the list. Tiles sharing a row or column with the current one come first, then the one whose top or left edge lines up best. Left and Right never change rows. Up and Down can also move diagonally, so tiles beside a hole stay reachable.
- **Down** from the lowest tiles goes to the current page's tab, or to the edit button when there is one page.
- **Left and Right** in the bottom row move through the tabs and then the edit button. A tab opens its page only when activated.
- **Up** from the bottom row returns to the page's remembered tile.
- All tile colors are XAML resources, with no hardcoded values in code-behind.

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
| Position            | Own row below the tiles, 8px from the right  |
| ToolTip             | "Edit configuration"                         |

**Behavior** (`OnEditClick`):
1. Further presses are ignored until step 2 is done. The button is not disabled, because that would take the focus away from it.
2. Sends the `open-editor` IPC action to the companion, which opens the WPF config editor window.
3. If that fails, `MessageBar` says so and the tiles stay.

---

## Config Editor

The config editor (`EditorWindow`) is a WPF window with a live preview, tabs for the pages above it, and a side panel. The preview uses the same `GridLayout` placements and `TileMetrics` sizes as the widget, so a tile looks and sits the same in both.

### Architecture

- **EditorModel** — the config being edited, the current page and the selected item ID. Has no UI types, and makes every change.
- **EditorViewModel** — shows the model. Every command changes the model and then calls `Refresh`, which updates the pages, tiles and commands. Tiles and pages keep their view models, matched by ID, so selection and loaded icons survive a reflow.
- **TileViewModel** — one tile, and the panel's fields while it is selected. Edits are sent to the model by item ID, so an edit can only reach the item it was typed for.
- **PageViewModel** — one page tab. Shares renaming in place with tiles through `RenamableViewModel`.
- **TileIconLoader**, **IconSource** — icon loading, see [Editor Icons](#editor-icons).
- **ControlStyles.xaml** — dark Windows 11 styles for the standard controls, merged by EditorTheme. WPF only has these itself in .NET 9 and later. A control type without a style here looks like Windows 7, so add one when the editor starts to use a new type
- **EditorTheme.xaml** — shared resource dictionary with all colors, brushes, and styles (merged by both editor and picker windows)

- **EditorHistory** — undo and redo, see [Undo](#undo).

The window's code-behind only follows the mouse and keyboard and opens dialogs. The view model decides what a drag, resize or shortcut does, so that can be tested without a window.

### Layout

- **Header**: the "+ Add item" menu (EXE Application / URL / Store App), undo, redo, the settings and "Save".
- **Page tabs**: like the widget's. Selecting one shows the page in the preview. A long row of tabs scrolls sideways.
- **Preview**: the current page as the widget draws it. Click a tile to select it, or the background to select nothing. An empty page says so.
- **Panel** (right): the selected item's fields, or the [settings](#pages-and-settings) when they are open.

The window opens at 960x640, or smaller if the screen has less room. It can shrink to 440x320, and to less on a smaller screen.

**Narrow windows.** Below 800 pixels (`EditorViewModel.SideBySideWidth`), which includes most handhelds at a high display scaling, the preview and the panel don't fit next to each other, so only one is shown. Selecting a tile keeps the preview, so that the tile can still be moved and resized. A bar under it has buttons to edit, move or delete the tile, and keeps its space while nothing is selected so that the tiles stay where they are. "Edit" and the settings button show the panel instead of the preview, and so does adding an item. The close button or Escape goes back, and so does anything that removes the item from the page, such as deleting it or undo. The view model decides what is shown (`ShowsPreview`, `ShowsPanel`, `ShowsItemBar`).

Buttons and settings are at least 40 pixels high, and fields and the Browse buttons beside them 36, so that they can be used with a finger.

### Item Panel

- The item's type as the title, then Name, Path (with Browse for EXE and Store) and Size. Changes show in the preview as you type.
- Browse for EXE opens a file picker. Browse for Store opens the Store App Picker and fills in both Name and Path.
- Problems that would stop the item from launching are listed at the top.
- Size offers 1 × 1, 2 × 1 and 2 × 2. None is marked when the tile has another size.
- Buttons move the item earlier or later in its page, to the end of another page, or delete it.
- "More options" has Arguments (EXE only) and Custom icon (with Browse).
- Adding an item puts it at the end of the page and selects it.

A path pasted with quotes around it, as File Explorer's "Copy as path" gives it, loses them.

Nothing is written to disk until "Save", which is off while there is nothing to save. If another program changed the file since the editor read or wrote it, "Save" asks before replacing it.

### Pages and Settings

Pages are managed from the menu that the "Page options" button (⋯) and a right-click on a tab open. "+" adds a page.

| Action | Mouse | Keyboard on a tab |
|--------|-------|----------|
| Rename | Double-click, or the menu | F2 |
| Move earlier / later | Menu | Ctrl+Left or Up / Ctrl+Right or Down |
| Delete | Menu | Delete |
| Duplicate, open first | Menu | Menu key |

- A new page is added at the end, and its name can be typed right away. A copy goes after the original, and it and its items get new IDs.
- There is always at least one page. Deleting a page that has items or that opens first asks for confirmation. The next page, or the previous one at the end, is then shown, and also opens first if the deleted page did.
- "Open this page first" sets `defaultPageId`. It is turned off by choosing another page. That page's tab has a home icon.

The gear button opens the settings in the panel. They apply to every page and change `layout`, and the preview follows at once. They only offer the ranges in [Config](CONFIG.md).

- **Preview width** previews the widget at its smallest, default or largest width (300, 400 or 600 pixels) and shows how many columns fit. The choice is not saved.
- **Maximum columns** sets `maxColumns`. Choosing fewer narrows wider tiles on every page to that many columns, because the config does not allow wider ones. Undo restores them, but choosing more columns again does not.
- **Tile size**, **Space between tiles** and **Show names on tiles** set `cellSize`, `gap` and `showLabels`. One drag of a slider is one undo step.
- **Bring launched apps to the front** sets the top-level `focusLaunchedApps` option, which is on by default.

`layout.padding` can only be changed in the file.

### Moving, Resizing and Renaming

Every mouse action has a keyboard shortcut. The shortcuts work while a tile has focus. Tab moves the focus to a tile without selecting it, and the first arrow key or shortcut then selects it. The same commands, apart from resizing by one cell, are in the tile's right-click menu.

| Action | Mouse | Keyboard |
|--------|-------|----------|
| Select | Click | Arrow keys |
| Select nothing | Click the background | Escape |
| Rename on the tile | Double-click | F2 |
| Move earlier / later | Drag | Ctrl+Left or Up / Ctrl+Right or Down |
| Change size | Drag the handle on the selected tile's corner | Shift+arrow, one cell at a time |
| Move to the end of another page | Drag onto its tab | Right-click menu or panel |
| Delete | Right-click menu | Delete |
| Undo / redo | Header buttons | Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z |
| Close the settings, or go back to the preview in a narrow window | Close button | Escape |
| Save | "Save" | Ctrl+S |

**Touch.** A swipe over the preview scrolls it, also when it starts on a tile. Holding a tile for 0.4 seconds picks it up: it is outlined, and can then be dragged like with the mouse. Lifting the finger without moving opens the tile's right-click menu instead. `OnHeld` stops the scrolling and follows the finger itself, because Windows only passes a touch on as the mouse once it is over. The resize handle and the sliders can be dragged at once: `OnTouchDown` keeps the pane around them from taking the finger to scroll. For this, the companion's project file turns on WPF's pointer-based touch input: the older one does not start in a companion launched by the widget, and touch would then only act as a mouse.

**On-screen keyboard.** Windows' touch keyboard lies over the lower part of the screen. `OnScreenKeyboard` follows where it is, and the editor's content then ends above it, with the focused field scrolled into view. When less than 320 pixels are left, the header is hidden until the keyboard closes. A window too low on the screen to show a field above the keyboard moves up. A floating keyboard doesn't change anything.

**Controller.** `Gamepad` reads XInput controllers while the editor or one of its dialogs is in front. WPF has no controller support, so the editor moves the focus itself, to the nearest control in the direction pressed (`SpatialFocus`), and otherwise presses the key that does the same. That also works in menus and in Windows' file dialog.

| Button | Action |
|--------|--------|
| Direction buttons, left stick | Move to the next tile, page tab or control, change a slider, or move in a menu or in text |
| A | Press the button, open the menu or list, edit the tile, or show the on-screen keyboard for a field |
| B | Back, like Escape. From a field, back to the tile |
| X | Open the menu of the tile or page |
| Left / right shoulder | Previous / next page. In a file dialog, the right one goes to its next part |
| Menu | Save |
| View | Close the editor |

While the on-screen keyboard is open, the controller only controls the keyboard, which newer versions of Windows support. B closes it. A button that was already held when the editor came to the front does nothing until it is released.

The shortcuts are also shown in the right-click menus and in the tooltips of the buttons, with the key names of the user's language.

**Dragging.** The other tiles move to where they would end up, and the dragged tile's faded copy marks its new place. A small tile can fill an earlier hole, so that place can be before the pointer. The preview scrolls when the pointer is near its edge. Dropping on the tab of another page moves the tile to the end of that page, with everything about it unchanged. The current page stays open. Pressing Escape, dropping anywhere else, losing the mouse to another window or switching pages cancels the drag. The change is made with `LayoutEditor`, the same as with the keyboard.

**Resizing.** The handle snaps to whole cells, up to the visible columns and 4 rows, and shows the result while dragging. Sizes that the config does not allow are rejected.

**Renaming.** This also applies to pages. Enter or clicking elsewhere keeps the new name, and Escape restores the old one. Spaces around the name are removed, and a blank name is ignored. Two items or two pages can have the same name.

**Suggested names.** As a path is typed or chosen, the editor suggests the URL's host without `www.`, the Store app's name, or the EXE's file name. An EXE chosen with Browse uses the description inside the file if it has one. The suggestion replaces a blank name or one that the editor chose itself, in the same undo step as the path. If you chose the name, a button under the path offers the suggestion instead.

### Undo

Undo covers every change to the config: items, pages and settings. It also returns to the page and item that changed. Typing in one field is one step. The last 100 steps are kept, each as a copy of the config's settings and text. Icons are never part of it. Undoing back to the last save means there is nothing to save.

### Editor Icons

Only icons on the current page are loaded, at most four local icons and four favicons at a time, so a slow network does not hold up local icons. Icons come from the same sources, in the same order, as the widget's, and a badge (EXE / URL / APP) stands in while there is none. When a path changes or the page is switched, the icon that was loading is canceled. A favicon lookup gives up after 10 seconds. Icon lookup waits 400 ms after an edit, so typing a URL does not request a favicon for each letter. Images larger than 256 pixels are scaled down while decoding.

### Accessibility

- Every control has a name for screen readers. A tile's includes its type and size, and a page's its item count and whether it opens first.
- Tab goes through the header, the page tabs, the preview, the bar under it in a narrow window, and the panel, in that order. Arrow keys move within the tabs and the tiles.
- The focus follows a tile or page that moves, and goes to an item that was just added. When a button turns itself off, such as "Move earlier" on the first tile, the focus goes to the selected tile or page.
- An item's problems and the column count are live regions, so changes to them are announced.
- In the dialogs, Enter chooses the highlighted button and Escape the one that changes nothing. In a long list of problems, the arrow and page keys scroll, and the question stays in view.

### Speed

Editing stays within these budgets, which automated tests check:

| Work | Size | Budget |
|------|------|--------|
| Typing, a drag step, moving to another page, a layout change, undo or a page switch, before drawing | 20 pages of 100 items | 50 ms |
| Reflowing and drawing the current page | 100 tiles | 250 ms |

Undo steps and icon loading never hold on to a tile that has left the screen.

### Unsaved Changes

Closing the editor with unsaved changes shows a themed confirmation dialog (Save / Don't Save / Cancel). Every change to an item, page or setting counts. Selecting items, switching pages and changing the previewed width do not. Saving clears the dirty flag. If a save fails, or the user declines "Save anyway?", the editor stays open with the changes.

If the existing config cannot be read, the editor starts empty and an error dialog shows why. Saving then keeps the unreadable file as `config.json.invalid`. If the file can't even be opened, for example because another program is using it, it can be fine. The editor then shows the reason and closes, so that the file can't be replaced with an empty config.

### Validation

On save, `EditorModel.Validate()` checks every page for empty names, empty paths, URLs without `http://`/`https://` scheme, and Store paths without `shell:AppsFolder\` prefix. If issues are found, a themed confirmation dialog shows them with a "Save anyway?" option. If the file cannot be written, an error dialog shows the reason and the existing config is unchanged.

### MessageDialog

A custom borderless WPF dialog (`MessageDialog`) replaces the Win32 `MessageBox` for all confirmations. It uses the same dark theme (`EditorTheme.xaml`) with rounded corners and supports four button layouts: Yes/No, OK/Cancel, OK-only, and a `YesNoCancel` layout that uses contextual labels ("Save" / "Don't Save" / "Cancel"). A long list of problems scrolls, in less height when the editor is small.

### Theme

All colors and styles are defined in `EditorTheme.xaml`:
- `PageBackground` (`#202020`), `CardBackground` (`#2D2D2D`), `CardBorder` (`#15FFFFFF`)
- `TextPrimary` (white), `TextSecondary` (`#99FFFFFF`), `TextTertiary` (`#80FFFFFF`)
- `TileBackground` (`#2D2D2D`) and `TileBackgroundHover` (`#383838`), as in the widget, and `TileSelection` (`#60CDFF`)
- Styles: `IconButton`, `FieldLabel`, `PageTitle`, `PanelTitle`, `PageTab`, `PreviewTile`, `TileCanvas`

## Store App Picker

The editor includes a "Select Store App" picker dialog (`StoreAppPickerWindow`) for browsing installed Store/UWP apps.

- Opened via the Browse button in the panel when a Store App item is selected
- Lists every app that a package shows in the Start menu, using `PackageManager.FindPackagesForUser` and the package manifests. A package with several apps has one entry for each, with its own name and icon
- Uses `ListView` with `VirtualizingPanel.ScrollUnit="Pixel"` for smooth scrolling
- Touch support via `ScrollViewer.PanningMode="VerticalOnly"` and larger touch targets (`Padding="8,6"`)
- Keyboard navigation with `KeyboardNavigation.DirectionalNavigation="Contained"`
- Each entry shows a 32x32 icon (from the package manifest) and app name
- Search box filters by app name (case-insensitive substring match). When nothing matches, the list says so
- Selection via double-click or OK button
- Selected app fills in the item's Name and Path (`shell:AppsFolder\{AUMID}`)
- Uses the same `EditorTheme.xaml` for consistent visuals

---

## Empty and Error States

`EmptyStateScroller` is shown when there are no tiles to display. It is centered both vertically and horizontally with `Spacing="8"` and `Padding="16"`. A long message scrolls, also with Up and Down while the gear button has focus. Screen readers announce it when it changes.

### EmptyStateTitle

- `FontSize="14"`, `FontWeight="SemiBold"`, centered, `TextWrapping="Wrap"`.

### EmptyStateMessage

- `FontSize="12"`, centered, `TextWrapping="Wrap"`.
- `Foreground="#C5FFFFFF"` (secondary/muted text, 77% white).

### Trigger Conditions

`Render` shows it instead of the tiles for these `WidgetState.Status` values:

| Status | Cause | Title | Message |
|--------|-------|-------|---------|
| `NoItems` | No config file, or the only page has 0 items | "No apps configured" | "Click the gear button to add apps" |
| `EmptyPage` | The current page has 0 items and there are other pages | "No apps on this page" | "Click the gear button to add apps" |
| `InvalidConfig` | Parse or validation error | "Invalid config file" | "The config file has a problem:\n{error}" |
| `LoadError` | Companion not connected, or another load failure | "Load error" | The error |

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

With the default layout settings, the widget shows 4 columns at its default 400px width and 3 at the 300px minimum. Two columns of the largest allowed cells also fit 300px, so tiles are never cut off horizontally.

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
- **`widget.VisibleChanged`** — fired when the Game Bar overlay is shown or hidden. Only reloads when it is shown. Catches saves that were missed while the widget was suspended. When the widget is hidden instead, it closes any open tooltip, because Game Bar would leave it on the desktop.

These subscriptions are registered in `Start()` (guarded by `_eventsSubscribed`), which runs when the page loads and when the app resumes. `VisibleChanged` is registered before the first load, so tooltips also close while it runs, but it only reloads once the others are registered.

### Suspending and Resuming

`OnSuspending` cancels the page's work, unsubscribes from its events and drops the companion connection. It keeps the widget, because Game Bar goes on with the same one after the app resumes. `OnResuming` then calls the page's `Start()`, which reconnects, reloads the config and subscribes again.

---

## LaunchItem Model

**File**: `LaunchDeck.Widget\Models\LaunchItem.cs`

Implements `INotifyPropertyChanged` for data binding.

| Property       | Type           | Binding     | Description                                     |
|----------------|----------------|-------------|-------------------------------------------------|
| `Id`           | `string`       | --          | Item ID from the config, used to track focus     |
| `Name`         | `string`       | `x:Bind`    | Display label shown under the icon               |
| `Type`         | `string`       | --          | Item type: `"exe"`, `"url"`, or `"store"`        |
| `Path`         | `string`       | --          | Launch target (file path, URL, or store URI)     |
| `Args`         | `string?`      | --          | Optional command-line arguments (EXE only)       |
| `CustomIconPath` | `string?`    | --          | Optional user-specified icon file path           |
| `Metrics`      | `TileMetrics`  | `OneWay`    | Icon and label arrangement; updated on resize    |
| `IconSource`   | `BitmapImage?` | `OneWay`    | Resolved icon for display; raises PropertyChanged |

`IconSource` and `Metrics` raise change notifications, because icons load after the tile is shown and the arrangement changes on resize. The other properties are fixed when the tile is created.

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

---

## File Reference

| File                                         | Role                                   |
|----------------------------------------------|-----------------------------------------|
| `LaunchDeck.Widget\LaunchDeckWidget.xaml`       | XAML layout, resources, data templates   |
| `LaunchDeck.Widget\LaunchDeckWidget.xaml.cs`    | Code-behind: loading, events, feedback   |
| `LaunchDeck.Widget\App.xaml`                   | Application theme (`RequestedTheme=Dark`)|
| `LaunchDeck.Widget\App.xaml.cs`                | Activation, App Service, lifecycle       |
| `LaunchDeck.Shared\WidgetState.cs`            | What the widget shows: status, page, layout, focus |
| `LaunchDeck.Shared\FocusNavigator.cs`         | Arrow-key and controller navigation, focus after a redraw |
| `LaunchDeck.Shared\LaunchRoute.cs`            | Whether Game Bar or the companion launches an item |
| `LaunchDeck.Shared\WidgetDiagnostics.cs`      | Layout description for the log |
| `LaunchDeck.Shared\WidgetOpacity.cs`          | Background alpha from the opacity Game Bar asks for |
| `LaunchDeck.Shared\TileMetrics.cs`            | Icon and label arrangement per tile size |
| `LaunchDeck.Widget\Models\LaunchItem.cs`       | Tile data model with INotifyPropertyChanged |
| `LaunchDeck.Package\Package.appxmanifest`      | Widget registration, window sizing       |

## See Also

- [Architecture](ARCHITECTURE.md) -- system overview and UWP sandbox constraints that shape the UI
- [Configuration](CONFIG.md) -- config schema that drives what tiles are displayed in the grid
- [IPC Protocol](IPC.md) -- message protocol used when tile clicks trigger app launches
