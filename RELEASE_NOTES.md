# LaunchDeck 1.2.0

Arrange your launcher the way you want it, with pages, larger tiles and a new editor that shows the result as you work.

## New

- **Pages.** Group your apps and switch between them with tabs in the widget. You choose which page opens first.
- **Tile sizes.** Make a tile up to several cells wide and high. The grid adapts to the widget's width.
- **New editor.** Drag tiles to move, resize or put them on another page, rename them in place, and undo any change. The preview uses the same layout as the widget. Everything also works from the keyboard.
- **Layout settings.** Choose the number of columns, the tile size, the space between tiles, and whether names are shown.
- **Safer saves.** Each save keeps your previous config as a backup, and a failed save leaves your config as it was.

## Fixed

- Store apps now open when "Focus launched apps" is off.
- The pinned widget now follows the transparency set in Game Bar. It was almost fully see-through before.
- Tooltips no longer stay on the desktop after Game Bar closes.

## Your existing config

LaunchDeck reads your current config without changing it, and shows it as one page. The file is rewritten in the new format the first time you save in the editor, and the old one is kept as `config.json.bak` until the next save.

Version 1.1.6 and earlier cannot read the new format. If you may want to go back, copy `config.json` somewhere safe before your first save, and follow the steps for [going back](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#going-back-to-version-116-or-earlier). See also [where the files are](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#private-copy-for-the-installed-app) and [how to recover](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#saving-backup-and-recovery).

## Known limitations

- Programs that only start another app, such as `calc.exe`, open behind Game Bar. Add the app as a Store item instead.
- With "Focus launched apps" off, Store apps open behind Game Bar.
- While the LaunchDeck editor is open, Store apps can open behind it ([#110](https://github.com/Tien-Lam/LaunchDeck/issues/110)).
- Notepad sometimes opens behind Game Bar ([#104](https://github.com/Tien-Lam/LaunchDeck/issues/104)).
- After some launches, the widget is minimized the next time you open Game Bar. Select LaunchDeck in the bar to show it ([#100](https://github.com/Tien-Lam/LaunchDeck/issues/100)).
- Updating while LaunchDeck is running takes about 30 seconds longer than it should ([#103](https://github.com/Tien-Lam/LaunchDeck/issues/103)).

Tested by hand on one x64 Windows 11 PC at 200% scaling in English. Touch, controllers, ARM64 PCs, widgets other than 400 pixels wide, other scaling levels, other languages, what screen readers say, and using the widget after the PC sleeps ([#95](https://github.com/Tien-Lam/LaunchDeck/issues/95)) were not tested by hand. Automated tests cover the layout at 300, 400 and 600 pixels, and that every language has every text.

## Install or update

**Recommended:** Install from the [Microsoft Store](https://apps.microsoft.com/detail/9PJHCMMVQ6HK) for automatic updates.

**Sideload:** Download the zip for your architecture, extract it, and right-click `Install.ps1` → **Run with PowerShell** (as Administrator). The script installs a developer certificate and the MSIX package. To update, save any changes in the editor first, because the script closes LaunchDeck. If Game Bar then shows an error in the widget, select **Restart** in it.

**Uninstall:** Right-click `Uninstall.ps1` → **Run with PowerShell** (as Administrator). This deletes your config, so copy it first if you want to keep it.

**Requirements:** Windows 10 19041 or later with Xbox Game Bar, x64 or ARM64 to match the zip, and administrator access for the certificate.

What was checked for this release is recorded in [#16](https://github.com/Tien-Lam/LaunchDeck/issues/16).
