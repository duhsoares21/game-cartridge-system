# GCS-009 — Configuration and Persistence Specification

## 1. Configuration Location

Use:

    %LOCALAPPDATA%\\GameCartridge\\

Recommended files:

    config.json
    database\\cartridges.json
    database\\direct-games.json

## 2. config.json

Example:

```json
{
  "drives": ["A:", "B:"],
  "startup": {
    "launchAtLogin": true,
    "minimizeToTray": true
  },
  "ui": {
    "rememberWindowSize": true,
    "alwaysOnTop": false,
    "fullscreen": false
  },
  "audio": {
    "enabled": true,
    "volume": 0.8
  }
}
```

## 3. Drive Configuration

The default should include:

    A:
    B:

Users may remove/add drives.

## 4. Direct Games

Example:

```json
{
  "games": {
    "quake": {
      "executable": "C:\\Games\\Quake\\quake.exe",
      "workingDirectory": "C:\\Games\\Quake"
    }
  }
}
```

The application should validate that the executable exists before enabling Play.

## 5. Cartridge Database

Store observed cartridge metadata and optional local information.

Example:

```json
{
  "cartridges": [
    {
      "cartridgeId": "CP2077-001",
      "firstSeen": "2026-10-06T00:00:00Z",
      "lastSeen": "2026-10-06T00:00:00Z",
      "playCount": 3
    }
  ]
}
```

## 6. Persistence Rules

Do not require the database for basic cartridge operation.

A cartridge must remain usable if the database is deleted.

## 7. Privacy

The application should not upload cartridge data anywhere.

No online account is required for the core system.

## 8. Corruption

If configuration is malformed:

1. log the error;
2. preserve a backup if possible;
3. regenerate safe defaults;
4. continue running.

Never crash the launcher because a preference file is malformed.
