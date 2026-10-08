# GCS-011 — Command-Line Interface

Executable:

    GameCartridge.Cli.exe

## 1. Validate

    gcartridge validate A:\

Exit codes:

    0 = valid
    1 = invalid
    2 = unsupported
    3 = I/O error

## 2. Inspect

    gcartridge inspect A:\

Output should include:

    Cartridge ID
    Game
    Origin
    Identifier
    Artwork
    Audio
    Format version

## 3. Validate Directory

    gcartridge validate ./Cyberpunk2077

Used before physical writing.

## 4. Preview

    gcartridge preview ./Cyberpunk2077

Launches a preview UI without requiring physical media.

## 5. Create

    gcartridge create \
        --name "Cyberpunk 2077" \
        --origin steam \
        --id 1091500 \
        --banner banner.jpg \
        --sound insert.wav \
        --cartridge CP2077-001

## 6. Write

    gcartridge write A:\ ./Cyberpunk2077

The command must perform the same validation as the GUI Writer.

## 7. List

    gcartridge list A:\

Shows the files and cartridge metadata.

## 8. No Automatic Execution

The CLI must never execute programs contained on the floppy merely because they are present.
