# GCS-007 — Avalonia UI Specification

## 1. Visual Principle

The UI should feel like a physical console/cartridge interface rather than an enterprise utility.

It must remain simple.

Primary action:

    PLAY

## 2. Main States

### Empty

    No cartridge inserted.

Optional message:

    INSERT A GAME CARTRIDGE

### Loading

    READING CARTRIDGE...

### Loaded

Display:

- banner;
- game name;
- origin;
- description;
- cartridge ID;
- Play button.

### Error

Display:
- error title;
- short explanation;
- optional technical detail behind an expandable section.

## 3. View Model

```csharp
public sealed class CartridgeViewModel
{
    public string Title { get; }
    public string Origin { get; }
    public string CartridgeId { get; }
    public string? Description { get; }
    public Uri? Banner { get; }
    public bool CanPlay { get; }

    public Task PlayAsync();
}
```

## 4. Layout

Recommended:

    Window
      └── Content
          ├── Banner
          ├── Title
          ├── Origin
          ├── Description
          ├── Cartridge ID
          └── Play Button

## 5. Artwork

The banner should preserve aspect ratio.

Use letterboxing rather than distortion.

A high-resolution cached image should be preferred when available.

Fallback:

    cartridge's banner.jpg

## 6. Theming

If `appearance` is present, use it to derive accent colors.

Do not allow arbitrary cartridge colors to make text unreadable.

Provide a contrast-safe fallback theme.

## 7. Insertion Animation

Recommended sequence:

1. window appears;
2. artwork fades/scales in;
3. title appears;
4. origin appears;
5. Play button becomes active.

Keep the animation short.

Target:

    250–500 ms

## 8. Sound Timing

Insertion sound should begin after the cartridge has been validated.

Do not play the sound for random USB device insertion.

## 9. Window Behavior

Preferred:
- resizable;
- remember last size;
- optional borderless/fullscreen mode;
- optional always-on-top;
- optional tray-only idle mode.

## 10. Accessibility

Support:
- keyboard navigation;
- Enter = Play;
- Escape = close/minimize as configured;
- visible focus state;
- readable contrast;
- scalable UI.

## 11. Removal UI

When the active cartridge is removed:

    CARTRIDGE REMOVED

Then transition to:

    INSERT A GAME CARTRIDGE
