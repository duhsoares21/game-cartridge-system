# GCS-008 — Game Launcher Adapter Specification

## 1. Purpose

Abstract distribution-platform-specific launch behavior from the cartridge format and UI.

## 2. Interface

```csharp
public interface IGameLauncher
{
    string OriginType { get; }

    bool CanLaunch(GameOrigin origin);

    Task<LaunchResult> LaunchAsync(
        GameOrigin origin,
        CancellationToken cancellationToken);
}
```

## 3. Registry

```csharp
public interface IGameLauncherRegistry
{
    IGameLauncher? Resolve(GameOrigin origin);
}
```

## 4. Steam

Input:

```json
"origin": {
  "type": "steam",
  "id": "1091500"
}
```

The Steam adapter constructs the Steam protocol URI:

    steam://rungameid/<APP_ID>

Use `ProcessStartInfo` with shell execution so Windows resolves the URI through the installed handler.

The adapter must not require Steam-specific UI code elsewhere.

## 5. Xbox/Microsoft

The Xbox adapter encapsulates the Windows/Xbox-specific URI or activation mechanism.

The cartridge stores only the logical identifier.

Provider-specific syntax must not leak into `cartridge.json`.

## 6. Epic

The Epic adapter encapsulates Epic's launch protocol.

The cartridge stores the logical Epic game identifier.

## 7. Direct

The direct adapter accepts a trusted logical ID.

Example:

    "type": "direct"
    "id": "quake"

The trusted local configuration maps this ID to an executable.

## 8. Missing Provider

If a provider is unavailable:

    GAME PLATFORM UNAVAILABLE

Example:

    Steam is not available on this PC.

## 9. Launch Errors

Normalize provider errors into:

- `ProviderNotInstalled`
- `GameNotFound`
- `InvalidIdentifier`
- `LaunchDenied`
- `LaunchFailed`
- `Unknown`

The UI should not expose raw exceptions.

## 10. Future Adapters

Architecture should allow:

- GOG;
- Ubisoft Connect;
- EA;
- Battle.net;
- DOSBox;
- RetroArch;
- custom scripts, subject to security policy.

## 11. Security

Provider adapters may launch installed applications or trusted protocols.

They must not execute arbitrary files from the floppy.
