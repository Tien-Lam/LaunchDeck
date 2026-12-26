# LaunchDeck Privacy Policy

*Last updated: December 26, 2026*

## Overview

LaunchDeck is an Xbox Game Bar widget that launches applications and URLs from a configurable grid. It operates on your local device, except that it looks up the icons of websites that you add.

## Data Collection

LaunchDeck does **not** collect any personal information. It does not use analytics, telemetry, advertising, or tracking of any kind.

## Local Data

LaunchDeck stores your configuration (application shortcuts and layout preferences) in a local JSON file on your device. This data never leaves your computer, except for website addresses as described below. A log file on your device records errors and what was launched.

## Network Access

For each URL item, LaunchDeck requests the website's icon from Google's favicon service (`www.google.com/s2/favicons`). The request contains the host name of the website, such as `example.com`, but not the rest of the address. As with any request, Google also sees your IP address. While you type an address in the editor, the host name typed so far can be looked up too.

The icon is kept on your device and requested again after 7 days. Nothing is requested for IP addresses, for names without a dot, for names that end in a private domain such as `.local`, `.lan` or `.internal`, or for items that are not websites. LaunchDeck can't recognize other names that only exist on your network, and looks them up like any website. If you choose a custom icon for an item, its website is only looked up when that file can't be read. LaunchDeck makes no other network requests. Websites and apps that you launch can make their own.

## Third-Party Services

Google's favicon service, as described above, is the only third-party service that LaunchDeck uses. See [Google's privacy policy](https://policies.google.com/privacy).

## Contact

If you have questions about this privacy policy, you can open an issue on [GitHub](https://github.com/Tien-Lam/LaunchDeck).
