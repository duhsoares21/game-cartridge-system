# GCS-002 — Physical Cartridge Format Specification

**Format:** GCS Cartridge v1 (revised 2026-10-08, see SPEC-015)  
**Physical medium:** FAT12 3½-inch floppy  
**Preferred capacity:** 1.44 MB (1,457,664 usable bytes)

## 1. Directory Layout

Every cartridge uses:

    A:\
    └── GCART\
        ├── cartridge.json   required
        ├── banner.jpg       required — 1850 × 500 px (3.7:1)
        ├── label.jpg        required — 660 × 510 px (floppy sticker)
        ├── logo.png         required — transparent PNG, up to 1200 × 400 px
        ├── bg.jpg           optional — 1920 × 1080 px (launch screen)
        └── theme.mp3        optional — audio (sfx or bgm)

File names are free; `cartridge.json` references them. Files may live in sub-folders of `GCART`.
Files outside `GCART` are ignored by the launcher.

## 2. Files

| Asset | Required | Formats | Recommended size | Used for |
|---|---|---|---|---|
| metadata | yes | `cartridge.json` (UTF-8) | < 10 KB | everything |
| banner | yes | `.jpg` `.jpeg` `.png` | 1850 × 500 px, ≤ 250 KB | top of the Game screen |
| label | yes | `.jpg` `.jpeg` `.png` | 660 × 510 px, ≤ 100 KB | sticker on the floppy drawing (Cartridges tab) |
| logo | yes | `.png` with alpha | ≤ 1200 × 400 px, ≤ 150 KB | launch screen |
| background | no | `.jpg` `.jpeg` `.png` | 1920 × 1080 px, ≤ 300 KB | launch screen (default image when absent) |
| audio | no | `.wav` `.mp3` `.m4a` `.aac` `.wma` | ≤ 600 KB | insertion sound or background music |

The launcher checks the file signature of images (JPEG/PNG). A single asset may not exceed 3 MB.

## 3. cartridge.json

```json
{
  "formatVersion": 1,
  "cartridgeId": "STARFIELD-001",
  "game": {
    "name": "Starfield",
    "description": "Beyond the reaches of known space, humanity ventures into the unknown.",
    "developer": "Bethesda Game Studios",
    "publisher": "Bethesda Softworks",
    "releaseDate": "2023-09-06",
    "genre": "Action / RPG"
  },
  "origin": {
    "platforms": ["steam", "xbox"],
    "ids": ["1716740", "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game"]
  },
  "artwork": {
    "banner": "banner.jpg",
    "label": "label.jpg",
    "logo": "logo.png",
    "background": "bg.jpg"
  },
  "audio": {
    "file": "theme.mp3",
    "mode": "bgm",
    "volume": 0.8
  },
  "appearance": {
    "primaryColor": "#FFFFFF",
    "secondaryColor": "#0B1A33",
    "accentColor": "#4EA1FF"
  }
}
```

Property names are matched case-insensitively. Unknown properties are ignored.

## 4. Root Fields

| Field | Required | Rule |
|---|---|---|
| `formatVersion` | yes | integer; `1`. Higher versions are rejected as unsupported. |
| `cartridgeId` | yes | 1–64 chars: letters, digits, `.` `_` `-`; must start with a letter or digit. Unique per physical disk. |
| `game` | yes | object, §5 |
| `origin` | yes | object, §6 |
| `artwork` | yes | object, §8 |
| `audio` | no | object, §9 |
| `appearance` | no | object, §10 |

## 5. Game Object

| Field | Required | Rule |
|---|---|---|
| `name` | yes | ≤ 128 chars |
| `description` | no | ≤ 1000 chars |
| `developer` | no | ≤ 128 chars |
| `publisher` | no | ≤ 128 chars |
| `releaseDate` | no | `YYYY`, `YYYY-MM` or `YYYY-MM-DD` |
| `genre` | no | ≤ 128 chars, free text (e.g. `Action / RPG`) |

Invalid optional values produce a warning and are ignored.

## 6. Origin

A game may be sold on several stores. `platforms` and `ids` are parallel arrays:
`ids[i]` is the identifier of the game on `platforms[i]`.

```json
"origin": {
  "platforms": ["steam", "xbox", "epic"],
  "ids": ["1716740", "BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game", "<EpicAppName>"]
}
```

| Platform | `id` format | Example |
|---|---|---|
| `steam` | numeric AppID | `1091500` |
| `xbox` | AUMID `PackageFamilyName!AppId` | `BethesdaSoftworks.ProjectGold_3275kfvn8vcwc!Game` |
| `epic` | Epic AppName | `Fortnite` |
| `direct` | logical name resolved by local configuration | `quake` |

Rules:
- both arrays are required, non-empty, at most 16 entries, same length;
- unknown platforms are skipped with a warning; at least one supported platform is required;
- a platform listed twice keeps its first entry;
- the cartridge stores logical IDs only, never URIs or executable paths.

The launcher detects on which listed platforms the game is **installed** and offers a store
selector when there is more than one.

## 7. Direct Games

`direct` IDs are resolved through `%LOCALAPPDATA%\GameCartridge\database\direct-games.json`.
The floppy can never dictate an executable path.

## 8. Artwork

Paths are relative to `GCART\` and must not:
- start with a drive letter, `\`, `/` or `\\`;
- contain `:` or a `..` segment;
- end a segment with `.` or a space.

`logo` must be a PNG. The other images may be JPEG or PNG.

## 9. Audio

| Field | Required | Rule |
|---|---|---|
| `file` | yes (inside `audio`) | `.wav` `.mp3` `.m4a` `.aac` `.wma` |
| `mode` | no | `sfx` (default) — played once after the cartridge is shown; `bgm` — looped while the cartridge stays inserted |
| `volume` | no | 0.0–1.0 (default 1.0), multiplied by the user's volume |

No cartridge sound plays while a game is launching or running. `bgm` resumes when the game exits
if the cartridge is still inserted. A referenced audio file must exist.

## 10. Appearance

`primaryColor`, `secondaryColor`, `accentColor`: `#RRGGBB`, all optional.
`accentColor` colours the floppy drawing and the launcher accents. The launcher adjusts colours
that would make text unreadable.

## 11. Capacity Budget

    cartridge.json     < 10 KB
    banner             ≤ 250 KB
    label              ≤ 100 KB
    logo               ≤ 150 KB
    background         ≤ 300 KB
    audio              ≤ 600 KB
    TOTAL              ≤ 1.40 MB

For background music prefer MP3/M4A, mono, 64–96 kbps.

## 12. Validation

A cartridge is valid when:
1. `GCART` exists.
2. `cartridge.json` exists and is at most 64 KB.
3. JSON parses.
4. Version is supported.
5. Cartridge ID is valid.
6. Game name is non-empty.
7. `platforms`/`ids` are consistent and at least one platform is supported.
8. Each origin ID matches its platform format.
9. Referenced artwork exists, is non-empty and has the right image signature.
10. Referenced audio exists when specified.
11. Paths remain inside `GCART`.

## 13. Virtual Cartridge

A directory can represent a cartridge during development:

    Starfield/
    └── GCART/
        ├── cartridge.json
        └── ...

Validate with `GameCartridge.Cli validate ./Starfield` before writing a floppy.
