# GCS-014 — Development Roadmap

## Phase 0 — Proof of Concept

Goal: prove the physical interaction.

Implement:
- Windows device detection;
- A: drive recognition;
- cartridge.json reader;
- Steam launch;
- simple console/log output.

Success:

    Insert floppy
       ↓
    detect
       ↓
    read AppID
       ↓
    Steam opens

## Phase 1 — Core Cartridge

Implement:
- full JSON model;
- validation;
- banner;
- insertion sound;
- state machine;
- virtual cartridge fixtures.

Success:

    Insert floppy
       ↓
    game presentation appears

## Phase 2 — Avalonia Launcher

Implement:
- polished UI;
- themes;
- animation;
- Play button;
- tray mode;
- keyboard accessibility.

Success:

    Insert floppy
       ↓
    game-specific launcher appears

## Phase 3 — Writer

Implement:
- Writer UI;
- validation;
- formatting;
- writing;
- verification;
- templates.

Success:

    Configure game
       ↓
    Insert blank floppy
       ↓
    WRITE
       ↓
    physical cartridge works

## Phase 4 — Multiple Origins

Implement:
- Steam;
- Xbox/Microsoft;
- Epic;
- Direct.

Success:

    same launcher
        +
    different cartridge origin
        =
    correct provider launch

## Phase 5 — Physical Collection

Implement:
- artwork templates;
- label generator;
- cartridge numbering;
- collection database;
- virtual preview.

## Phase 6 — Polish

Potential:
- cartridge shelf;
- collection browser;
- richer themes;
- process tracking;
- game screenshots;
- custom transitions;
- physical-label PDF generation.

## Recommended First Milestone

Do not start with the Writer or elaborate UI.

Build this first:

    USB FLOPPY
         ↓
    WM_DEVICECHANGE
         ↓
       A:
         ↓
    cartridge.json
         ↓
    steam://rungameid/<id>

Once that works reliably, the rest is presentation and tooling.
