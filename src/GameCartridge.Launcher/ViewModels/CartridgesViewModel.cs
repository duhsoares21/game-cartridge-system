using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

public enum CollectionSort
{
    Recent,
    Name,
    MostPlayed
}

/// <summary>The Cartridges tab: every cartridge ever read on this PC, as a grid of floppies or a shelf of spines.</summary>
public sealed class CartridgesViewModel : ObservableObject
{
    private List<CartridgeCardViewModel> _all = [];
    private string _search = "";
    private CollectionSort _sort = CollectionSort.Recent;
    private bool _isShelf;

    public CartridgesViewModel()
    {
        SortRecentCommand = new RelayCommand(() => Sort = CollectionSort.Recent);
        SortNameCommand = new RelayCommand(() => Sort = CollectionSort.Name);
        SortPlayedCommand = new RelayCommand(() => Sort = CollectionSort.MostPlayed);
        ShowGridCommand = new RelayCommand(() => IsShelf = false);
        ShowShelfCommand = new RelayCommand(() => IsShelf = true);
    }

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

    public string CountText => _all.Count == 1 ? "1 CARTRIDGE" : $"{_all.Count} CARTRIDGES";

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

public sealed class CartridgeCardViewModel(CartridgeViewModel cartridge, string? drive, ICommand open, ICommand? remove = null) : ObservableObject
{
    public CartridgeViewModel Cartridge { get; } = cartridge;

    /// <summary>Drive the cartridge is inserted in, or null.</summary>
    public string? Drive { get; } = drive;

    public bool IsActive => Drive is not null;

    public string DriveText => Drive is null ? "" : $"IN DRIVE {Drive}";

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
