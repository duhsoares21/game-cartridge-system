using GameCartridge.Core.Library;
using GameCartridge.Core.Reading;

namespace GameCartridge.Core.Session;

public enum LoadingStep
{
    None,
    Detecting,
    ReadingMetadata,
    Validating,
    LoadingAssets
}

/// <summary>Immutable snapshot of one eligible drive and the media in it.</summary>
/// <param name="InsertionId">Changes for every new physical insertion; used to de-duplicate events.</param>
/// <param name="Sequence">Monotonic insertion order; the highest is the most recently inserted.</param>
/// <param name="Cartridge">Set when <see cref="State"/> is <see cref="CartridgeState.Loaded"/>.</param>
/// <param name="Failure">Set when <see cref="State"/> is <see cref="CartridgeState.Error"/>.</param>
/// <param name="Progress">0..1 while loading.</param>
public sealed record DriveSlot(
    string Drive,
    CartridgeState State,
    Guid InsertionId,
    long Sequence,
    CachedCartridge? Cartridge,
    CartridgeReadResult? Failure,
    LoadingStep Step,
    double Progress)
{
    /// <summary>Name of the slot that holds the open virtual cart. It is not a drive.</summary>
    public const string VirtualSlot = "VIRTUAL";

    /// <summary>The open <c>.vcart</c> file, or null when this slot is a drive.</summary>
    public string? VirtualPath { get; init; }

    public bool IsVirtual => VirtualPath is not null;

    public string DisplayName => IsVirtual ? "VIRTUAL CART" : Drive;

    public static DriveSlot Empty(string drive) =>
        new(drive, CartridgeState.NoCartridge, Guid.Empty, 0, null, null, LoadingStep.None, 0);

    public bool IsLoaded => State == CartridgeState.Loaded && Cartridge is not null;

    public bool IsBusy => CartridgeStateMachine.IsBusy(State);
}
