# GCS-015 — Product Decisions (2026-10-08)

This document records decisions taken with the product owner. Where it conflicts with an earlier
spec, **this document wins**.

## 1. Cartridge Format (amends SPEC-002, SPEC-003)

- `origin` holds parallel arrays `platforms[]` / `ids[]` so one cartridge can point to several stores.
- New required artwork: `label` (floppy sticker, 660 × 510 px) and `logo` (transparent PNG).
- New optional artwork: `background` (launch screen, 1920 × 1080 px). Without it the launcher uses
  its built-in default background.
- `banner` is delivered at 3.7:1 — **1850 × 500 px** — and is shown cropped to fill, not letterboxed.
- `game.releaseDate` (`YYYY`, `YYYY-MM` or `YYYY-MM-DD`) replaces `releaseYear`.
- `audio` is `{ file, mode: "sfx" | "bgm", volume }`. Accepted formats: WAV, MP3, M4A/AAC, WMA
  (all decoded natively by Windows).

## 2. Store Detection (amends SPEC-008)

- "Owning" a game means it is **installed** on that store on this PC (detected offline).
- If the game is installed on more than one listed store, the Game screen shows a store selector
  near Play.

## 3. Launcher UI (amends SPEC-007)

- Top bar with two tabs: **Game** and **Cartridges**.
- Empty and Reading screens follow the `NoDisk.jpg` mock-up; the Reading screen uses the same floppy
  icon in the stronger blue of `ReadingCartridge-LoadingData.jpg`.
- Loaded screen follows `GameScreen.jpg` without "Secure cartridge"/"System status" elements.
  The only status shown is whether a disk is connected and has a valid structure.
- **Cartridges** tab lists every cartridge read before (cached locally on first read). Each one is
  drawn as a floppy in the cartridge accent colour with the `label` image as sticker.
  - Opening a cached cartridge shows its Game screen. Play requires the disk:
    - no disk inserted → message asking to insert the cartridge;
    - a different game inserted → asks whether to insert the correct disk or play the inserted game.
- With cartridges in several drives, the most recently inserted one is shown in Game with a selector
  for the others; all inserted cartridges are marked active in Cartridges.
- On insertion the window is brought to the front (not while a game is running).
- Launch screen: full-window, no bars; background image (or default), logo, "Launching…" progress
  and **Cancel**.

## 4. Launch Flow (amends SPEC-006)

- Launch screen waits a short, cancellable countdown (default 3 s, `launch.countdownSeconds`).
  Cancel aborts the launch and returns to the Game screen.
- After the request is sent to the store the state becomes **Running**; Cancel no longer has an effect.
- The launcher observes when the game exits (Steam: `RunningAppID` registry value watched with
  `RegNotifyChangeKeyValue`; other stores: process exit). No polling.
- Removing the cartridge while the game runs shows a notification; the game continues. After it exits,
  launching **from the app** requires the cartridge again. Launching from the store directly is unaffected.
- Drive slots and the launch session are separate state machines because a game keeps running after
  its cartridge is removed.

## 5. Detection (amends SPEC-005)

- No polling. Sources: `WM_DEVICECHANGE` (hidden top-level window), shell media notifications
  (`SHChangeNotifyRegister`), one startup scan, and a manual **Read Cartridge** button.
- Removal notifications are confirmed (media really gone) before closing a session, because shell
  notifications may be delivered late.

## 6. Packaging (amends SPEC-013)

- For now: a plain executable, no installer.

## 7. Store Launchers (amends SPEC-008)

| Store | Installed check | Launch | Running / exit |
|---|---|---|---|
| Steam | `HKCU\Software\Valve\Steam\Apps\<id>\Installed`, library manifests | `steam://rungameid/<id>` | `RunningAppID` registry value (`RegNotifyChangeKeyValue`) |
| Xbox | user's installed packages (`PackageManager`) by Package Family Name | `IApplicationActivationManager.ActivateApplication(AUMID)` | processes of that package; exit via process handles |
| Epic | launcher manifests `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item` | `com.epicgames.launcher://apps/<ns>:<catalogItemId>:<AppName>?action=launch&silent=true` | processes under `InstallLocation`; exit via process handles |

Finding a game process that a store starts has no event available without admin rights, so start
detection uses a bounded series of checks (1, 2, 4, 8… s up to the start timeout). Exit is event-driven.

## 8. Writer, Production and Collection (amends SPEC-003, SPEC-010, SPEC-011, SPEC-014)

- **Writer** (`GameCartridge.Writer.exe`): every edit re-stages the cartridge in a temp folder and validates
  it with the launcher's reader. Write order puts `cartridge.json` last; verification re-reads every file
  (SHA-256) and re-validates the disk. Only `GCART\` is replaced; overwrite needs confirmation.
- **Formatting** uses Windows' own Format dialog (`SHFormatDrive`) after an in-app confirmation.
- **Templates** keep a private copy of their artwork; loading one assigns the next free number
  (`PREFIX-001`, `-002`…) based on cartridges seen on this PC and written in the session.
- **Labels**: front 69.85 × 53.975 mm and spine 15 × 54 mm, 1.5 mm bleed, 2 mm safe area, exported as PNG and
  as PDF (page = label + crop-mark margin, TrimBox/BleedBox set). Print at 100 %.
- **CLI**: `create`, `write` (same checks as the Writer, `--overwrite` required to replace), `label`,
  `preview` (launcher `--preview <folder>`: temp library, simulated launch).
- **Direct games**: on Play, an unmapped `direct` id opens a "Locate game" dialog; the chosen executable is
  stored only in `database\direct-games.json`.
- **Collection**: search, sort (recent / name / most played), play statistics, floppy grid or shelf of
  spines. **Settings** live in the tray menu so the top bar keeps only Game and Cartridges.

## 9. AutoPlay Suppression

While the launcher runs it registers an `IQueryCancelAutoPlay` object in the Running Object Table and
cancels Windows AutoPlay (e.g. Explorer opening the disk) for the configured cartridge drives only.
Other drives keep their normal behaviour and no Windows setting is changed. Controlled by
`suppressAutoPlay` in `config.json` (Settings → "Don't let Windows open Explorer"), default on.
Some disk-image tools (e.g. ImDisk) open Explorer themselves, outside AutoPlay. For those, after each new
insertion in a cartridge drive the launcher closes Explorer windows showing that drive during a short,
bounded period (checks at 0.3, 0.9, 2, 4 and 7 s). Other windows are never touched.

## 10. Notification Bursts

Mounting a disk produces several arrival notifications (volume broadcast and shell, often twice). Arrivals
for a drive within 6 s after its cartridge loaded are ignored without reading the disk; later re-checks only
refresh the UI when the cartridge files changed (content version of the cache manifest).

## 11. Virtual Carts (amends SPEC-002, SPEC-007, SPEC-010, SPEC-011)

A virtual cart is a cartridge in one file. It does not emulate a floppy or a drive: the launcher reads it directly.

- **File** (`.vcart`, format 1): an ICO image, then `GCSVCART`, the format version and the ZIP length (both
  `uint32`, little-endian), then a ZIP with `GCART/cartridge.json` and the files it references. `cartridge.json`
  is the same as on a floppy (format 1) and passes the same validation. The 1.44 MB budget does not apply; the
  limit of 3 MB per asset does.
- **Icon**: the ICO is a floppy in the cartridge colour with the `label` image as sticker. Because the file starts as
  a valid icon, `DefaultIcon = %1` makes Explorer show it for each file, without a shell extension.
- **File type**: the launcher registers `.vcart` for the current user (`HKCU\Software\Classes`) at every start, so the
  association follows the executable that ran last. A second start hands the file to the running launcher through a
  named pipe.
- **Security**: the content is untrusted. Only safe relative paths inside `GCART` are unpacked, with limits on file
  count and real unpacked size. Nothing in the file is executed.
- **Session**: an open virtual cart is a slot (`VIRTUAL`) next to the drives, with the same states, sounds and launch
  rules. Only one is open at a time; opening another replaces it silently. **Eject** closes it.
- **Virtual Carts tab**: carts in `Documents\Virtual Carts` (and subfolders, watched for changes) plus carts opened
  from elsewhere. Deleting one moves the file to the Recycle Bin.
- **Cartridges tab**: opened virtual carts appear there marked **VIRTUAL CART**. Opening one inserts it, so Play
  works at once. Any cartridge in the collection can be saved as a virtual cart from its context menu.
- **Writer**: **Save Virtual Cart** is the primary action; writing a floppy comes second. **CLI**: `pack`, and
  `validate`, `inspect`, `list`, `label` and `write` accept `.vcart` files.
