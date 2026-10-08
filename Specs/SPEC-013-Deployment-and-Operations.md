# GCS-013 — Deployment and Operations

## 1. Installation

The launcher should be installable as a normal Windows application.

Recommended components:

    GameCartridge.exe
    GameCartridge.Core.dll
    GameCartridge.Windows.dll
    Avalonia dependencies

The Writer and CLI may be installed alongside it.

## 2. Startup

Optional Windows startup behavior:

    Launch GameCartridge at user login.

When idle, the application may run in the notification area.

## 3. Single Instance

Only one launcher instance should monitor configured drives.

A second invocation should activate the existing instance.

## 4. Logs

Default:

    %LOCALAPPDATA%\\GameCartridge\\logs\\

Rotate logs to avoid unbounded growth.

## 5. Crash Recovery

Unexpected launcher failure should not modify the floppy.

After restart, the launcher performs its startup scan.

## 6. Offline Operation

Core functionality should work offline.

The launcher does not require an internet connection to:
- detect media;
- read metadata;
- display artwork;
- play sound.

A game platform may independently require network access.

## 7. Updating

Application updates must not alter cartridge contents.

The cartridge format should be forward-compatible where possible.

## 8. Uninstallation

Uninstalling GCS should not delete:
- user-created cartridge files;
- local game installations;
- artwork source files.

User preferences/cache may be removed according to normal Windows uninstall conventions.

## 9. Hardware Failure

A failing floppy should produce a normal read error.

The application must never repeatedly retry forever.

A small bounded retry policy may be used before reporting:

    Unable to read cartridge.
    The disk may be damaged or the drive may have lost contact.
