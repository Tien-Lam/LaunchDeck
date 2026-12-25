# LaunchDeck - Xbox Game Bar Widget

@AGENTS.md

## Project Overview

Game Bar widget that launches apps and URLs from a configurable grid overlay. UWP XAML widget + Win32 companion process (App Service IPC) in a single MSIX package.

## Project Structure

```
LaunchDeck.Widget/       # UWP XAML widget (runs inside Game Bar)
LaunchDeck.Companion/    # .NET Framework 4.8 Win32 process (IPC handler, WPF editor, icon extraction)
LaunchDeck.Shared/       # .NET Standard 2.0 library (ConfigLoader, config models)
LaunchDeck.Tests/        # xUnit tests (references Shared + Companion)
LaunchDeck.Package/      # WAPPROJ — MSIX packaging, manifest, deployment
docs/                   # Architecture, IPC, Config, UI, Deployment, Testing docs
```

## Docs

- [Architecture](docs/ARCHITECTURE.md) -- system overview, two-process design, project map
- [IPC Protocol](docs/IPC.md) -- App Service actions, request/response fields, sequence flows
- [Config](docs/CONFIG.md) -- JSON schema, item types, icon resolution, UWP path workaround
- [UI](docs/UI.md) -- dark theme palette, XAML structure, interactive states
- [Deployment](docs/DEPLOYMENT.md) -- build pipeline, VS deploy, manifest, troubleshooting
- [Testing](docs/TESTING.md) -- test coverage, boundaries, manual test checklist
- [Workflow](docs/WORKFLOW.md) -- GitHub Projects workstreams, milestones, statuses, blockers, review, evidence, and release gates

## Work Tracking

Use [GitHub Issues](https://github.com/Tien-Lam/LaunchDeck/issues) for scope, ownership and acceptance evidence, and [GitHub Projects — LaunchDeck](https://github.com/users/Tien-Lam/projects/3) for status, priority and workstream. Contributor reports stay in GitHub Issues and are triaged into the same board; do not mirror them into Linear or close them merely for intake.

Use GitHub Pull Requests for reviewed changes, GitHub Actions for checks/builds and authorized publication, and GitHub Releases for versioned packages. Keep README.md and docs/ Markdown canonical; the GitHub Wiki links to those documents. Follow AGENTS.md, [the development workflow](docs/WORKFLOW.md) and [the GitHub product map](docs/GITHUB_WORKFLOW.md).

## Sub-Agents

Always pass `model: "opus"` on every Agent tool call. Never use sonnet or haiku for delegated work.

## Testing Standards

- Run `dotnet test LaunchDeck.Tests/` on Windows after any code change and before committing
- On macOS, use mise for .NET and use the manual Windows **Build MSIX** workflow
  when an explicitly authorized remote test/build is required
- Every test must catch a real bug — if you can't name what would break, delete the test
- No false-confidence tests (tests that pass even if the code is broken)
- Extract logic from WPF/UWP code-behind into testable classes (e.g., `EditorModel`)
- Test patterns: xUnit, `Path.GetTempFileName()` with `try/finally` cleanup, `C:\Windows\notepad.exe` as known fixture
- Extract widget state, layout, and focus decisions into testable non-UWP logic.
  Game Bar hosting, installed XAML behavior, and physical interaction remain in
  the final manual milestone described by docs/TESTING.md and docs/WORKFLOW.md.

## Code Style

- Static classes for stateless services (`ConfigLoader`, `LaunchHandler`, `IconExtractor`)
- No dependency injection — keep it simple
- `internal` + `InternalsVisibleTo` for types that need testing but shouldn't be public API

## Tech Stack

- C# / UWP XAML (widget) / .NET Framework 4.8 + WPF + WinForms (companion) / .NET Standard 2.0 (shared)
- Microsoft.Gaming.XboxGameBar NuGet
- Visual Studio 2022 + UWP workload + Windows SDK 19041+
- Windows Application Packaging Project (WAPPROJ)

## Gotchas

- **UWP sandbox**: Widget cannot access filesystem, spawn processes, or show Win32 dialogs. All of these go through the companion via IPC.
- **Icon loading**: Icons must be sent as base64 bytes over IPC. The widget cannot read files from `%LOCALAPPDATA%` due to AppContainer restrictions.
- **Path virtualization**: UWP sees `%LOCALAPPDATA%` as `Packages\<id>\LocalState`. `ConfigLoader.StripPackagePath()` corrects this so widget and companion resolve the same config path.
- **WPF + WinForms coexistence**: Both are enabled in the companion. Qualify `System.Windows.Forms.OpenFileDialog` to avoid ambiguity with `Microsoft.Win32.OpenFileDialog`.

## Working Documents

Superpowers specs and plans go in `.claude/working/` (gitignored), not `docs/`. These are working files for Claude, not project documentation. Git tracks changes, `docs/` has living documentation.

## Docs Maintenance

When changing IPC actions, UI behavior, or config schema, update the corresponding doc in `docs/` and `README.md`. Grep for the old behavior across all docs to catch stale references.

## Build

```bash
# Managed projects on Windows
dotnet build LaunchDeck.Shared/LaunchDeck.Shared.csproj
dotnet build LaunchDeck.Companion/LaunchDeck.Companion.csproj
dotnet test LaunchDeck.Tests/

# Run a single test class or method
dotnet test LaunchDeck.Tests/ --filter EditorModelTests
dotnet test LaunchDeck.Tests/ --filter "EditorModelTests.AddExe_AppendsItemAndSelectsIt"

# Full solution (requires VS / MSBuild)
msbuild LaunchDeck.sln /p:Configuration=Debug /p:Platform=x64 /restore
```

On macOS, do not install .NET directly. Use mise for portable builds:

```bash
mise x dotnet@10 -- dotnet build LaunchDeck.Shared/LaunchDeck.Shared.csproj
```

The Windows-targeted tests cannot run on macOS. For a full test and signed MSIX
build, explicitly trigger the manual Windows workflow:

```bash
gh workflow run build-msix.yml --ref main \
  -f platform=x64 \
  -f configuration=Debug
```

## Deploy

```bash
powershell.exe -ExecutionPolicy Bypass -File deploy.ps1
```

The script kills running LaunchDeck processes, builds with MSBuild, and registers the package. After deploying, open Game Bar (Win+G) to use the widget.
