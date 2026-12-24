# LaunchDeck 1.2.1

Three fixes for the new editor and the page tabs in 1.2.0. What came with that version is in the [1.2.0 release notes](https://github.com/Tien-Lam/LaunchDeck/releases/tag/v1.2.0).

## Fixed

- The editor opens completely on the screen at high display scaling, such as 250% or 300%. Before, parts of it could be outside the screen.
- Swiping over the editor's preview with a finger scrolls it. Before, a swipe moved tiles instead. Tiles can therefore no longer be dragged with a finger: hold a tile to open its menu, which moves, resizes and deletes it.
- Moving through many page tabs with the keyboard scrolls each tab completely into view.

## Updating from version 1.1.6 or earlier

LaunchDeck reads your current config without changing it, and shows it as one page. The file is rewritten in the new format the first time you save in the editor, and the old one is kept as `config.json.bak` until the next save.

Version 1.1.6 and earlier cannot read the new format. If you may want to go back, copy `config.json` somewhere safe before your first save, and follow the steps for [going back](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#going-back-to-version-116-or-earlier). Version 1.2.0 uses the same format as this one. See also [where the files are](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#private-copy-for-the-installed-app) and [how to recover](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#saving-backup-and-recovery).

## Known limitations

- On our test PC, Game Bar closes when the PC goes to sleep, and the widget closes with it. Open Game Bar again to get it back. With the LaunchDeck widget loaded, Windows also recorded there that Game Bar stopped responding, about 10 seconds into the sleep. The cause is not known yet ([#125](https://github.com/Tien-Lam/LaunchDeck/issues/125)).
- Programs that only start another app, such as `calc.exe`, open behind Game Bar. Add the app as a Store item instead.
- With "Focus launched apps" off, Store apps open behind Game Bar.
- Updating from version 1.1.6 or earlier while LaunchDeck is running takes about 30 seconds longer, because the old version closes slowly ([#103](https://github.com/Tien-Lam/LaunchDeck/issues/103)).

The fixes were checked in test builds on one x64 PC with a preview build of Windows 11: the editor's size at 250% and 300% scaling, touch with input simulated by Windows, and the page tabs with the keyboard. Not tested by hand: controllers, a real finger or pen, ARM64 PCs, what screen readers say, and whether the touch keyboard opens when you tap a text field in the editor.

## Install or update

**Recommended:** Install from the [Microsoft Store](https://apps.microsoft.com/detail/9PJHCMMVQ6HK) for automatic updates.

**Sideload:** Download the zip for your architecture, extract it, and right-click `Install.ps1` → **Run with PowerShell** (as Administrator). The script installs a developer certificate and the MSIX package. To update, save any changes in the editor first, because the script closes LaunchDeck. If Game Bar then shows an error in the widget, select **Restart** in it.

**Uninstall:** Right-click `Uninstall.ps1` → **Run with PowerShell** (as Administrator). This deletes your config, so copy it first if you want to keep it.

**Requirements:** Windows 10 19041 or later with Xbox Game Bar, x64 or ARM64 to match the zip, and administrator access for the certificate.

What was checked for this release is recorded in [#126](https://github.com/Tien-Lam/LaunchDeck/issues/126).
