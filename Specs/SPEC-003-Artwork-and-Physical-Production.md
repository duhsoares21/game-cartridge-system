# GCS-003 — Artwork & Physical Production Manual

## 1. Purpose

Each game receives a custom physical floppy. The label communicates the game's identity, platform/origin, and cartridge number.

## 2. Physical Dimensions

Standard 3½-inch floppy dimensions are approximately:

    90 × 94 mm

A commonly measured front label area is approximately:

    69.85 × 53.975 mm
    2.75 × 2.125 inches

Treat this as a design reference, not a guarantee for every disk manufacturer. Measure the actual floppy before mass production.

## 3. Primary Label Canvas

Design at:

    69.85 × 53.975 mm

At 300 DPI:

    ~825 × 638 px

At 600 DPI:

    ~1650 × 1275 px

Preferred master:

    3300 × 2550 px

## 4. Bleed

Recommended bleed:

    1.5 mm

Bleed canvas:

    72.85 × 56.975 mm

Extend background artwork through the bleed.

## 5. Safe Area

Recommended margin:

    2.0 mm

Keep titles, platform, logos, and cartridge numbers inside the safe area.

## 6. Label Layout

Suggested:

    ┌──────────────────────────────────┐
    │          GAME TITLE              │
    │          PLATFORM                │
    │                                  │
    │            KEY ART               │
    │                                  │
    │        CARTRIDGE 001             │
    └──────────────────────────────────┘

Do not force every game into exactly the same visual design.

## 7. Key Art

Maintain a high-resolution 16:9 master, recommended:

    3840 × 2160

Generate separate assets:
- launcher banner;
- physical label crop;
- thumbnail.

Do not simply squash a 16:9 image into the physical label.

## 8. Label Rules

MUST:
- keep important text in safe area;
- print at 100% scale;
- disable printer scaling;
- test-print first.

SHOULD:
- use matte label stock;
- use 300 DPI or higher;
- keep small text above roughly 6 pt;
- avoid structural areas.

DO NOT:
- cover metal shutter;
- cover hub;
- obstruct write-protect switch;
- place important information on edges.

## 9. Optional Spine

For boxes/shelves:

    ~12–15 mm × 54 mm

Example:

    CYBERPUNK 2077
    STEAM

## 10. Color Variants

Examples:
- Cyberpunk 2077 — yellow/black
- DOOM — red/black
- Sonic Mania — blue
- Fallout — yellow/blue
- Starfield — white/blue
- Halo — green

Cartridge appearance can optionally be encoded:

```json
"appearance": {
  "primaryColor": "#FCEE0A",
  "secondaryColor": "#111111",
  "accentColor": "#00F0FF"
}
```

## 11. Launcher Theme

Appearance metadata may influence the launcher theme, but readability always wins.

## 12. Sound Production

Recommended:
- 0.5–2 seconds;
- maximum 3 seconds;
- WAV PCM;
- 44.1 kHz;
- 16-bit.

The sound acts as an audio identity for the cartridge.

For distributed products, use original or properly licensed sounds.

## 13. Asset Production Structure

    Cyberpunk2077/
    ├── master/
    │   ├── keyart.psd
    │   └── source-assets/
    ├── launcher/
    │   └── banner.jpg
    ├── physical/
    │   ├── label-front.pdf
    │   ├── label-front.png
    │   └── label-spine.pdf
    ├── audio/
    │   └── insert.wav
    └── cartridge/
        └── GCART/

## 14. Print Workflow

1. Obtain/create master key art.
2. Create launcher artwork.
3. Create physical label crop.
4. Add title.
5. Add origin.
6. Add cartridge number.
7. Export PNG/PDF.
8. Print one test.
9. Measure print.
10. Apply to sacrificial floppy.
11. Verify clearance.
12. Produce final labels.

## 15. Collection Standard

Every physical cartridge should have:
- unique cartridge ID;
- game title;
- origin;
- numbering;
- custom artwork;
- optional insertion sound.

Examples:

    CP2077-001
    DOOM-001
    SONIC-001
    STARFIELD-001

The same game may have multiple physical cartridges.

## 16. Philosophy

The floppy is not pretending to contain the game.

It is the game's physical identity.

    PHYSICAL CARTRIDGE
          │
          ▼
    DIGITAL GAME
          │
          ▼
       PLATFORM
          │
          ▼
        GAME
