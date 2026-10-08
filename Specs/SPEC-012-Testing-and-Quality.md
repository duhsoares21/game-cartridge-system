# GCS-012 — Testing and Quality Specification

## 1. Test Layers

### Unit Tests

Cover:
- JSON serialization;
- validation;
- path safety;
- origin parsing;
- state transitions;
- configuration;
- cartridge IDs.

### Integration Tests

Cover:
- virtual cartridge directories;
- Writer output;
- Reader/Writer compatibility;
- launcher registry;
- configuration persistence.

### Windows Tests

Cover:
- device event translation;
- drive identification;
- startup scan;
- arrival/removal handling.

### Manual Hardware Tests

Require a real USB floppy drive and real media.

## 2. Cartridge Fixtures

Maintain test fixtures:

    tests/fixtures/
    ├── valid-steam/
    ├── valid-xbox/
    ├── valid-epic/
    ├── valid-direct/
    ├── missing-json/
    ├── invalid-json/
    ├── unsupported-version/
    ├── traversal-path/
    ├── missing-banner/
    └── oversized/

## 3. Critical Tests

### Duplicate Arrival

Two identical arrival events must create one cartridge session.

### Removal During Read

Removing media during JSON/artwork read must produce a clean error and return to `NoCartridge`.

### Removal During UI

Removing media must close the session without crashing.

### Unknown Disk

A normal floppy must not trigger the game launcher.

### Malicious Path

A JSON reference such as:

    ../../program.exe

must be rejected.

### Unknown Origin

The UI must show an unsupported-origin error.

### Already Inserted

Starting the launcher with a cartridge already in the drive must load it.

## 4. Launch Tests

Do not launch real games in normal CI.

Use fake launchers:

```csharp
public sealed class FakeLauncher : IGameLauncher
{
    public bool WasCalled { get; private set; }

    public string OriginType => "fake";

    public bool CanLaunch(GameOrigin origin) => true;

    public Task<LaunchResult> LaunchAsync(
        GameOrigin origin,
        CancellationToken cancellationToken)
    {
        WasCalled = true;
        return Task.FromResult(new LaunchResult(true, null, null));
    }
}
```

## 5. Regression Requirements

Every production bug involving:
- media detection;
- cartridge parsing;
- launcher selection;
- state transitions

must become a regression test.

## 6. Definition of Done

A feature is complete when:
- unit tests pass;
- integration tests pass;
- no unhandled exceptions occur in normal media operations;
- logs are meaningful;
- manual hardware behavior is verified when hardware is relevant.
