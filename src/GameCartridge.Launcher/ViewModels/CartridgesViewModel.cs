using System.Collections.ObjectModel;
using System.Windows.Input;
using GameCartridge.Launcher.Mvvm;

namespace GameCartridge.Launcher.ViewModels;

/// <summary>The Cartridges tab: every cartridge ever read on this PC.</summary>
public sealed class CartridgesViewModel : ObservableObject
{
    public ObservableCollection<CartridgeCardViewModel> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public string CountText => Items.Count == 1 ? "1 CARTRIDGE" : $"{Items.Count} CARTRIDGES";

    public void SetItems(IEnumerable<CartridgeCardViewModel> items)
    {
        Items.Clear();
        foreach (var item in items)
        {
            Items.Add(item);
            _ = item.Cartridge.EnsureImagesAsync();
        }

        OnPropertiesChanged(nameof(IsEmpty), nameof(CountText));
    }
}

public sealed class CartridgeCardViewModel(CartridgeViewModel cartridge, string? drive, ICommand open) : ObservableObject
{
    public CartridgeViewModel Cartridge { get; } = cartridge;

    /// <summary>Drive the cartridge is inserted in, or null.</summary>
    public string? Drive { get; } = drive;

    public bool IsActive => Drive is not null;

    public string DriveText => Drive is null ? "" : $"IN DRIVE {Drive}";

    public ICommand OpenCommand { get; } = open;
}
