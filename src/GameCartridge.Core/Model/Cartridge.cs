namespace GameCartridge.Core.Model;

/// <summary>
/// A physical game cartridge as described by <c>GCART\cartridge.json</c>.
/// The cartridge identifies a game; it never contains the game itself.
/// </summary>
public sealed record Cartridge(
    int FormatVersion,
    string CartridgeId,
    GameInfo Game,
    IReadOnlyList<GameOrigin> Origins,
    ArtworkInfo Artwork,
    AudioInfo? Audio,
    AppearanceInfo? Appearance)
{
    /// <summary>True when both cartridges point at the same game on at least one platform.</summary>
    public bool IsSameGameAs(Cartridge other) =>
        Origins.Any(o => other.Origins.Contains(o));
}

public sealed record GameInfo(
    string Name,
    string? Description,
    string? Developer,
    string? Publisher,
    ReleaseDate? ReleaseDate,
    string? Genre);

/// <summary>
/// One store/platform where the game can be launched from.
/// <see cref="Type"/> is always lower-case (see <see cref="Platforms"/>).
/// </summary>
public sealed record GameOrigin(string Type, string Id);

/// <summary>Artwork file names, relative to the <c>GCART</c> folder.</summary>
public sealed record ArtworkInfo(
    string Banner,
    string Label,
    string Logo,
    string? Background);

public enum AudioMode
{
    /// <summary>Played once after the cartridge is presented.</summary>
    Sfx,

    /// <summary>Looped while the cartridge stays inserted.</summary>
    Bgm
}

public sealed record AudioInfo(string File, AudioMode Mode, double Volume);

public sealed record AppearanceInfo(
    string? PrimaryColor,
    string? SecondaryColor,
    string? AccentColor);
