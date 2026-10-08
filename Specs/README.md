# Game Cartridge System — Complete Specification Set

This archive contains the complete current specification set for the Game Cartridge System.

## Documents

- SPEC-001-Platform.md — product and runtime architecture
- SPEC-002-Cartridge-Format.md — physical cartridge filesystem and metadata format
- SPEC-003-Artwork-and-Physical-Production.md — labels, dimensions and print workflow
- SPEC-004-Implementation-Architecture.md — C# architecture and contracts
- SPEC-005-Windows-Device-Detection.md — WM_DEVICECHANGE/media detection
- SPEC-006-Cartridge-State-Machine.md — runtime state machine
- SPEC-007-Avalonia-UI.md — launcher UI
- SPEC-008-Launcher-Adapters.md — Steam/Xbox/Epic/direct abstraction
- SPEC-009-Configuration.md — local configuration and persistence
- SPEC-010-Cartridge-Writer.md — physical cartridge creation
- SPEC-011-CLI.md — command-line tooling
- SPEC-012-Testing-and-Quality.md — tests and hardware QA
- SPEC-013-Deployment-and-Operations.md — installation and operation
- SPEC-014-Development-Roadmap.md — implementation phases
- SPEC-015-Product-Decisions.md — decisions that amend the specs above (takes precedence): format, UI, launch flow, stores, Writer, labels, collection

The system treats a physical floppy as a game cartridge identity. The actual game remains installed on the PC/platform.

Security principle: the floppy is data, not executable software.
