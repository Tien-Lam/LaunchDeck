# LaunchDeck 1.3.1

Fixes for launching, icons, saving and the Store app picker. The much smaller download and the simpler editor came with 1.3.0, see the [1.3.0 release notes](https://github.com/Tien-Lam/LaunchDeck/releases/tag/v1.3.0).

## Fixed in the widget

- A tile that you press while LaunchDeck is still starting launches once it is ready. Before, it could fail.
- Programs start in their own folder, so programs that look for their files there find them.
- When something can't be opened, the widget says why below the tiles.
- A website that doesn't answer no longer holds up the other icons, and icons stay visible while the widget reloads.
- A config file that another program has open is no longer called invalid, and a long list of config problems can be scrolled.

## Fixed in the editor

- **Save** is only on when there is something to save, so the backup is no longer replaced with a copy of the same config.
- The editor asks before it replaces a config that another program has changed.
- The Store app picker lists every app that a package shows in the Start menu, with its own name and icon. Before, it only listed the first one.
- File dialogs open in front of the editor.
- Paths pasted with quotes, for example from "Copy as path", work. `.jpeg` images can be chosen as icons.
- A name that you are typing is kept when you switch pages with a controller's shoulder buttons.
- Three settings have clearer names: **Preview width**, **Maximum columns** and **Bring launched apps to the front**.

## Privacy

- The [privacy policy](https://github.com/Tien-Lam/LaunchDeck/blob/main/PRIVACY.md) said that LaunchDeck makes no network requests. That was wrong: it gets website icons from Google's favicon service, which receives the website's host name, such as `example.com`. The policy now describes this.
- Icons are no longer looked up for IP addresses and private names, such as names without a dot or ending in `.local`.
- New log entries leave out the folders of launched programs and most of each web address. Entries from earlier versions can still be in `companion.log`, so check it before you share it.

## Updating from version 1.1.6 or earlier

LaunchDeck reads your current config without changing it, and shows it as one page. The file is rewritten in the new format the first time you save in the editor, and the old one is kept as `config.json.bak` until the next save.

Version 1.1.6 and earlier cannot read the new format. If you may want to go back, copy `config.json` somewhere safe before your first save, and follow the steps for [going back](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#going-back-to-version-116-or-earlier). Versions 1.2.0 to 1.3.0 use the same format as this one. See also [where the files are](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#private-copy-for-the-installed-app) and [how to recover](https://github.com/Tien-Lam/LaunchDeck/blob/main/docs/CONFIG.md#saving-backup-and-recovery).

## Known limitations

- When the PC goes to sleep, Game Bar can close, and the widget closes with it. Open Game Bar again to get it back. This also happens to Game Bar without LaunchDeck ([#125](https://github.com/Tien-Lam/LaunchDeck/issues/125)).
- Programs that only start another app, such as `calc.exe`, open behind Game Bar. Add the app as a Store item instead.
- With "Bring launched apps to the front" off, Store apps open behind Game Bar.
- Updating from version 1.1.6 or earlier while LaunchDeck is running takes about 30 seconds longer, because the old version closes slowly ([#103](https://github.com/Tien-Lam/LaunchDeck/issues/103)).
- The widget and the editor don't follow Windows' high contrast setting, and don't fully support its text size setting ([#143](https://github.com/Tien-Lam/LaunchDeck/issues/143)).
- In our tests with remote-controlled input, the widget twice ignored clicks until its title bar was clicked. The test tool is the likely cause. If you see this with a real mouse, please [report it](https://github.com/Tien-Lam/LaunchDeck/issues).

This version was checked in a test build on one x64 PC with a preview build of Windows 11, with remote-controlled mouse and keyboard input. Not tested by hand: controllers, a real finger or pen, whether the on-screen keyboard opens when you tap a text field in the editor, ARM64 PCs, and what screen readers say. These fixes were not tried in the installed app either: launching right after the widget wakes from suspension, a config file that another program has open or has changed, and several apps of one package in the Store app picker.

## Install or update

**Recommended:** Install from the [Microsoft Store](https://apps.microsoft.com/detail/9PJHCMMVQ6HK) for automatic updates.

**Sideload:** Download the zip for your architecture, extract it, and right-click `Install.ps1` → **Run with PowerShell** (as Administrator). The script installs a developer certificate and the MSIX package. To update, save any changes in the editor first, because the script closes LaunchDeck. If Game Bar then shows an error in the widget, select **Restart** in it.

**Uninstall:** Right-click `Uninstall.ps1` → **Run with PowerShell** (as Administrator). This deletes your config, so copy it first if you want to keep it.

**Requirements:** Windows 10 19041 or later with Xbox Game Bar, x64 or ARM64 to match the zip, and administrator access for the certificate.

What was checked for this release is recorded in [#146](https://github.com/Tien-Lam/LaunchDeck/issues/146).
