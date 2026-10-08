# Game Cartridge System

Turns 3½" floppy disks into game cartridges: insert a disk, the launcher shows the game and its
artwork, and **PLAY** opens it on the store where it is installed. The floppy holds only data
(`GCART\cartridge.json` + artwork + optional sound); nothing on it is ever executed.

- Specifications: [`Specs/`](Specs/README.md) — `SPEC-015` records the latest product decisions.
- How to build a cartridge disk: [`docs/CARTRIDGE-FORMAT.md`](docs/CARTRIDGE-FORMAT.md)

## Projects

| Project | Purpose |
|---|---|
| `src/GameCartridge.Core` | Cartridge format, validation, session/launch state machines, cache, config, logging. No UI or Windows dependencies. |
| `src/GameCartridge.Windows` | `WM_DEVICECHANGE` + shell media notifications, drive inventory, Steam/Xbox/Epic launchers, audio, toasts, single instance. |
| `src/GameCartridge.Launcher` | Avalonia launcher (`GameCartridge.exe`). |
| `src/GameCartridge.Cli` | `validate`, `inspect`, `list`, `watch`. |
| `tools/GameCartridge.UiSnapshots` | Renders every launcher screen to PNG (headless) for visual review. |
| `tests/*` | MSTest suites (Core, Windows, Launcher view models). |

## Build and run

Requires the .NET 10 SDK on Windows 10/11 x64.

```bash
dotnet build GameCartridge.slnx
```

```bash
dotnet test GameCartridge.slnx
```

```bash
dotnet run --project src/GameCartridge.Launcher -- --verbose
```

Launcher options: `--verbose` (trace logging), `--tray` (start hidden in the notification area; used by
"launch at login").

## Local data

`%LOCALAPPDATA%\GameCartridge\`

| Path | Content |
|---|---|
| `config.json` | Drives to watch (default `A:`, `B:`), tray/startup, window, audio volume, launch countdown. Malformed files are backed up and reset. |
| `cache\cartridges\` | Copy of every cartridge read (powers the Cartridges tab). |
| `database\cartridges.json` | First/last seen and play counts. Optional — safe to delete. |
| `logs\gcs.log` | Rotating log (5 × 1 MB). |

## Status

- Phase 0 — detection, reading, Steam launch: done
- Phase 1 — full cartridge format, validation, state machine, cache, audio: done
- Phase 2 — Avalonia launcher: done
- Store launchers — Steam, Xbox, Epic: done (Direct pending)
- Phase 3 — Writer, Phase 5 — physical collection, Phase 6 — polish: pending
