# Development

> [!CAUTION]
> DrivePrep erases drives. Tests and development builds only start on a virtual machine that is marked for testing, or on a
> GitHub-hosted runner.

## Setup

Requires a Windows 11 virtual machine and the .NET SDK version in `global.json`. Mark the machine once, from an elevated
PowerShell prompt:

```powershell
./scripts/mark-test-computer.ps1
```

To allow checks on a physical drive, pass its serial number with `-ErasableSerials`. Everything on that drive will be lost.

## Commands

| Command | Description |
| --- | --- |
| `./test.ps1` | Builds the solution and runs the unit tests. Uses simulated drives only |
| `dotnet build src/DrivePrep` | Builds the app and its helper |
| `./scripts/build-installer.ps1 -Version 2026.12.0` | Builds the installer into `dist` |
| `./scripts/release.ps1` | Prepares and verifies a release without publishing it |
| `./scripts/release.ps1 -Publish` | Publishes the release |

Set `DRIVEPREP_DEMO=1` to run the app with simulated drives. The demo doesn't access any drive or save settings.

Use `./test.ps1` instead of `dotnet test`, which hangs when a test program refuses to start.

## Tests

| Location | Scope | Runs in |
| --- | --- | --- |
| `tests/PrepKit.Tests`, `tests/DrivePrep.Tests` | Unit tests | Test machine, CI |
| `tests/window.ps1` | UI automation of the demo in light, dark and high contrast | CI |
| `tests/real-window.ps1` | App and helper on a virtual disk | CI |
| `tests/installer.ps1` | Install, update and uninstall | CI |
| `checks/Probe` | Diagnostics on virtual or physical drives | Test machine |

## Project structure

| Folder | Content |
| --- | --- |
| `src/PrepKit` | Reading and identifying drives, protected list, folders, speed test, eject |
| `src/PrepKit.Disk` | All operations that modify a drive |
| `src/DrivePrep.Helper` | Elevated helper process |
| `src/DrivePrep.Model` | Window state and logic, demo |
| `src/DrivePrep` | WinUI app |
| `installer` | Inno Setup script |
| `docs` | [Design](docs/design.md), installation guide, images |

## Code conventions

`RulesTests` and `SweepTests` enforce these:

- Warnings are errors. Don't suppress them with `!`, `#pragma warning disable` or `NoWarn`.
- Use `x:Bind` instead of `Binding` in XAML.
- Generate Windows API calls with CsWin32.
- Only `PrepKit.Disk` may modify a drive, and the app must not reference it.

Disk numbers, volume IDs and byte counts have their own types (`Units.cs`).

## Releasing

1. Set the version heading in `CHANGELOG.md`, for example `## 2026.12.0`, and merge to `main`.
2. When CI has passed, run `./scripts/release.ps1`, then `./scripts/release.ps1 -Publish`.

Signing needs the private update key at `%USERPROFILE%\.driveprep-windows\update.key`. The key isn't in the repository.
Without it, installed copies can't be updated, so keep a backup.
