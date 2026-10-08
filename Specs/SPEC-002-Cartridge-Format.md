# GCS-002 — Physical Cartridge Format Specification

**Format:** GCS Cartridge v1  
**Physical medium:** FAT12 3½-inch floppy  
**Preferred capacity:** 1.44 MB

## 1. Directory Layout

Every cartridge uses:

    A:\
    └── GCART\
        ├── cartridge.json
        ├── banner.jpg
        └── insert.wav

Optional root files are ignored by the launcher.

## 2. Required Files

`cartridge.json` — required metadata.

`banner.jpg` — required v1 artwork fallback.

`insert.wav` — optional insertion sound.

Recommended sound:
- PCM WAV
- 44.1 kHz
- 16-bit
- mono or stereo
- ≤ 3 seconds
- ≤ 512 KB

## 3. cartridge.json

Example:

```json
{
  "formatVersion": 1,
  "cartridgeId": "CP2077-001",
  "game": {
    "name": "Cyberpunk 2077",
    "description": "Welcome to Night City."
  },
  "origin": {
    "type": "steam",
    "id": "1091500"
  },
  "artwork": {
    "banner": "banner.jpg"
  },
  "audio": {
    "insert": "insert.wav"
  }
}
```

## 4. Root Fields

- `formatVersion` — integer, required.
- `cartridgeId` — unique physical cartridge identifier, required.
- `game` — metadata object, required.
- `origin` — launcher information, required.
- `artwork` — artwork references, required.
- `audio` — optional audio references.

## 5. Game Object

Required:
- `name`

Optional:
- `description`
- `developer`
- `publisher`
- `releaseYear`
- `genre`

## 6. Origin

Supported v1:
- `steam`
- `xbox`
- `epic`
- `direct`

Example:

```json
"origin": {
  "type": "steam",
  "id": "1091500"
}
```

The cartridge stores a logical ID, not a provider-specific URI.

## 7. Direct Games

Use a trusted local logical identifier:

```json
"origin": {
  "type": "direct",
  "id": "quake"
}
```

Local configuration maps `quake` to a trusted executable path.

Do not allow the floppy to directly dictate arbitrary executable paths.

## 8. Artwork

```json
"artwork": {
  "banner": "banner.jpg"
}
```

Paths are relative to `A:\GCART\`.

Paths must not:
- start with a drive letter;
- start with `\\`;
- contain `..`.

## 9. Capacity Budget

Recommended:

    cartridge.json     < 10 KB
    banner.jpg        < 700 KB
    insert.wav        < 300 KB
    TOTAL             < 1 MB

The Writer rejects packages over the configured budget.

## 10. Validation

A cartridge is valid when:
1. `GCART` exists.
2. `cartridge.json` exists.
3. JSON parses.
4. Version is supported.
5. Cartridge ID is non-empty.
6. Game name is non-empty.
7. Origin type is supported.
8. Origin ID is non-empty.
9. Referenced artwork exists.
10. Referenced audio exists when specified.
11. Paths remain inside `GCART`.

## 11. Compatibility

Unknown JSON properties should be ignored.

Major incompatible versions should be rejected with a clear unsupported-version message.

## 12. Virtual Cartridge

A directory can represent a cartridge during development:

    Cyberpunk2077/
    └── GCART/
        ├── cartridge.json
        ├── banner.jpg
        └── insert.wav

The CLI should validate these before physical writing.
