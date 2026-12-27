using System.Windows.Input;
using Avalonia.Threading;
using GameCartridge.Core.Config;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Session;
using GameCartridge.Core.Virtual;
using GameCartridge.Launcher.Mvvm;
using GameCartridge.Production;

namespace GameCartridge.Launcher.ViewModels;

public enum FooterKind
{
    Idle,
    Busy,
    Ok,
    Error
}

public enum LauncherTab
{
    Game,
    Cartridges,
    VirtualCarts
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
    private readonly Dictionary<string, CartridgeViewModel> _virtualCartViewModels = new(StringComparer.OrdinalIgnoreCase);
    private IWindowHost? _host;
    private IReadOnlyList<DriveSlot> _slots = [];
    private long _lastSequence;
    private string? _presentedDrive;
    private int _removedGeneration;
    private int _virtualRefreshGeneration;
    private LauncherTab _tab = LauncherTab.Game;
    private string _footerText = "No cartridge detected";
    private FooterKind _footerKind = FooterKind.Idle;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;

        ReadCartridgeCommand = new RelayCommand(ReadCartridge);
        ShowGameCommand = new RelayCommand(() => Tab = LauncherTab.Game);
        ShowCartridgesCommand = new RelayCommand(() => Tab = LauncherTab.Cartridges);
        ShowVirtualCartsCommand = new RelayCommand(() => Tab = LauncherTab.VirtualCarts);
        CancelLaunchCommand = new RelayCommand(() => _services.Launch.Cancel());
        MinimizeCommand = new RelayCommand(() => MinimizeRequested?.Invoke(this, EventArgs.Empty));

        Game = new GameViewModel(new AsyncRelayCommand(PlayAsync), ReadCartridgeCommand,
            HasVirtualCarts ? ShowVirtualCartsCommand : null, new RelayCommand(() => _services.Sessions.EjectVirtualCart()));
        Cartridges = new CartridgesViewModel(CollectionArea.Cartridges);
        VirtualCarts = new CartridgesViewModel(CollectionArea.VirtualCarts, new VirtualCartActions(
            new RelayCommand(NewVirtualCart),
            new AsyncRelayCommand(PickVirtualCartAsync),
            new RelayCommand(() => _host?.ShowInExplorer(_services.VirtualCarts!.Folder))));
        Launch = new LaunchViewModel(CancelLaunchCommand, MinimizeCommand);

        _services.Sessions.SlotsChanged += OnSlotsChanged;
        _services.Sessions.CartridgeInserted += OnCartridgeInserted;
        _services.Sessions.CartridgeRemoved += OnCartridgeRemoved;
        _services.Library.Changed += OnLibraryChanged;
        if (_services.VirtualCarts is { } virtualCarts)
            virtualCarts.Changed += OnVirtualCartsChanged;
        _services.Launch.StateChanged += OnLaunchStateChanged;
        _services.Launch.LaunchFailed += OnLaunchFailed;
    }

    public event EventHandler? MinimizeRequested;

    public GameViewModel Game { get; }

    public CartridgesViewModel Cartridges { get; }

    public CartridgesViewModel VirtualCarts { get; }

    public LaunchViewModel Launch { get; }

    public DialogViewModel Dialog { get; } = new();

    public ToastViewModel Toast { get; } = new();

    public ICommand ReadCartridgeCommand { get; }

    public ICommand ShowGameCommand { get; }

    public ICommand ShowCartridgesCommand { get; }

    public ICommand ShowVirtualCartsCommand { get; }

    /// <summary>False in preview mode, which never touches the real collection.</summary>
    public bool HasVirtualCarts => _services.VirtualCarts is not null;

    public ICommand CancelLaunchCommand { get; }

    public ICommand MinimizeCommand { get; }

    public string VersionText => $"GCS v{_services.Version}";

    public LauncherTab Tab
    {
        get => _tab;
        set
        {
            if (SetProperty(ref _tab, value))
                OnPropertiesChanged(nameof(IsGameTab), nameof(IsCartridgesTab), nameof(IsVirtualCartsTab));
        }
    }

    public bool IsGameTab => Tab == LauncherTab.Game;

    public bool IsCartridgesTab => Tab == LauncherTab.Cartridges;

    public bool IsVirtualCartsTab => Tab == LauncherTab.VirtualCarts;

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
        ReloadVirtualCarts();
        _services.Sessions.Start();
    }

    public void Dispose()
    {
        _services.Sessions.SlotsChanged -= OnSlotsChanged;
        _services.Sessions.CartridgeInserted -= OnCartridgeInserted;
        _services.Sessions.CartridgeRemoved -= OnCartridgeRemoved;
        _services.Library.Changed -= OnLibraryChanged;
        if (_services.VirtualCarts is { } virtualCarts)
            virtualCarts.Changed -= OnVirtualCartsChanged;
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
                Tab = LauncherTab.Game;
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
                ? $"{name} was removed from {slot.DisplayName}. The game keeps running; insert the cartridge to play it again from the launcher."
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

        Game.ShowRemoved(slot.IsVirtual ? "VIRTUAL CART EJECTED" : "CARTRIDGE REMOVED");
        _presentedDrive = null;
        UpdateFooter();
        var generation = ++_removedGeneration;
        DispatcherTimer.RunOnce(() =>
        {
            if (generation == _removedGeneration && Game.IsRemoved)
                PresentFallback();
        }, RemovedScreenTime);
    }

    private void OnVirtualCartsChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        // Copying or saving a file raises several notifications: reload once, after the last one.
        var generation = ++_virtualRefreshGeneration;
        DispatcherTimer.RunOnce(() =>
        {
            if (generation == _virtualRefreshGeneration)
                ReloadVirtualCarts();
        }, TimeSpan.FromMilliseconds(400));
    });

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
            if (shown.Source.IsVirtual)
            {
                Dialog.Show("VIRTUAL CART NOT FOUND",
                    $"The virtual cart of {shown.Title} is no longer at {shown.Source.VirtualPath}.\nOpen the file from its new place, or insert the {shown.Title} cartridge.");
                return;
            }

            if (loaded.Count == 0)
            {
                Dialog.Show("INSERT CARTRIDGE", $"Insert the {shown.Title} cartridge to play.");
                return;
            }

            var other = loaded.MaxBy(s => s.Sequence)!;
            var otherName = other.Cartridge!.Cartridge.Game.Name;
            Dialog.Show("DIFFERENT CARTRIDGE INSERTED",
                $"The cartridge in {other.DisplayName} is {otherName}, not {shown.Title}.\nInsert the {shown.Title} cartridge, or play the game on the inserted disk.",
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
            Game.ShowLoaded(vm, slot.DisplayName, BuildOrigins(vm), slot.IsVirtual);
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
        Tab = LauncherTab.Game;
        if (FindLoadedSlot(cartridge.CartridgeId) is null && FindVirtualCart(cartridge) is { } file)
            OpenVirtualCart(file);
        else
            PresentCached(cartridge);
    }

    // ---- virtual carts ----

    /// <summary>Opens a <c>.vcart</c> file (double-click in Explorer, Virtual Carts tab, collection).</summary>
    public void OpenVirtualCart(string path)
    {
        // Opening the cart that is already open only shows it; the file is not read again.
        if (_slots.FirstOrDefault(s => s.IsVirtual && s.IsLoaded) is { } slot && SamePath(slot.VirtualPath, path) && File.Exists(path))
        {
            if (!_services.Launch.IsActive)
                Tab = LauncherTab.Game;
            PresentSlot(slot);
            return;
        }

        _services.Sessions.OpenVirtualCart(path);
    }

    public void ShowWriterNotFound() => Toast.Show("WRITER NOT FOUND", "GameCartridge.Writer.exe is not next to the launcher.");

    private void NewVirtualCart()
    {
        if (_host?.OpenWriter() != true)
            ShowWriterNotFound();
    }

    private async Task PickVirtualCartAsync()
    {
        if (_host is not null && await _host.PickVirtualCartAsync() is { } file)
            OpenVirtualCart(file);
    }

    /// <summary>The cart's own file, or another virtual cart of the same cartridge (moved file, or a disk that has one).</summary>
    private string? FindVirtualCart(CachedCartridge cartridge) =>
        File.Exists(cartridge.VirtualPath)
            ? cartridge.VirtualPath
            : _services.VirtualCarts?.Items.FirstOrDefault(v => v.Cartridge.CartridgeId.Equals(cartridge.CartridgeId, StringComparison.OrdinalIgnoreCase) && File.Exists(v.Path))?.Path;

    private async void ReloadVirtualCarts()
    {
        if (_services.VirtualCarts is not { } catalog)
            return;

        try
        {
            var opened = _services.Library.GetAll().Select(c => c.VirtualPath).OfType<string>().ToList();
            await Task.Run(() => catalog.RefreshAsync(opened));
            RefreshCartridges();
        }
        catch (Exception ex)
        {
            _services.Log.Error(Category, "Could not list the virtual carts", ex);
        }
    }

    private async Task CreateVirtualCartAsync(CachedCartridge cartridge, bool overwrite = false)
    {
        var name = cartridge.Cartridge.Game.Name;
        var target = _services.VirtualCarts!.GetPathFor(name, cartridge.CartridgeId);
        if (File.Exists(target) && !overwrite)
        {
            Dialog.Show("REPLACE VIRTUAL CART?", $"{Path.GetFileName(target)} already exists.",
                new DialogButton("REPLACE", true, () => _ = CreateVirtualCartAsync(cartridge, overwrite: true)),
                new DialogButton("CANCEL", false, () => { }));
            return;
        }

        try
        {
            var result = await Task.Run(() => VirtualCartBuilder.BuildAsync(cartridge.Folder, target, _services.Log));
            if (!result.IsLoaded)
            {
                Dialog.Show("COULD NOT CREATE", string.Join("\n", result.Errors.Select(e => e.Message)));
                return;
            }
        }
        catch (Exception ex) when (VirtualCartCatalog.IsFileProblem(ex))
        {
            _services.Log.Error(Category, "Could not create the virtual cart", ex);
            Dialog.Show("COULD NOT CREATE", ex.Message);
            return;
        }

        _host?.VirtualCartChanged(target);
        Tab = LauncherTab.VirtualCarts;
        Toast.Show("VIRTUAL CART CREATED", target);
        ReloadVirtualCarts();
    }

    private void RequestDelete(VirtualCart cart)
    {
        Dialog.Show("DELETE VIRTUAL CART?", $"Move {Path.GetFileName(cart.Path)} to the Recycle Bin?\nThe game stays in the Cartridges tab.",
            new DialogButton("DELETE", true, () =>
            {
                if (_slots.Any(s => SamePath(s.VirtualPath, cart.Path)))
                    _services.Sessions.EjectVirtualCart();
                if (_host?.Recycle(cart.Path) != true)
                    Dialog.Show("COULD NOT DELETE", $"{cart.Path} is in use or protected.");
                ReloadVirtualCarts();
            }),
            new DialogButton("CANCEL", false, () => { }));
    }

    private static bool SamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void RequestRemove(CachedCartridge cartridge)
    {
        var title = cartridge.Cartridge.Game.Name;
        if (FindLoadedSlot(cartridge.CartridgeId) is { IsVirtual: true })
        {
            Dialog.Show("VIRTUAL CART OPEN", $"{title} ({cartridge.CartridgeId}) is open. Eject it first, then remove it from the collection.",
                new DialogButton("EJECT", true, () => _services.Sessions.EjectVirtualCart()),
                new DialogButton("CANCEL", false, () => { }));
            return;
        }

        if (FindLoadedSlot(cartridge.CartridgeId) is { } slot)
        {
            Dialog.Show("CARTRIDGE IN DRIVE",
                $"{title} ({cartridge.CartridgeId}) is in drive {slot.Drive}. Remove the disk first, then remove it from the collection.");
            return;
        }

        Dialog.Show("REMOVE FROM COLLECTION?",
            $"Remove {title} ({cartridge.CartridgeId}) from this PC's collection? Its cached artwork and play statistics are deleted.\n" +
            (cartridge.IsVirtual ? "The virtual cart file is not deleted: opening it again adds it back." : "The floppy itself is not changed: inserting it again adds it back."),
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

    private CartridgeViewModel GetCartridgeViewModel(CachedCartridge cartridge) =>
        GetViewModel(_cartridgeViewModels, cartridge.CartridgeId, cartridge);

    /// <summary>Reuses the view model (and its decoded images) while nothing it shows has changed.</summary>
    private CartridgeViewModel GetViewModel(Dictionary<string, CartridgeViewModel> cache, string key, CachedCartridge cartridge)
    {
        if (cache.TryGetValue(key, out var existing) &&
            existing.Source.VirtualPath == cartridge.VirtualPath &&
            existing.Source.ContentVersion == cartridge.ContentVersion &&
            existing.Source.PlayCount == cartridge.PlayCount &&
            existing.Source.LastPlayedUtc == cartridge.LastPlayedUtc)
            return existing;

        var created = new CartridgeViewModel(cartridge, _services.Log);
        cache[key] = created;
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
                s.IsLoaded ? s.Cartridge!.Cartridge.Game.Name.ToUpperInvariant() : s.IsBusy ? "READING..." : s.IsVirtual ? "UNKNOWN FILE" : "UNKNOWN DISK",
                s.Drive == _presentedDrive,
                new RelayCommand(() =>
                {
                    var current = _slots.FirstOrDefault(x => x.Drive == s.Drive);
                    if (current is not null)
                        PresentSlot(current);
                }),
                compact: _slots.Count > 2))
            .ToList();
        Game.SetDrives(chips);
    }

    private void RefreshCartridges()
    {
        var known = _services.Library.GetAll();
        var cards = known
            .Select(c => new CartridgeCardViewModel(
                GetCartridgeViewModel(c),
                FindLoadedSlot(c.CartridgeId),
                new RelayCommand(() => OpenFromCollection(c)),
                new RelayCommand(() => RequestRemove(c)))
            {
                CreateVirtualCommand = HasVirtualCarts && FindVirtualCart(c) is null ? new AsyncRelayCommand(() => CreateVirtualCartAsync(c)) : null,
                ShowFileCommand = File.Exists(c.VirtualPath) ? new RelayCommand(() => _host?.ShowInExplorer(c.VirtualPath!)) : null
            })
            .ToList();
        Cartridges.SetItems(cards);

        if (_services.VirtualCarts is not { } catalog)
            return;

        VirtualCarts.SetItems(catalog.Items.Select(v =>
        {
            // Statistics belong to the cartridge, wherever it was played from.
            var seen = known.FirstOrDefault(c => string.Equals(c.CartridgeId, v.Cartridge.CartridgeId, StringComparison.OrdinalIgnoreCase));
            var source = seen is null ? v.Cartridge : v.Cartridge with { LastSeenUtc = seen.LastSeenUtc, PlayCount = seen.PlayCount, LastPlayedUtc = seen.LastPlayedUtc };
            return new CartridgeCardViewModel(
                GetViewModel(_virtualCartViewModels, v.Path, source),
                _slots.FirstOrDefault(s => s.IsLoaded && SamePath(s.VirtualPath, v.Path)),
                new RelayCommand(() => OpenVirtualCart(v.Path)),
                new RelayCommand(() => RequestDelete(v)))
            {
                ShowFileCommand = new RelayCommand(() => _host?.ShowInExplorer(v.Path)),
                RemoveText = "Delete virtual cart"
            };
        }));
    }

    private void UpdateFooter()
    {
        var busy = _slots.FirstOrDefault(s => s.IsBusy);
        var presented = _presentedDrive is null ? null : _slots.FirstOrDefault(s => s.Drive == _presentedDrive);
        var anyLoaded = _slots.FirstOrDefault(s => s.IsLoaded);

        (FooterText, FooterKind) = (busy, presented, anyLoaded) switch
        {
            ({ } b, _, _) => (b.IsVirtual ? "Opening virtual cart" : $"Reading cartridge in {b.Drive}", FooterKind.Busy),
            (_, { State: CartridgeState.Error } e, _) => (e.IsVirtual ? "Invalid virtual cart" : $"Invalid disk in {e.Drive}", FooterKind.Error),
            (_, { IsLoaded: true } p, _) => ($"Cartridge connected  ·  {p.DisplayName}  ·  valid structure", FooterKind.Ok),
            (_, _, { } l) => ($"Cartridge connected  ·  {l.DisplayName}", FooterKind.Ok),
            _ when _slots.Any(s => s.State == CartridgeState.Error) => ("Invalid disk inserted", FooterKind.Error),
            _ => ("No cartridge detected", FooterKind.Idle)
        };
    }
}
