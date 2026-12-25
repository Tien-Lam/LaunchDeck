# LaunchDeck Deployment Guide

## Solution Structure

The solution (`LaunchDeck.sln`) contains five projects:

| Project | Type | Target | Purpose |
|---------|------|--------|---------|
| `LaunchDeck.Shared` | .NET Standard 2.0 class library | `netstandard2.0` | Config models, JSON serialization (System.Text.Json 8.0.5). Referenced by both Widget and Companion. |
| `LaunchDeck.Widget` | UWP XAML app | UAP (target 10.0.26100.0, min 10.0.19041.0) | Game Bar widget UI. Output type `AppContainerExe`. References Shared. |
| `LaunchDeck.Companion` | .NET Framework 4.8 WinExe | `net48` | Full-trust Win32 companion process. Uses WPF for editor windows and WindowsForms for file dialogs. References Shared. |
| `LaunchDeck.Tests` | .NET test project | `net48` | Unit tests for Shared and Companion logic. |
| `LaunchDeck.Package` | Windows Application Packaging (WAPPROJ) | MSIX | Packages Widget + Companion into a single MSIX bundle for deployment. |

### Project Dependencies

```
LaunchDeck.Package (WAPPROJ)
  +-- LaunchDeck.Widget (UWP, entry point)
  |     +-- LaunchDeck.Shared (.NET Standard 2.0)
  +-- LaunchDeck.Companion (.NET Framework 4.8, net48)
        +-- LaunchDeck.Shared (.NET Standard 2.0)
```

The WAPPROJ declares `LaunchDeck.Widget.csproj` as the `EntryPointProjectUniqueName`. Both Widget and Companion are listed as `ProjectReference` items in the WAPPROJ.

---

## Build Pipeline

### Non-UWP projects (Shared, Companion, Tests)

These use the .NET SDK and can be built from the command line on Windows:

```bash
dotnet build LaunchDeck.Shared/LaunchDeck.Shared.csproj
dotnet build LaunchDeck.Companion/LaunchDeck.Companion.csproj
dotnet test  LaunchDeck.Tests/
```

On macOS, manage .NET through mise. The Shared project builds normally:

```bash
mise x dotnet@10 -- dotnet build LaunchDeck.Shared/LaunchDeck.Shared.csproj
```

The Companion and Tests assemblies can cross-compile by passing
`-p:EnableWindowsTargeting=true`, but `dotnet test` cannot execute them on
macOS because they require .NET Framework, which only runs on Windows.

### Why the companion uses .NET Framework 4.8

.NET Framework 4.8 is part of Windows 10 2004 and later, so the package contains no runtime. With .NET 10, the
package was 86 MB, and an MSIX package cannot ask Windows to install .NET. To keep the package small:

- Check the size of new NuGet packages before using them in Companion or Shared. Their files are shipped.
- `Compatibility/` in the companion adds the newer language features and .NET members that the code uses. Add
  missing ones there, with the same name and result, instead of changing the code that calls them.
- `Path` throws on characters such as quotes. Use `PathText` for a path that the user may still be typing.

On ARM64, the widget is native. The companion is native from Windows 11 24H2, through `PreferNativeArm64`. Older
versions run it with Windows' x64 emulation.

### Full solution (requires Visual Studio / MSBuild)

The Widget project is a classic UWP project (not SDK-style) and requires MSBuild with the UWP workload. It cannot be built with `dotnet build`.

```bash
# In bash, use -p: instead of /p: to avoid shell path expansion
msbuild LaunchDeck.sln -p:Configuration=Debug -p:Platform=x64 /restore
msbuild LaunchDeck.sln -p:Configuration=Debug -p:Platform=ARM64 /restore
```

In PowerShell or Developer Command Prompt, `/p:` syntax works:

```powershell
msbuild LaunchDeck.sln /p:Configuration=Debug /p:Platform=x64 /restore
msbuild LaunchDeck.sln /p:Configuration=Debug /p:Platform=ARM64 /restore
```

The solution is configured for `Debug|x64`, `Release|x64`, `Debug|ARM64`, and
`Release|ARM64` platform configurations. The Shared project builds as `Any
CPU`; Widget, Companion, Tests, and Package build as the selected native
platform.

The manual workflow produces one signed single-platform artifact for the
selected input. A version release invokes the same workflow twice and publishes
separate `x64` and `ARM64` archives only after both builds succeed. It does not
combine the architectures into one MSIX bundle.

### Remote MSIX build from macOS or Linux

The manual `.github/workflows/build-msix.yml` GitHub Actions workflow provides
the complete Windows build without requiring a local Windows development
environment. The workflow:

1. Validates that `platform` is exactly `x64` or `ARM64` and `configuration` is
   exactly `Debug` or `Release`.
2. Runs the workflow-script tests.
3. Builds Shared, Companion, and Tests with warnings as errors, then runs xUnit
   on the Windows runner.
4. Creates an ephemeral development signing certificate.
5. Builds the full solution and a signed MSIX for the selected platform and
   configuration.
6. Stages the matching package, certificate, `Install.ps1`, and
   `Uninstall.ps1`, then uploads them as a 14-day artifact.

The managed xUnit host runs in the hosted runner's native x64 environment.
`ARM64` selects the subsequent full MSBuild/package configuration; it does not
claim ARM64 on-device runtime coverage. ARM64 installation and Game Bar
interaction stay in the final manual validation phase.

Trigger an x64 Debug build from any machine with an authenticated GitHub CLI:

```bash
gh workflow run build-msix.yml --ref main \
  -f platform=x64 \
  -f configuration=Debug
```

The `platform` input accepts `x64` or `ARM64`; `configuration` accepts `Debug`
or `Release`. The workflow must exist on the repository's default branch before
GitHub permits manual dispatch. It does not create a tag or GitHub Release.

Monitor and download the result with the GitHub CLI:

```bash
gh run list --workflow build-msix.yml --limit 5
gh run watch <run-id> --exit-status
gh run download <run-id> --name LaunchDeck-x64-Debug
```

Alternatively, open **Actions > Build MSIX**, select **Run workflow**, and
download the artifact from the completed run. On the target Windows machine,
extract the artifact and run `Install.ps1` as Administrator. The installer adds
the included development certificate to `LocalMachine\TrustedPeople` before
installing the MSIX. When it updates an existing installation, it closes
LaunchDeck first, so save any changes in the editor. If Game Bar then shows an
error in the widget, select **Restart** in it.

This remote path builds the package, but it does not replace Windows for
runtime validation. Installing the package, opening the widget in Xbox Game
Bar, and completing the manual test checklist still require Windows.

### Version releases

Before requesting a release, raise the `Identity` version in
`LaunchDeck.Package/Package.appxmanifest` to match it, for example `1.2.3.0` for
`v1.2.3`, and merge that change. The workflow does not set it, and Windows cannot
upgrade an installed package to different contents with the same version.

In the same change, rewrite `RELEASE_NOTES.md`. It becomes the text of the GitHub
Release, and its first line must be `# LaunchDeck` and the version without `v`,
for example `# LaunchDeck 1.2.3`. Otherwise the release stops before anything is
published.

Start a release by dispatching the read-only `Release Request` workflow from
the current `main` branch:

```bash
gh workflow run release-request.yml --ref main -f version=v1.2.3
```

The version must be valid SemVer prefixed with `v`; prerelease and build
identifiers are supported. The request uploads only a one-day JSON artifact and
has read-only repository access. Its completion triggers `Publish Release`.
That privileged workflow runs from the trusted default-branch revision, rejects
requests that did not originate from the current `main` SHA, revalidates the
version, and refuses to overwrite an existing tag.

Its required job graph is:

1. `verify-release` — workflow tests, warning-as-error managed builds, and
   xUnit.
2. `build-msix / build-msix (x64)` and
   `build-msix / build-msix (ARM64)` — full signed Release MSIX artifacts.
3. `publish-release` — rechecks that `main` has not advanced, downloads exactly
   those two artifacts, creates architecture-specific archives, then creates
   the version tag and GitHub Release.

GitHub cannot reach `publish-release` when verification or either packaging job
fails. Direct tag pushes are not a release entry point: the historical
`.github/workflows/release.yml` workflow is retired and disabled at repository
level so a tag targeting an old commit cannot execute old publishing logic. A
release contains
`LaunchDeck-<tag>-x64.zip` and `LaunchDeck-<tag>-ARM64.zip`; each archive
contains the matching MSIX, public development certificate, and install and
uninstall scripts.

### Prerequisites

- Visual Studio 2022 with the **Universal Windows Platform development** workload
- Windows SDK 10.0.26100.0 (required as `TargetPlatformVersion`; minimum platform version is 10.0.19041.0)
- .NET 10 SDK (builds Companion, which runs on .NET Framework 4.8)
- NuGet packages:
  - `Microsoft.Gaming.XboxGameBar` 5.8.220627001 (Widget)
  - `Microsoft.NETCore.UniversalWindowsPlatform` 6.2.14 (Widget)
  - `System.Text.Json` 8.0.5 (Shared)
  - `Microsoft.Windows.SDK.Contracts` 10.0.19041.1 (Companion, only for the compiler)

---

## Deployment

### Primary method: `deploy.ps1`

The `deploy.ps1` script is the primary deployment method. It performs these steps:

1. Kills any running `LaunchDeck.Companion` and `LaunchDeck.Widget` processes.
2. Builds the full solution with MSBuild (`AppxBundle=Never`, Debug plus the selected platform).
3. Locates the `.msix` (or `.msixbundle`) in `LaunchDeck.Package\AppPackages`.
4. Extracts the MSIX to a platform-specific layout directory such as `LaunchDeck.Package\bin\x64\Debug\AppX` or `LaunchDeck.Package\bin\ARM64\Debug\AppX` using `ZipFile`. For `.msixbundle` files, extracts the bundle first, then the matching platform `.msix`.
5. Removes any existing `LaunchDeck` package registration via `Remove-AppxPackage`.
6. Registers the extracted layout via `Add-AppxPackage -Register` (loose-file registration, no signing needed).

```powershell
.\deploy.ps1
.\deploy.ps1 -Platform ARM64
```

The deploy script defaults to `x64`; use `-Platform ARM64` when deploying locally on a Windows on Arm device.

### Alternative: Visual Studio F5

You can also deploy via Visual Studio's F5 (Start Debugging) or Deploy command. Set `LaunchDeck.Package` as the startup project and deploy.

### Steps (deploy.ps1)

1. Run `.\deploy.ps1` from the solution root.
2. Open Game Bar with `Win+G`. The LaunchDeck widget should appear in the widget menu.

### Uninstall

Run `.\Uninstall.ps1` to remove the registered package and clean up cached data.

---

## MSIX Package Structure

The WAPPROJ (`LaunchDeck.Package.wapproj`) produces a single MSIX package containing:

```
LaunchDeck.Package/
  Package.appxmanifest          -- App manifest (identity, extensions, capabilities)
  Images/                       -- Store and tile logos
    StoreLogo.png
    Square150x150Logo.png
    Square44x44Logo.png
    Wide310x150Logo.png
  LaunchDeck.Widget/             -- UWP widget binaries
    LaunchDeck.Widget.exe
    LaunchDeck.Widget.dll
    (XAML pages, assets, SDK WinMD files)
  LaunchDeck.Companion/          -- companion binaries (net48)
    LaunchDeck.Companion.exe
    LaunchDeck.Companion.exe.config
    (System.Text.Json and its dependencies, translations)
```

Package signing is disabled (`AppxPackageSigningEnabled=false`), which is appropriate for local development deployment via Visual Studio.

---

## Manifest Structure

The manifest (`Package.appxmanifest`) declares the following:

### Identity

```xml
<Identity Name="34667TienLongLam.LaunchDeck" Publisher="CN=E37AAF35-..." Version="1.2.1.0" />
```

Target: `Windows.Desktop`, minimum SDK `10.0.19041.0`, max tested `10.0.26100.0`.

The `AppListEntry` is set to `none` -- the app does not appear in the Start menu. It is only accessible through Game Bar.

### Application Entry Point

- **Executable:** `LaunchDeck.Widget\LaunchDeck.Widget.exe`
- **Entry point class:** `LaunchDeck.Widget.App`

### Extensions (registered under the Application element)

#### 1. Game Bar Widget (`windows.appExtension`)

```xml
<uap3:AppExtension Name="microsoft.gameBarUIExtension"
                   Id="LaunchDeckWidget"
                   DisplayName="LaunchDeck"
                   Description="Quick app launcher grid"
                   PublicFolder="GameBar">
```

Widget properties:

| Property | Value | Meaning |
|----------|-------|---------|
| `Type` | `Standard` | Standard Game Bar widget (not a background/performance widget) |
| `HomeMenuVisible` | `true` | Widget appears in Game Bar's home menu |
| `PinningSupported` | `true` | User can pin the widget to the overlay |
| `ActivateAfterInstall` | `true` | Widget activates immediately after package install |
| `FavoriteAfterInstall` | `true` | Widget is added to favorites on install |

Window sizing:

| Dimension | Default | Min | Max |
|-----------|---------|-----|-----|
| Height | 350 | 250 | 500 |
| Width | 400 | 300 | 600 |

Both horizontal and vertical resizing are enabled.

#### 2. App Service (`windows.appService`)

```xml
<uap:AppService Name="com.launchdeck.service" />
```

This is the IPC channel between the UWP widget and the full-trust companion process. The widget sends launch requests through this service; the companion executes them outside the app container.

#### 3. Full Trust Process (`windows.fullTrustProcess`)

```xml
<desktop:Extension Category="windows.fullTrustProcess"
                   Executable="LaunchDeck.Companion\LaunchDeck.Companion.exe" />
```

Declares the companion as a full-trust desktop process that runs outside the UWP sandbox. This is required to launch arbitrary EXE files and access the file system.

### Extensions (registered at Package level)

#### 4. Proxy/Stub for Game Bar SDK Interop

```xml
<Extension Category="windows.activatableClass.proxyStub">
  <ProxyStub ClassId="00000355-0000-0000-C000-000000000046">
    <Path>Microsoft.Gaming.XboxGameBar.winmd</Path>
    <!-- 22 interface registrations for IXboxGameBar* private interfaces -->
  </ProxyStub>
</Extension>
```

This registers 22 COM proxy/stub interfaces required for the Game Bar SDK to communicate with the widget across process boundaries. The interfaces include `IXboxGameBarWidgetHost` (versions 1-6), `IXboxGameBarWidgetPrivate` (versions 1-4), `IXboxGameBarWidgetControlHost`, `IXboxGameBarWidgetForegroundWorkerHost`, `IXboxGameBarWidgetForegroundWorkerPrivate`, `IXboxGameBarWidgetActivatedEventArgsPrivate`, `IXboxGameBarNavigationKeyCombo`, `IXboxGameBarAppTargetHost`, `IXboxGameBarAppTargetInfo`, `IXboxGameBarActivityHost`, `IXboxGameBarHotkeyManagerHost`, `IXboxGameBarWidgetAuthHost`, `IXboxGameBarWidgetNotificationHost`, and `IXboxGameBarWidgetNotificationPrivate`. These are standard boilerplate required by `Microsoft.Gaming.XboxGameBar` and should not be modified.

### Capabilities

| Capability | Type | Purpose |
|------------|------|---------|
| `internetClient` | Standard | Network access for URL launches |
| `runFullTrust` | Restricted | Required to launch the companion process via `FullTrustProcessLauncher` |

---

## Troubleshooting

### Stale builds / mysterious runtime errors

**Symptom:** Changes to XAML, config models, or companion logic do not take effect after building.

**Fix:** Perform a clean rebuild. Delete `bin/` and `obj/` directories across all projects, then rebuild:

```bash
# From solution root
rm -rf LaunchDeck.Widget/bin LaunchDeck.Widget/obj
rm -rf LaunchDeck.Companion/bin LaunchDeck.Companion/obj
rm -rf LaunchDeck.Shared/bin LaunchDeck.Shared/obj
rm -rf LaunchDeck.Package/bin LaunchDeck.Package/obj
msbuild LaunchDeck.sln -p:Configuration=Debug -p:Platform=x64 /restore
msbuild LaunchDeck.sln -p:Configuration=Debug -p:Platform=ARM64 /restore
```

Or in Visual Studio: **Build > Clean Solution**, then **Build > Rebuild Solution**.

### Game Bar does not show the widget after re-registration

**Symptom:** After uninstalling and reinstalling the package, or after significant manifest changes, the widget does not appear in Game Bar's widget list.

**Fix:** Reboot Windows. Game Bar caches widget registrations and does not always pick up changes from redeployment alone. After reboot, deploy again via F5 if needed.

### Blank window on direct launch

**Symptom:** Launching `LaunchDeck.Widget.exe` directly (or clicking the app tile if one exists) shows a blank window that immediately closes.

**Explanation:** This is expected behavior. The widget is designed to run only inside Game Bar. The `App.OnLaunched` method detects that it was not activated by Game Bar and exits. The widget must be opened through Game Bar (`Win+G`).

### Companion process not starting

**Symptom:** Widget loads but cannot launch apps. App Service connection fails.

**Check:** Verify the `runFullTrust` restricted capability is present in the manifest. Verify the companion executable path in the `fullTrustProcess` extension matches the actual output path (`LaunchDeck.Companion\LaunchDeck.Companion.exe`).

### NuGet restore failures

**Symptom:** Build fails with missing package errors.

**Fix:** Ensure NuGet restore runs before build. Use the `/restore` flag with MSBuild, or run `nuget restore LaunchDeck.sln` separately. The Widget project uses `packages.config`-style references through the UWP SDK toolchain, not SDK-style `PackageReference` (though they are declared inline in the csproj).

## See Also

- [Architecture](ARCHITECTURE.md) -- project structure and inter-project dependencies
- [Testing](TESTING.md) -- run tests before deploying to catch regressions
