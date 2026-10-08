# GCS-004 — C# Implementation Architecture

**Status:** Draft v1.0  
**Runtime:** .NET 10+ recommended  
**Language:** C#  
**UI:** Avalonia  
**Target:** Windows x64

## 1. Project Boundaries

Recommended solution:

    GameCartridge.sln
    ├── src/
    │   ├── GameCartridge.Core/
    │   ├── GameCartridge.Windows/
    │   ├── GameCartridge.Launcher/
    │   ├── GameCartridge.Writer/
    │   └── GameCartridge.Cli/
    └── tests/
        ├── GameCartridge.Core.Tests/
        ├── GameCartridge.Windows.Tests/
        └── GameCartridge.Launcher.Tests/

## 2. Core Interfaces

```csharp
public interface ICartridgeReader
{
    Task<CartridgeReadResult> ReadAsync(
        string rootPath,
        CancellationToken cancellationToken);
}

public interface ICartridgeValidator
{
    ValidationResult Validate(Cartridge cartridge);
}

public interface IGameLauncher
{
    string OriginType { get; }

    bool CanLaunch(GameOrigin origin);

    Task<LaunchResult> LaunchAsync(
        GameOrigin origin,
        CancellationToken cancellationToken);
}
```

## 3. Domain Models

```csharp
public sealed record Cartridge(
    int FormatVersion,
    string CartridgeId,
    GameInfo Game,
    GameOrigin Origin,
    ArtworkInfo Artwork,
    AudioInfo? Audio,
    AppearanceInfo? Appearance);

public sealed record GameInfo(
    string Name,
    string? Description,
    string? Developer,
    string? Publisher,
    int? ReleaseYear,
    string? Genre);

public sealed record GameOrigin(
    string Type,
    string Id);

public sealed record ArtworkInfo(
    string Banner);

public sealed record AudioInfo(
    string Insert);

public sealed record AppearanceInfo(
    string? PrimaryColor,
    string? SecondaryColor,
    string? AccentColor);
```

## 4. Result Types

Do not use exceptions as normal control flow for invalid cartridges.

Recommended result types:

```csharp
public enum CartridgeStatus
{
    Loaded,
    Invalid,
    Unsupported,
    Unavailable,
    ReadError
}
```

A result should contain a stable error code and user-facing message.

## 5. Service Responsibilities

### DeviceMonitor

Only responsible for Windows notifications.

It must not know anything about JSON, artwork or Steam.

### CartridgeDetector

Determines whether a volume is a GCS cartridge.

### CartridgeReader

Reads the cartridge filesystem and creates the domain model.

### CartridgeValidator

Validates schema and resource references.

### CartridgeSessionManager

Owns the active physical cartridge session.

### ArtworkService

Loads local/cached artwork.

### SoundService

Plays insertion/removal sounds.

### GameLauncherRegistry

Selects an `IGameLauncher` implementation.

### ConfigurationService

Loads trusted local launcher configuration.

## 6. Dependency Direction

    Launcher UI
        ↓
    Application Services
        ↓
    Core
        ↑
    Windows / Launchers / Filesystem adapters

Core must not depend on Avalonia or Windows APIs.

## 7. Threading

Windows device events may arrive on a UI or native callback context.

The implementation must marshal application state changes onto the Avalonia UI dispatcher.

Never update Avalonia controls directly from a native Windows callback.

## 8. Logging

Use structured logging.

Suggested levels:

- Trace — device events and internal transitions.
- Debug — cartridge parsing and launcher selection.
- Information — cartridge inserted/removed and game launched.
- Warning — malformed optional assets.
- Error — failed reads, launcher failures and unexpected exceptions.

Do not log secrets or unnecessary personal information.

## 9. Persistence

Persist only application state that is useful:

- last cartridge;
- known cartridge IDs;
- play counts, if enabled;
- user preferences;
- trusted direct-game mappings.

Do not persist raw floppy contents unnecessarily.

## 10. Shutdown

On shutdown:

1. unregister Windows notifications;
2. cancel active operations;
3. stop audio;
4. close UI;
5. flush logs;
6. exit.

## 11. Testing Seams

All Windows and filesystem dependencies must be injectable.

The Core test suite must be runnable on non-Windows systems where practical.
