using System.Windows.Input;
using Avalonia.Threading;
using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Session;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

public enum FooterKind
{
    Idle,
    Busy,
    Ok,
    Error
}

/// <summary>
/// Decides what the launcher shows: which cartridge is presented, when to switch screens,
/// play sounds, bring the window forward and how Play behaves.
/// </summary>
public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private const string Category = "UI";
    private static readonly TimeSpan RemovedScreenTime = TimeSpan.FromSeconds(1.6);
    private static readonly TimeSpan InsertSoundDelay = TimeSpan.FromMilliseconds(450);

    private readonly AppServices _services;
    private readonly Dictionary<string, CartridgeViewModel> _cartridgeViewModels = new(StringComparer.OrdinalIgnoreCase);
    private IWindowHost? _host;
    private IReadOnlyList<DriveSlot> _slots = [];
    private long _lastSequence;
    private string? _presentedDrive;
    private int _removedGeneration;
    private bool _isGameTab = true;
    private string _footerText = "No cartridge detected";
    private FooterKind _footerKind = FooterKind.Idle;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;

        ReadCartridgeCommand = new RelayCommand(ReadCartridge);
        ShowGameCommand = new RelayCommand(() => IsGameTab = true);
        ShowCartridgesCommand = new RelayCommand(() => IsGameTab = false);
        CancelLaunchCommand = new RelayCommand(() => _services.Launch.Cancel());
        MinimizeCommand = new RelayCommand(() => MinimizeRequested?.Invoke(this, EventArgs.Empty));

        Game = new GameViewModel(new AsyncRelayCommand(PlayAsync), ReadCartridgeCommand);
        Cartridges = new CartridgesViewModel();
        Launch = new LaunchViewModel(CancelLaunchCommand, MinimizeCommand);

        _services.Sessions.SlotsChanged += OnSlotsChanged;
        _services.Sessions.CartridgeInserted += OnCartridgeInserted;
        _services.Sessions.CartridgeRemoved += OnCartridgeRemoved;
        _services.Library.Changed += OnLibraryChanged;
        _services.Launch.StateChanged += OnLaunchStateChanged;
        _services.Launch.LaunchFailed += OnLaunchFailed;
    }

    public event EventHandler? MinimizeRequested;

    public GameViewModel Game { get; }

    public CartridgesViewModel Cartridges { get; }

    public LaunchViewModel Launch { get; }

    public DialogViewModel Dialog { get; } = new();

    public ToastViewModel Toast { get; } = new();

    public ICommand ReadCartridgeCommand { get; }

    public ICommand ShowGameCommand { get; }

    public ICommand ShowCartridgesCommand { get; }

    public ICommand CancelLaunchCommand { get; }

    public ICommand MinimizeCommand { get; }

    public string VersionText => $"GCS v{_services.Version}";

    public bool IsGameTab
    {
        get => _isGameTab;
        set
        {
            if (SetProperty(ref _isGameTab, value))
                OnPropertyChanged(nameof(IsCartridgesTab));
        }
    }

    public bool IsCartridgesTab => !IsGameTab;

    public string FooterText
    {
        get => _footerText;
        private set => SetProperty(ref _footerText, value);
    }

    public FooterKind FooterKind
    {
        get => _footerKind;
        private set
        {
            if (SetProperty(ref _footerKind, value))
                OnPropertiesChanged(nameof(IsFooterIdle), nameof(IsFooterBusy), nameof(IsFooterOk), nameof(IsFooterError));
        }
    }

    public bool IsFooterIdle => FooterKind == FooterKind.Idle;

    public bool IsFooterBusy => FooterKind == FooterKind.Busy;

    public bool IsFooterOk => FooterKind == FooterKind.Ok;

    public bool IsFooterError => FooterKind == FooterKind.Error;

    public void Attach(IWindowHost host) => _host = host;

    public void Start()
    {
        RefreshCartridges();
        _services.Sessions.Start();
    }

    public void Dispose()
    {
        _services.Sessions.SlotsChanged -= OnSlotsChanged;
        _services.Sessions.CartridgeInserted -= OnCartridgeInserted;
        _services.Sessions.CartridgeRemoved -= OnCartridgeRemoved;
        _services.Library.Changed -= OnLibraryChanged;
        _services.Launch.StateChanged -= OnLaunchStateChanged;
        _services.Launch.LaunchFailed -= OnLaunchFailed;
    }

    // ---- keyboard ----

    /// <summary>Enter: confirm dialog, otherwise Play.</summary>
    public bool HandleEnter()
    {
        if (Dialog.IsOpen)
        {
            Dialog.Confirm();
            return true;
        }

        if (IsGameTab && Game.IsLoaded && !Launch.IsVisible && Game.PlayCommand.CanExecute(null))
        {
            Game.PlayCommand.Execute(null);
            return true;
        }

        return false;
    }

    /// <summary>Escape: close dialog or cancel a pending launch. Returns false to let the window apply its Escape action.</summary>
    public bool HandleEscape()
    {
        if (Dialog.IsOpen)
        {
            Dialog.Dismiss();
            return true;
        }

        if (Launch.IsVisible)
        {
            _services.Launch.Cancel();
            return true;
        }

        return false;
    }

    // ---- session events (UI thread) ----

    private void OnSlotsChanged(object? sender, IReadOnlyList<DriveSlot> slots)
    {
        _slots = slots;
        var newest = slots.MaxBy(s => s.Sequence);

        if (newest is not null && newest.Sequence > _lastSequence)
        {
            // A new disk went in: follow it.
            _lastSequence = newest.Sequence;
            if (!_services.Launch.IsActive)
                IsGameTab = true;
            PresentSlot(newest);
        }
        else if (_presentedDrive is not null)
        {
            var slot = slots.FirstOrDefault(s => s.Drive == _presentedDrive);
            if (slot is not null)
            {
                if (!Game.IsRemoved)
                    PresentSlot(slot);
            }
            else if (Game.IsReading || Game.IsError)
            {
                // Media left before it became a cartridge: nothing to announce.
                PresentFallback();
            }
        }
        else if (Game.IsLoaded && Game.Cartridge is { } shown && FindLoadedSlot(shown.CartridgeId) is { } nowInserted)
        {
            // The cartridge shown from the collection was just inserted.
            PresentSlot(nowInserted);
        }

        UpdateDriveChips();
        RefreshCartridges();
        UpdateFooter();
    }

    private void OnCartridgeInserted(object? sender, DriveSlot slot)
    {
        _services.Log.Info(Category, "Presenting inserted cartridge", ("drive", slot.Drive), ("cartridgeId", slot.Cartridge?.CartridgeId));
        if (_services.Launch.IsActive)
            return; // Never interrupt a running game; the cartridge is visible once it exits.

        PresentSlot(slot);
        _host?.BringToFront();

        var insertion = slot.InsertionId;
        DispatcherTimer.RunOnce(() =>
        {
            var current = _slots.FirstOrDefault(s => s.Drive == slot.Drive);
            if (current?.InsertionId == insertion && _presentedDrive == slot.Drive && !_services.Launch.IsActive)
                _services.Audio.Present(current.Cartridge, inserted: true, newInsertion: true);
        }, InsertSoundDelay);
    }

    private void OnCartridgeRemoved(object? sender, DriveSlot slot)
    {
        var cartridge = slot.Cartridge!;
        var name = cartridge.Cartridge.Game.Name;
        _services.Audio.StopFor(cartridge.CartridgeId);

        var launchActive = _services.Launch.IsActive;
        if (launchActive || _host?.IsForeground != true)
        {
            var message = launchActive
                ? $"{name} was removed from {slot.Drive}. The game keeps running; insert the cartridge to play it again from the launcher."
                : $"{name} was removed from {slot.Drive}.";
            if (!_services.Notifier.Show("Cartridge removed", message))
                Toast.Show("CARTRIDGE REMOVED", message);
        }

        if (_presentedDrive != slot.Drive)
            return;

        if (launchActive)
        {
            PresentCached(cartridge);
            return;
        }

        Game.ShowRemoved("CARTRIDGE REMOVED");
        _presentedDrive = null;
        UpdateFooter();
        var generation = ++_removedGeneration;
        DispatcherTimer.RunOnce(() =>
        {
            if (generation == _removedGeneration && Game.IsRemoved)
                PresentFallback();
        }, RemovedScreenTime);
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(RefreshCartridges);

    // ---- launch ----

    private async Task PlayAsync()
    {
        var shown = Game.Cartridge;
        if (shown is null || _services.Launch.IsActive)
            return;

        var loaded = _slots.Where(s => s.IsLoaded).ToList();
        var match = loaded.FirstOrDefault(s => string.Equals(s.Cartridge!.CartridgeId, shown.CartridgeId, StringComparison.OrdinalIgnoreCase))
                    ?? loaded.FirstOrDefault(s => s.Cartridge!.Cartridge.IsSameGameAs(shown.Source.Cartridge));

        if (match is null)
        {
            if (loaded.Count == 0)
            {
                Dialog.Show("INSERT CARTRIDGE", $"Insert the {shown.Title} cartridge to play.");
                return;
            }

            var other = loaded.MaxBy(s => s.Sequence)!;
            var otherName = other.Cartridge!.Cartridge.Game.Name;
            Dialog.Show("DIFFERENT CARTRIDGE INSERTED",
                $"The cartridge in {other.Drive} is {otherName}, not {shown.Title}.\nInsert the {shown.Title} cartridge, or play the game on the inserted disk.",
                new DialogButton($"PLAY {otherName.ToUpperInvariant()}", true, () =>
                {
                    PresentSlot(other);
                    Game.PlayCommand.Execute(null);
                }),
                new DialogButton("INSERT CORRECT DISK", false, () => { }));
            return;
        }

        var origin = Game.SelectedOrigin;
        if (origin is null || !origin.IsLaunchable)
        {
            var direct = Game.Origins.FirstOrDefault(o => o.Origin.Type == Platforms.Direct && o.Availability == GameAvailability.NotInstalled);
            if (direct is not null && _services.DirectGames is { } directGames)
            {
                Dialog.Show("LOCATE GAME",
                    $"{shown.Title} is a PC game (\"{direct.Origin.Id}\"). Choose its executable on this computer — the choice is saved only on this PC and is never read from the floppy.",
                    new DialogButton("CHOOSE EXECUTABLE...", true, () => _ = LocateDirectGameAsync(directGames, direct.Origin.Id, match)),
                    new DialogButton("CANCEL", false, () => { }));
                return;
            }

            var reason = origin?.StatusText
                         ?? Game.Origins.FirstOrDefault()?.StatusText
                         ?? "No supported store was found for this game.";
            Dialog.Show("CANNOT PLAY", $"{shown.Title}: {reason}.");
            return;
        }

        _services.Audio.Suspend();
        Game.IsLaunching = true;
        var result = await _services.Launch.StartAsync(match.Cartridge!, origin.Origin);
        if (!result.Success)
            Game.IsLaunching = _services.Launch.IsActive;
    }

    private async Task LocateDirectGameAsync(DirectGamesStore store, string id, DriveSlot slot)
    {
        if (_host is null || await _host.PickExecutableAsync($"Choose the executable for \"{id}\"") is not { } executable)
            return;

        store.Set(id, executable);
        _services.Log.Info(Category, "Direct game mapped", ("id", id), ("executable", executable));
        PresentSlot(slot);
        Toast.Show("GAME LOCATED", $"\"{id}\" → {Path.GetFileName(executable)}. Press Play to start it.");
    }

    private void OnLaunchStateChanged(object? sender, LaunchSnapshot snapshot)
    {
        var cartridge = snapshot.Cartridge is null ? null : GetCartridgeViewModel(snapshot.Cartridge);
        Launch.Apply(snapshot, cartridge);
        Game.IsLaunching = snapshot.State != LaunchState.Idle;

        if (snapshot.State == LaunchState.Idle)
        {
            // Back from the game (or cancelled): background music returns if the disk is still in.
            var shown = Game.Cartridge;
            var slot = shown is null ? null : FindLoadedSlot(shown.CartridgeId);
            _services.Audio.Resume(slot?.Cartridge, inserted: slot is not null);
            if (_presentedDrive is null && !Game.IsLoaded)
                PresentFallback();
        }
    }

    private void OnLaunchFailed(object? sender, LaunchResult result)
    {
        if (result.ErrorCode == LaunchErrorCode.Cancelled)
            return;

        var title = result.ErrorCode switch
        {
            LaunchErrorCode.ProviderNotInstalled => "GAME PLATFORM UNAVAILABLE",
            LaunchErrorCode.GameNotFound => "GAME NOT INSTALLED",
            _ => "LAUNCH FAILED"
        };
        Dialog.Show(title, result.Message ?? "The game could not be started.");
    }

    // ---- presentation ----

    private void PresentSlot(DriveSlot slot)
    {
        _removedGeneration++;
        _presentedDrive = slot.Drive;

        if (slot.IsBusy)
        {
            Game.ShowReading(slot);
            _services.Audio.Present(null, false, false);
        }
        else if (slot.State == CartridgeState.Error)
        {
            Game.ShowError(slot);
            _services.Audio.Present(null, false, false);
        }
        else if (slot.IsLoaded)
        {
            var vm = GetCartridgeViewModel(slot.Cartridge!);
            Game.ShowLoaded(vm, slot.Drive, BuildOrigins(vm));
            if (!_services.Launch.IsActive)
                _services.Audio.Present(slot.Cartridge, inserted: true, newInsertion: false);
        }

        UpdateDriveChips();
        UpdateFooter();
    }

    private void PresentCached(CachedCartridge cartridge)
    {
        if (FindLoadedSlot(cartridge.CartridgeId) is { } slot)
        {
            PresentSlot(slot);
            return;
        }

        _removedGeneration++;
        _presentedDrive = null;
        var vm = GetCartridgeViewModel(cartridge);
        Game.ShowLoaded(vm, null, BuildOrigins(vm));
        _services.Audio.Present(null, false, false);
        UpdateDriveChips();
        UpdateFooter();
    }

    private void PresentFallback()
    {
        var next = _slots.Where(s => s.State != CartridgeState.NoCartridge).MaxBy(s => s.Sequence);
        if (next is not null)
        {
            PresentSlot(next);
            return;
        }

        _presentedDrive = null;
        Game.ShowEmpty();
        _services.Audio.Stop();
        UpdateDriveChips();
        UpdateFooter();
    }

    private void OpenFromCollection(CachedCartridge cartridge)
    {
        IsGameTab = true;
        PresentCached(cartridge);
    }

    private void RequestRemove(CachedCartridge cartridge)
    {
        var title = cartridge.Cartridge.Game.Name;
        if (FindLoadedSlot(cartridge.CartridgeId) is { } slot)
        {
            Dialog.Show("CARTRIDGE IN DRIVE",
                $"{title} ({cartridge.CartridgeId}) is in drive {slot.Drive}. Remove the disk first, then remove it from the collection.");
            return;
        }

        Dialog.Show("REMOVE FROM COLLECTION?",
            $"Remove {title} ({cartridge.CartridgeId}) from this PC's collection? Its cached artwork and play statistics are deleted.\nThe floppy itself is not changed: inserting it again adds it back.",
            new DialogButton("REMOVE", true, () => RemoveFromCollection(cartridge)),
            new DialogButton("CANCEL", false, () => { }));
    }

    private void RemoveFromCollection(CachedCartridge cartridge)
    {
        if (!_services.Library.Remove(cartridge.CartridgeId))
        {
            Dialog.Show("COULD NOT REMOVE", "The cartridge files are in use. Try again in a moment.");
            return;
        }

        _cartridgeViewModels.Remove(cartridge.CartridgeId);
        if (_presentedDrive is null && Game.Cartridge?.CartridgeId == cartridge.CartridgeId)
            PresentFallback();

        RefreshCartridges();
        Toast.Show("REMOVED FROM COLLECTION", $"{cartridge.Cartridge.Game.Name} · {cartridge.CartridgeId}");
    }

    private void ReadCartridge()
    {
        _services.Log.Info(Category, "Manual cartridge scan requested");
        _services.Sessions.RequestScan();
        Toast.Show("READING DRIVES", "Checking the configured drives for a cartridge...");
    }

    // ---- helpers ----

    private DriveSlot? FindLoadedSlot(string cartridgeId) =>
        _slots.FirstOrDefault(s => s.IsLoaded && string.Equals(s.Cartridge!.CartridgeId, cartridgeId, StringComparison.OrdinalIgnoreCase));

    private CartridgeViewModel GetCartridgeViewModel(CachedCartridge cartridge)
    {
        if (_cartridgeViewModels.TryGetValue(cartridge.CartridgeId, out var existing) &&
            existing.Source.ContentVersion == cartridge.ContentVersion &&
            existing.Source.PlayCount == cartridge.PlayCount &&
            existing.Source.LastPlayedUtc == cartridge.LastPlayedUtc)
            return existing;

        var created = new CartridgeViewModel(cartridge, _services.Log);
        _cartridgeViewModels[cartridge.CartridgeId] = created;
        return created;
    }

    private List<OriginOptionViewModel> BuildOrigins(CartridgeViewModel vm) =>
        vm.Source.Cartridge.Origins.Select(origin =>
        {
            var launcher = _services.Launchers.Resolve(origin);
            var availability = launcher?.CheckAvailability(origin) ?? GameAvailability.ProviderMissing;
            return new OriginOptionViewModel(origin, availability, launcher is not null, Game.SelectOrigin);
        }).ToList();

    private void UpdateDriveChips()
    {
        var chips = _slots
            .Where(s => s.State != CartridgeState.NoCartridge)
            .OrderBy(s => s.Drive)
            .Select(s => new DriveChipViewModel(
                s.Drive,
                s.IsLoaded ? s.Cartridge!.Cartridge.Game.Name.ToUpperInvariant() : s.IsBusy ? "READING..." : "UNKNOWN DISK",
                s.Drive == _presentedDrive,
                new RelayCommand(() =>
                {
                    var current = _slots.FirstOrDefault(x => x.Drive == s.Drive);
                    if (current is not null)
                        PresentSlot(current);
                })))
            .ToList();
        Game.SetDrives(chips);
    }

    private void RefreshCartridges()
    {
        var cards = _services.Library.GetAll()
            .Select(c => new CartridgeCardViewModel(
                GetCartridgeViewModel(c),
                FindLoadedSlot(c.CartridgeId)?.Drive,
                new RelayCommand(() => OpenFromCollection(c)),
                new RelayCommand(() => RequestRemove(c))))
            .ToList();
        Cartridges.SetItems(cards);
    }

    private void UpdateFooter()
    {
        var busy = _slots.FirstOrDefault(s => s.IsBusy);
        var presented = _presentedDrive is null ? null : _slots.FirstOrDefault(s => s.Drive == _presentedDrive);
        var anyLoaded = _slots.FirstOrDefault(s => s.IsLoaded);

        (FooterText, FooterKind) = (busy, presented, anyLoaded) switch
        {
            ({ } b, _, _) => ($"Reading cartridge in {b.Drive}", FooterKind.Busy),
            (_, { State: CartridgeState.Error } e, _) => ($"Invalid disk in {e.Drive}", FooterKind.Error),
            (_, { IsLoaded: true } p, _) => ($"Cartridge connected  ·  {p.Drive}  ·  valid structure", FooterKind.Ok),
            (_, _, { } l) => ($"Cartridge connected  ·  {l.Drive}", FooterKind.Ok),
            _ when _slots.Any(s => s.State == CartridgeState.Error) => ("Invalid disk inserted", FooterKind.Error),
            _ => ("No cartridge detected", FooterKind.Idle)
        };
    }
}
