# Game Cartridge System

Turns 3½" floppy disks into game cartridges: insert a disk, the launcher shows the game and its
artwork, and **PLAY** opens it on the store where it is installed. The floppy holds only data
(`GCART\cartridge.json` + artwork + optional sound); nothing on it is ever executed.

No floppy drive? A **virtual cart** (`.vcart`) holds the same data in one file: double-click it and the game opens
in the launcher. In Explorer its icon is a floppy with the colour and label of the game.

- Overview of everything it does (in Portuguese): [`docs/SOBRE.md`](docs/SOBRE.md)
- Specifications: [`Specs/`](Specs/README.md) — `SPEC-015` records the latest product decisions.
- How to build a cartridge disk: [`docs/CARTRIDGE-FORMAT.md`](docs/CARTRIDGE-FORMAT.md)

## Applications

| Executable | Purpose |
|---|---|
| `GameCartridge.exe` | Resident launcher. Tabs **Game**, **Cartridges** (floppy grid or shelf, search, sort, play stats, remove from collection) and **Virtual Carts** (every `.vcart` on this PC: open, play, create, delete). Opens `.vcart` files on double-click. Tray menu: Read Cartridge, Cartridge Writer, Settings, Exit. |
| `GameCartridge.Writer.exe` | Creates virtual carts and floppy cartridges: form, stores, artwork/sound, numbering, templates, live previews (launcher, floppy, printed label), write + verify, format, export folder/labels. |
| `GameCartridge.Cli.exe` | `validate`, `inspect`, `list`, `create`, `write`, `pack`, `label`, `preview`, `watch`. |

Supported stores: **Steam**, **Xbox / Microsoft Store**, **Epic Games**, and **direct** local executables
(mapped on each PC through `direct-games.json` or the launcher's "Locate game" dialog).

## Projects

| Project | Purpose |
|---|---|
| `src/GameCartridge.Core` | Cartridge format, validation, session/launch state machines, cache, config, virtual cart files, writer (stage/write/verify), templates, numbering. No UI or Windows dependencies. |
| `src/GameCartridge.Windows` | `WM_DEVICECHANGE` + shell media notifications, drive tools, Steam/Xbox/Epic/Direct launchers, audio, toasts, single instance, `.vcart` file type, format dialog. |
| `src/GameCartridge.Production` | Print labels (front + spine, bleed, safe area) as PNG and PDF with crop marks; image probing; artwork crops; virtual cart icons. |
| `src/GameCartridge.Launcher` | Avalonia launcher and the shared theme/views. |
| `src/GameCartridge.Writer` | Avalonia Cartridge Writer. |
| `src/GameCartridge.Cli` | Command-line tools. |
| `tools/GameCartridge.UiSnapshots` | Renders every launcher and writer screen to PNG (headless) for visual review. |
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

```bash
dotnet run --project src/GameCartridge.Writer
```

Launcher options: `<file.vcart>` (open a virtual cart), `--verbose` (trace logging), `--tray` (start hidden; used by "Start with Windows"),
`--preview <folder>` (show a cartridge folder without a disk; Play does not start the game).

Publish self-contained single-file executables:

```bash
dotnet publish src/GameCartridge.Launcher -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/1.2.0
```

## Local data

`%LOCALAPPDATA%\GameCartridge\`

| Path | Content |
|---|---|
| `config.json` | Drives to watch (default `A:`, `B:`), AutoPlay suppression for those drives (`suppressAutoPlay`, default on), tray/startup, window, Esc action, audio, launch countdown. Editable in **Settings**. `virtualCartsFolder` (only in the file) replaces the default `Documents\Virtual Carts`. Malformed files are backed up and reset. |
| `cache\virtual\` | Unpacked copies of the virtual carts. Recreated when needed. |
| `cache\cartridges\` | Copy of every cartridge read (powers the Cartridges tab). |
| `database\cartridges.json` | First/last seen, play counts, last played. Optional — safe to delete. |
| `database\direct-games.json` | Trusted mapping of `direct` ids to executables on this PC. |
| `templates\` | Writer templates with their own copy of the artwork. |
| `logs\gcs.log`, `logs\writer.log` | Rotating logs (5 × 1 MB). |

## Status

All roadmap phases (SPEC-014) are implemented:

- Phase 0 — detection, reading, Steam launch
- Phase 1 — full cartridge format, validation, state machine, cache, audio
- Phase 2 — Avalonia launcher
- Phase 3 — Cartridge Writer, CLI create/write/preview
- Phase 4 — Steam, Xbox, Epic and Direct launchers with store selector
- Phase 5 — label generator (PNG/PDF), numbering, collection database, virtual preview, artwork template
- Virtual carts — `.vcart` files, Virtual Carts tab, Explorer icon and double-click (SPEC-015 §11)
- Phase 6 — shelf view, collection search/sort/stats, settings, ambient theming, transitions, process tracking

Not implemented (optional in SPEC-001): screenshots, achievements, animated artwork, emulator integrations,
installer.

Store logos (Steam, Xbox, Epic Games) are vector paths from [Simple Icons](https://simpleicons.org) (CC0); the logos are trademarks of their owners and are used only to identify the store a game launches from.

## License

[MIT](LICENSE) © 2026 Eduardo Soares. Game and store names, logos and artwork, including those in the mock-ups in
`Assets/`, belong to their owners and are not covered by the license.
