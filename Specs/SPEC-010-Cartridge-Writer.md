# GCS-010 — Cartridge Writer Specification

## 1. Purpose

The Writer creates and validates physical game cartridges.

## 2. Workflow

    Select Game
         ↓
    Select Origin
         ↓
    Enter ID
         ↓
    Select Banner
         ↓
    Select Insert Sound
         ↓
    Assign Cartridge ID
         ↓
    Validate
         ↓
    Select Drive
         ↓
    Write
         ↓
    Verify
         ↓
    Cartridge Complete

## 3. Writer UI

Example:

    GAME CARTRIDGE WRITER

    Game:        Cyberpunk 2077
    Origin:      Steam
    Identifier:  1091500

    Banner:      cyberpunk.jpg
    Sound:       insert.wav

    Cartridge:   CP2077-001

    Target:      A:
    Capacity:    1.44 MB
    Required:    742 KB

                 [ VALIDATE ]

                 [ WRITE ]

## 4. Preflight

Before writing:

- verify drive;
- verify media;
- verify filesystem;
- verify free space;
- validate JSON;
- validate artwork;
- validate audio;
- validate cartridge ID.

## 5. Writing

The Writer should create:

    GCART/

Then write:

    cartridge.json
    banner.jpg
    insert.wav

Only include optional files when configured.

## 6. Verification

After writing, read the files back and verify:

- JSON parses;
- hash/length matches source;
- artwork exists;
- audio exists;
- cartridge ID matches.

## 7. Formatting

The Writer may offer optional floppy formatting.

Formatting should be an explicit destructive action requiring confirmation.

## 8. Rewriting

Rewriting an existing cartridge requires explicit confirmation.

Example:

    Cartridge CP2077-001 already exists.

    [ CANCEL ] [ OVERWRITE ]

## 9. Templates

The Writer should support saved game templates.

Example:

    Cyberpunk 2077
    Steam
    Banner
    Sound
    Theme colors

Then new physical cartridge numbers can be generated:

    CP2077-001
    CP2077-002
    CP2077-003

## 10. Preview

The Writer should display the final launcher preview before writing.

It should also show a physical label preview in a future version.
