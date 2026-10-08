# GCS-006 — Cartridge State Machine

## 1. States

    NoCartridge
    Detecting
    Reading
    Validating
    Loaded
    Launching
    GameRunning
    Removing
    Error

## 2. Normal Flow

    NoCartridge
        ↓ Arrival
    Detecting
        ↓
    Reading
        ↓
    Validating
        ↓ success
    Loaded
        ↓ Play
    Launching
        ↓ success
    GameRunning

Removal from any active state transitions toward:

    Removing
        ↓
    NoCartridge

## 3. Detection

`Detecting` confirms that the affected volume is eligible.

## 4. Reading

`Reading` loads only the files necessary for the cartridge presentation.

Recommended order:

1. JSON
2. banner
3. sound

The UI can show the cartridge after metadata validation even if optional media assets are still loading.

## 5. Validation

Validation checks:

- JSON syntax;
- version;
- required fields;
- safe relative paths;
- asset existence;
- origin support.

## 6. Loaded

A valid cartridge is displayed.

The Play action is enabled only when:

    GameLauncherRegistry
        has a compatible launcher

or the configured direct-game mapping resolves successfully.

## 7. Launching

The Play button becomes disabled while the launch operation is in progress.

The launcher returns:

```csharp
public sealed record LaunchResult(
    bool Success,
    string? ErrorCode,
    string? Message);
```

## 8. GameRunning

The launcher does not need to track the actual game process for Steam/Xbox/Epic in v1.

`GameRunning` means:

    launch request accepted

not:

    game process definitely running

Future versions may add process tracking.

## 9. Removal During Launch

If the floppy is removed while a launch is in progress, the game launch should not be cancelled unless the launcher explicitly supports cancellation.

The physical cartridge identifies the game; it is not a runtime license lock.

## 10. Invalid Cartridge

Invalid media must result in an informational UI state, not an application crash.

Example:

    UNKNOWN CARTRIDGE

    This disk is not a valid Game Cartridge.

## 11. Transition Rules

Illegal transitions should be rejected by the session manager.

All transitions should be logged at Debug/Trace level.
