namespace GameCartridge.Core.Session;

/// <summary>State of the media in one drive (see SPEC-006).</summary>
public enum CartridgeState
{
    NoCartridge,
    Detecting,
    Reading,
    Validating,
    Loaded,
    Removing,
    Error
}

/// <summary>
/// Legal transitions of a drive slot. Launch/run state is tracked separately by the launch
/// session, because a game keeps running after its cartridge is removed.
/// </summary>
public static class CartridgeStateMachine
{
    private static readonly Dictionary<CartridgeState, CartridgeState[]> Allowed = new()
    {
        [CartridgeState.NoCartridge] = [CartridgeState.Detecting],
        [CartridgeState.Detecting] = [CartridgeState.Reading, CartridgeState.NoCartridge, CartridgeState.Error, CartridgeState.Removing],
        [CartridgeState.Reading] = [CartridgeState.Validating, CartridgeState.Error, CartridgeState.Removing, CartridgeState.NoCartridge],
        [CartridgeState.Validating] = [CartridgeState.Loaded, CartridgeState.Error, CartridgeState.Removing, CartridgeState.NoCartridge],
        [CartridgeState.Loaded] = [CartridgeState.Removing, CartridgeState.Detecting],
        [CartridgeState.Error] = [CartridgeState.Detecting, CartridgeState.Removing, CartridgeState.NoCartridge],
        [CartridgeState.Removing] = [CartridgeState.NoCartridge]
    };

    public static bool CanTransition(CartridgeState from, CartridgeState to) =>
        Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    /// <summary>True while media is being processed (a new arrival for the drive is a duplicate).</summary>
    public static bool IsBusy(CartridgeState state) =>
        state is CartridgeState.Detecting or CartridgeState.Reading or CartridgeState.Validating;
}
