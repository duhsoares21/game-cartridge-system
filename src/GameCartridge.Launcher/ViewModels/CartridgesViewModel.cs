using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using GameCartridge.Core.Session;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

public enum CollectionSort
{
    Recent,
    Name,
    MostPlayed
}

/// <summary>Texts and extra actions that tell the Cartridges tab and the Virtual Carts tab apart.</summary>
public sealed record CollectionArea(string Title, string Subtitle, string ItemName, string EmptyTitle, string EmptyText)
{
    public static CollectionArea Cartridges { get; } = new("CARTRIDGE COLLECTION",
        "Every cartridge read on this PC. Insert a cartridge, or open a virtual one, to play it.", "CARTRIDGE",
        "NO CARTRIDGES YET", "Cartridges appear here after they are read for the first time.");

    public static CollectionArea VirtualCarts { get; } = new("VIRTUAL CARTS",
        "Cartridges in a file: no floppy needed. Open one here or double-click it in Explorer.", "VIRTUAL CART",
        "NO VIRTUAL CARTS YET", "Create one in the Cartridge Writer, or right-click a game in Cartridges and choose Create virtual cart.");
}

/// <summary>Buttons of the Virtual Carts tab.</summary>
public sealed record VirtualCartActions(ICommand New, ICommand OpenFile, ICommand OpenFolder);

/// <summary>A tab with cartridges (all of them, or the virtual carts), as a grid of floppies or a shelf of spines.</summary>
public sealed class CartridgesViewModel : ObservableObject
{
    private List<CartridgeCardViewModel> _all = [];
    private string _search = "";
    private CollectionSort _sort = CollectionSort.Recent;
    private bool _isShelf;

    public CartridgesViewModel(CollectionArea area, VirtualCartActions? actions = null)
    {
        Area = area;
        Actions = actions;
        SortRecentCommand = new RelayCommand(() => Sort = CollectionSort.Recent);
        SortNameCommand = new RelayCommand(() => Sort = CollectionSort.Name);
        SortPlayedCommand = new RelayCommand(() => Sort = CollectionSort.MostPlayed);
        ShowGridCommand = new RelayCommand(() => IsShelf = false);
        ShowShelfCommand = new RelayCommand(() => IsShelf = true);
    }

    public CollectionArea Area { get; }

    public VirtualCartActions? Actions { get; }

    public bool HasActions => Actions is not null;

    public ObservableCollection<CartridgeCardViewModel> Items { get; } = [];

    public ICommand SortRecentCommand { get; }

    public ICommand SortNameCommand { get; }

    public ICommand SortPlayedCommand { get; }

    public ICommand ShowGridCommand { get; }

    public ICommand ShowShelfCommand { get; }

    public string SearchText
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value ?? ""))
                Apply();
        }
    }

    public CollectionSort Sort
    {
        get => _sort;
        set
        {
            if (!SetProperty(ref _sort, value))
                return;

            OnPropertiesChanged(nameof(IsSortRecent), nameof(IsSortName), nameof(IsSortPlayed));
            Apply();
        }
    }

    public bool IsSortRecent => Sort == CollectionSort.Recent;

    public bool IsSortName => Sort == CollectionSort.Name;

    public bool IsSortPlayed => Sort == CollectionSort.MostPlayed;

    public bool IsShelf
    {
        get => _isShelf;
        set
        {
            if (SetProperty(ref _isShelf, value))
                OnPropertyChanged(nameof(IsGrid));
        }
    }

    public bool IsGrid => !IsShelf;

    /// <summary>No cartridge has ever been read.</summary>
    public bool IsEmpty => _all.Count == 0;

    /// <summary>Cartridges exist but none matches the search.</summary>
    public bool IsNoMatch => _all.Count > 0 && Items.Count == 0;

    public bool HasItems => Items.Count > 0;

    public string CountText => _all.Count == 1 ? $"1 {Area.ItemName}" : $"{_all.Count} {Area.ItemName}S";

    public void SetItems(IEnumerable<CartridgeCardViewModel> items)
    {
        _all = items.ToList();
        foreach (var item in _all)
            _ = item.Cartridge.EnsureImagesAsync();
        Apply();
    }

    private void Apply()
    {
        IEnumerable<CartridgeCardViewModel> query = _all;
        var search = SearchText.Trim();
        if (search.Length > 0)
        {
            query = query.Where(c =>
                c.Cartridge.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                c.Cartridge.CartridgeId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                c.Cartridge.PlatformsText.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (c.IsVirtual && "virtual cart".Contains(search, StringComparison.OrdinalIgnoreCase)) ||
                (c.Cartridge.Genre?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        query = Sort switch
        {
            CollectionSort.Name => query.OrderBy(c => c.Cartridge.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Cartridge.CartridgeId),
            CollectionSort.MostPlayed => query.OrderByDescending(c => c.Cartridge.Source.PlayCount).ThenByDescending(c => c.Cartridge.Source.LastPlayedUtc),
            _ => query.OrderByDescending(c => c.IsActive).ThenByDescending(c => c.Cartridge.Source.LastSeenUtc)
        };

        Items.Clear();
        foreach (var item in query)
            Items.Add(item);

        OnPropertiesChanged(nameof(IsEmpty), nameof(IsNoMatch), nameof(HasItems), nameof(CountText));
    }
}

public sealed class CartridgeCardViewModel(CartridgeViewModel cartridge, DriveSlot? slot, ICommand open, ICommand? remove = null) : ObservableObject
{
    public CartridgeViewModel Cartridge { get; } = cartridge;

    /// <summary>Drive the cartridge is inserted in, or null.</summary>
    public string? Drive { get; } = slot?.Drive;

    public bool IsActive => Drive is not null;

    public string DriveText { get; } = slot is null ? "" : slot.IsVirtual ? "LOADED" : $"IN DRIVE {slot.Drive}";

    /// <summary>The cartridge was opened from (or is) a virtual cart file.</summary>
    public bool IsVirtual => Cartridge.Source.IsVirtual;

    /// <summary>Saves a cartridge read from a disk as a virtual cart. Null when it already is one.</summary>
    public ICommand? CreateVirtualCommand { get; init; }

    public bool CanCreateVirtual => CreateVirtualCommand is not null;

    /// <summary>Selects the virtual cart file in Explorer.</summary>
    public ICommand? ShowFileCommand { get; init; }

    public bool CanShowFile => ShowFileCommand is not null;

    public string RemoveText { get; init; } = "Remove from collection";

    public string PlaysText => Cartridge.Source.PlayCount switch
    {
        0 => "Never played",
        1 => "Played once",
        var n => $"Played {n} times"
    } + (Cartridge.Source.LastPlayedUtc is { } last ? $" · last {last.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)}" : "");

    public ICommand OpenCommand { get; } = open;

    /// <summary>Removes the cartridge from the collection (after confirmation).</summary>
    public ICommand RemoveCommand { get; } = remove ?? new RelayCommand(() => { });
}
