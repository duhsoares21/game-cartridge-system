# GCS-005 — Windows Device and Media Detection

## 1. Purpose

Detect physical floppy media insertion/removal without polling.

## 2. Primary Mechanism

The launcher uses the Windows window-message mechanism:

    WM_DEVICECHANGE

Relevant notifications include:

    DBT_DEVICEARRIVAL
    DBT_DEVICEREMOVECOMPLETE

The application should inspect the broadcast structure and accept only volume/media events relevant to configured drives.

## 3. Hidden Window

A resident launcher may create a lightweight message-only/native window dedicated to receiving device notifications.

Conceptually:

    NativeDeviceWindow
          ↓
    DeviceEventTranslator
          ↓
    IDeviceEventSink
          ↓
    CartridgeSessionManager

The rest of the application must not know about Win32 message structures.

## 4. Native Layer Contract

```csharp
public interface IDeviceMonitor : IDisposable
{
    event EventHandler<DeviceArrivalEventArgs> DeviceArrived;
    event EventHandler<DeviceRemovalEventArgs> DeviceRemoved;

    void Start();
    void Stop();
}
```

The Windows implementation translates Win32 messages into application events.

## 5. Arrival Processing

On arrival:

1. Receive `WM_DEVICECHANGE`.
2. Confirm `DBT_DEVICEARRIVAL`.
3. Confirm the notification represents a volume/media event.
4. Resolve the affected drive.
5. Check whether the drive is configured/eligible.
6. Wait briefly only if necessary for the filesystem to become readable.
7. Read `GCART\cartridge.json`.
8. Validate the cartridge.
9. Create session.
10. Notify UI.

The implementation must not use a recurring polling timer.

## 6. Startup Scan

Because a cartridge may already be inserted before the application starts, perform one startup scan.

This is not considered polling.

The scan happens once during initialization.

## 7. Removal Processing

On `DBT_DEVICEREMOVECOMPLETE`:

1. Resolve affected drive.
2. Compare it with active cartridge.
3. If it matches, close the cartridge session.
4. Stop any cartridge-specific audio.
5. Update UI to empty state.

Never assume removal means the same media will immediately return.

## 8. Race Conditions

The floppy may be removed between:

    event received
        ↓
    filesystem access

All cartridge I/O must therefore tolerate:

- file not found;
- sharing violation;
- IO exception;
- device unavailable.

These are normal physical-media conditions.

## 9. Duplicate Events

Windows may produce events that are not directly useful to the application.

The session manager should de-duplicate based on:

    drive + cartridgeId + insertion session

Do not launch or play the insertion sound twice because duplicate notifications arrive.

## 10. Drive Configuration

Default eligible drives:

    A:
    B:

Users may configure another drive.

The application should verify that a configured drive is removable/floppy-like where practical, but it should not make physical-drive detection a hard requirement for testing.

## 11. Test Adapter

Provide a fake device monitor:

```csharp
fake.RaiseArrival("A:");
fake.RaiseRemoval("A:");
```

This allows complete session testing without a physical floppy.
