# GCS-001 — Game Cartridge System Platform Specification

**Status:** Draft v1.0  
**Platform:** Windows 10/11 x64  
**Implementation:** C# / .NET  
**Primary UI:** Avalonia  
**Physical medium:** 3½-inch floppy disk, preferably 1.44 MB

## 1. Concept

Game Cartridge System (GCS) turns physical floppy disks into game cartridges. The floppy contains metadata, artwork, and optional insertion audio; the actual game remains installed on the PC or its distribution platform.

Insertion flow:

    INSERT FLOPPY
          ↓
    WINDOWS DEVICE EVENT
          ↓
    CARTRIDGE DETECTION
          ↓
    READ METADATA
          ↓
    PLAY INSERT SOUND
          ↓
    DISPLAY GAME
          ↓
        [PLAY]
          ↓
    LAUNCH GAME

## 2. Goals

### MUST
- Detect floppy/media insertion without polling.
- Detect removal.
- Identify valid GCS cartridges.
- Read metadata.
- Display artwork, name, and origin.
- Play cartridge-specific insertion audio.
- Provide a Play button.
- Support Steam, Xbox/Microsoft gaming, Epic, and direct local games.
- Never execute arbitrary code from the floppy.
- Use a versioned cartridge format.
- Handle malformed cartridges safely.

### SHOULD
- Cache high-resolution artwork locally.
- Support multiple physical cartridges for one game.
- Provide a Cartridge Writer.
- Provide validation and preview.
- Support configurable themes and sounds.
- Work if a cartridge is already inserted when the launcher starts.

### MAY
- Collection shelf.
- Play statistics.
- Screenshots.
- Achievements.
- Animated artwork.
- Emulator/DOSBox integrations.

## 3. Applications

- `GameCartridge.exe` — resident launcher.
- `GameCartridge.Writer.exe` — creates cartridges.
- `GameCartridge.Cli.exe` — validation/inspection tooling.
- `GameCartridge.Core.dll` — shared models, validation and interfaces.

## 4. Solution Layout

    GameCartridge/
    ├── src/
    │   ├── GameCartridge.Core/
    │   ├── GameCartridge.Windows/
    │   ├── GameCartridge.Launcher/
    │   ├── GameCartridge.Writer/
    │   └── GameCartridge.Cli/
    ├── tests/
    ├── docs/
    └── tools/

## 5. Runtime Architecture

    Windows
       │
       │ WM_DEVICECHANGE
       ▼
    DeviceMonitor
       │
       ▼
    CartridgeDetector
       │
       ▼
    CartridgeReader
       │
       ▼
    CartridgeValidator
       │
       ▼
    CartridgeSession
       │
       ├── ArtworkProvider
       ├── SoundPlayer
       └── GameLauncher
                 ├── Steam
                 ├── Xbox
                 ├── Epic
                 └── Direct

## 6. Device Detection

Use Windows device/media notifications, primarily `WM_DEVICECHANGE`.

Relevant events:
- `DBT_DEVICEARRIVAL`
- `DBT_DEVICEREMOVECOMPLETE`

The application should distinguish media arrival/removal from unrelated USB devices.

Do not use a continuous loop such as `Directory.Exists("A:\")` as the primary detection mechanism.

At startup, perform one enumeration of currently available drives so an already-inserted cartridge is discovered.

## 7. Cartridge Session

States:

    Empty
      ↓
    Detecting
      ↓
    Reading
      ↓
    Validating
      ↓
    Loaded
      ↓
    Launching
      ↓
    Playing
      ↓
    Removed

Failure states:
- InvalidCartridge
- ReadError
- MissingMetadata
- UnsupportedVersion
- LauncherUnavailable
- LaunchFailed

## 8. UI

Required:
- artwork;
- game title;
- origin;
- optional description;
- cartridge identifier;
- Play button.

The artwork should be the primary visual identity.

## 9. Insertion Experience

For a valid cartridge:
1. Detect media.
2. Read cartridge.
3. Resolve artwork.
4. Play insertion sound.
5. Animate launcher appearance.
6. Display metadata.
7. Enable Play.

The sound is cartridge-specific.

## 10. Game Launching

Use an abstraction such as:

    IGameLauncher

    bool CanLaunch(GameOrigin origin);
    Task<LaunchResult> LaunchAsync(
        GameOrigin origin,
        CancellationToken cancellationToken);

Implementations:
- SteamLauncher
- XboxLauncher
- EpicLauncher
- DirectLauncher

Future:
- GOGLauncher
- DOSBoxLauncher
- EmulatorLauncher
- CustomLauncher

## 11. Security

The floppy is data, not executable software.

Never automatically execute `.exe`, `.bat`, `.cmd`, `.ps1`, `.dll`, `.vbs`, or `.js` from the cartridge.

For direct games, prefer a logical identifier resolved against trusted local configuration.

## 12. Local Cache

Recommended:

    %LOCALAPPDATA%\GameCartridge\
    ├── cache/
    │   ├── artwork/
    │   └── sounds/
    ├── database/
    │   └── cartridges.json
    ├── logs/
    └── config.json

The floppy remains authoritative for cartridge identity.

## 13. Startup

1. Initialize device notifications.
2. Enumerate currently available drives once.
3. Inspect an inserted cartridge.
4. Optionally minimize to tray.
5. Remain event-driven.
