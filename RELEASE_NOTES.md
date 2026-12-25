# LaunchDeck 1.3.0

A much smaller app that uses less memory, and a simpler editor that fits small screens and works with touch and a controller.

## New

- **Much smaller:** the download is about 1.7 MB instead of 86 MB. LaunchDeck now uses the .NET Framework that is part of Windows, so there is nothing extra to install.
- **Less memory, faster start:** on our test PC, the background process used 25 MB after the editor had been used, instead of 126 MB. The editor also opened faster. It now runs in its own process, which ends when you close it.
- **Simpler editor:** page tabs above the preview replace the page list, and one side panel shows the selected tile. Arguments and the custom icon are behind **More options**, and the layout settings are behind the gear button.
- **Small screens:** the editor window can be much smaller. When it is narrow, it shows either the preview or the panel, with buttons to edit, move or delete the selected tile.
- **Touch:** hold a tile, then drag it, also onto another page's tab. Hold it without moving to open its menu. A swipe still scrolls. The editor makes room for Windows' on-screen keyboard.
- **Controller:** the editor can be used with an Xbox-compatible (XInput) controller. The direction buttons or left stick move the focus, A selects, B goes back, X opens the menu, the shoulder buttons switch pages, Menu saves and View closes the editor.

## Changed

- The editor's buttons and fields no longer follow Windows' high contrast colors.
- After you change the Windows accent color, an open editor shows the new color the next time you open it.

## Updating from version 1.1.6 or earlier

LaunchDeck reads your current config without changing it, and shows it as one page. The file is rewritten in the new format the first time you save in the editor, and the old one is kept as `config.json.bak` until the next save.

Version 1.1.6 and earlier cannot read the new format. If you may want to go back, copy `config.json` somewhere safe before your first save, and follow the steps for [going back](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#going-back-to-version-116-or-earlier). Versions 1.2.0 and 1.2.1 use the same format as this one. See also [where the files are](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#private-copy-for-the-installed-app) and [how to recover](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#saving-backup-and-recovery).

## Known limitations

- When the PC goes to sleep, Game Bar can close, and the widget closes with it. Open Game Bar again to get it back. This also happens to Game Bar without LaunchDeck ([#125](https://github.com/Tien-Lam/LaunchDeck/issues/125)).
- Programs that only start another app, such as `calc.exe`, open behind Game Bar. Add the app as a Store item instead.
- With "Focus launched apps" off, Store apps open behind Game Bar.
- Updating from version 1.1.6 or earlier while LaunchDeck is running takes about 30 seconds longer, because the old version closes slowly ([#103](https://github.com/Tien-Lam/LaunchDeck/issues/103)).
- Once in our tests, the first click on **Browse** for a Store app did nothing. Clicking again worked.

The new version was checked in a test build on one x64 PC with a preview build of Windows 11, with mouse and keyboard, and with touch input simulated by Windows. Not tested by hand: controllers, a real finger or pen, whether the on-screen keyboard opens when you tap a text field in the editor, ARM64 PCs, and what screen readers say.

## Install or update

**Recommended:** Install from the [Microsoft Store](https://apps.microsoft.com/detail/9PJHCMMVQ6HK) for automatic updates.

**Sideload:** Download the zip for your architecture, extract it, and right-click `Install.ps1` → **Run with PowerShell** (as Administrator). The script installs a developer certificate and the MSIX package. To update, save any changes in the editor first, because the script closes LaunchDeck. If Game Bar then shows an error in the widget, select **Restart** in it.

**Uninstall:** Right-click `Uninstall.ps1` → **Run with PowerShell** (as Administrator). This deletes your config, so copy it first if you want to keep it.

**Requirements:** Windows 10 19041 or later with Xbox Game Bar, x64 or ARM64 to match the zip, and administrator access for the certificate.

What was checked for this release is recorded in [#137](https://github.com/Tien-Lam/LaunchDeck/issues/137).
