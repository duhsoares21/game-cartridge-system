using System.Windows.Input;
using Avalonia.Media.Imaging;
using GameCartridge.Core.Model;
using GameCartridge.Launcher.Mvvm;
using GameCartridge.Production;

namespace GameCartridge.Writer.ViewModels;

public sealed record PlatformOption(string Id, string Name)
{
    public Avalonia.Media.Geometry Icon => GameCartridge.Launcher.Infrastructure.PlatformIcons.Get(Id);

    public static IReadOnlyList<PlatformOption> All { get; } =
        Platforms.Supported.Select(p => new PlatformOption(p, Platforms.DisplayName(p))).ToList();

    public override string ToString() => Name;
}

public sealed class OriginRowViewModel : ObservableObject
{
    private PlatformOption _platform;
    private string _id;
    private string _status = "";

    public OriginRowViewModel(string platform, string id, Action changed, Action<OriginRowViewModel> remove)
    {
        _platform = PlatformOption.All.FirstOrDefault(p => p.Id == platform) ?? PlatformOption.All[0];
        _id = id;
        Changed = changed;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    private Action Changed { get; }

    public IReadOnlyList<PlatformOption> Options => PlatformOption.All;

    public PlatformOption Platform
    {
        get => _platform;
        set
        {
            if (SetProperty(ref _platform, value))
            {
                OnPropertyChanged(nameof(IdHint));
                Changed();
            }
        }
    }

    public string Id
    {
        get => _id;
        set
        {
            if (SetProperty(ref _id, value))
                Changed();
        }
    }

    public string IdHint => Platform.Id switch
    {
        Platforms.Steam => "AppID, e.g. 1091500",
        Platforms.Xbox => "AUMID, e.g. Publisher.Game_8wekyb3d8bbwe!App",
        Platforms.Epic => "AppName, e.g. Fortnite",
        _ => "logical name, e.g. quake"
    };

    /// <summary>Whether the game is installed on this platform on this PC.</summary>
    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public ICommand RemoveCommand { get; }
}

/// <summary>One artwork or audio file chosen by the user.</summary>
public sealed class AssetSlotViewModel : ObservableObject
{
    private string? _path;
    private string _info = "";
    private string? _advice;
    private Bitmap? _thumbnail;

    public AssetSlotViewModel(string title, string requirement, bool required, bool isImage, Func<AssetSlotViewModel, Task> browse, Action changed)
    {
        Title = title;
        Requirement = requirement;
        IsRequired = required;
        IsImage = isImage;
        BrowseCommand = new AsyncRelayCommand(() => browse(this));
        ClearCommand = new RelayCommand(() => Path = null);
        Changed = changed;
    }

    private Action Changed { get; }

    public string Title { get; }

    public string Requirement { get; }

    public bool IsRequired { get; }

    public bool IsImage { get; }

    public ICommand BrowseCommand { get; }

    public ICommand ClearCommand { get; }

    public string? Path
    {
        get => _path;
        set
        {
            if (!SetProperty(ref _path, value))
                return;

            OnPropertiesChanged(nameof(FileName), nameof(HasFile));
            Refresh();
            Changed();
        }
    }

    public bool HasFile => Path is not null;

    public string FileName => Path is null ? (IsRequired ? "Required — choose a file" : "Optional") : System.IO.Path.GetFileName(Path);

    public string Info
    {
        get => _info;
        private set => SetProperty(ref _info, value);
    }

    public string? Advice
    {
        get => _advice;
        private set
        {
            if (SetProperty(ref _advice, value))
                OnPropertyChanged(nameof(HasAdvice));
        }
    }

    public bool HasAdvice => Advice is not null;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    /// <summary>Expected size, used for advice: (width, height, maximumOnly, maxKb).</summary>
    public (int Width, int Height, bool MaximumOnly, int MaxKb)? Recommendation { get; init; }

    private void Refresh()
    {
        Thumbnail = null;
        Advice = null;
        if (Path is null || !File.Exists(Path))
        {
            Info = "";
            return;
        }

        var bytes = new FileInfo(Path).Length;
        if (!IsImage)
        {
            Info = $"{bytes / 1024.0:0.#} KB";
            Advice = bytes > 600 * 1024 ? "Large for a floppy: prefer MP3/M4A, mono, 64–96 kbps." : null;
            return;
        }

        var facts = ImageProbe.Inspect(Path);
        if (facts is null)
        {
            Info = "Not a readable image";
            return;
        }

        Info = $"{facts.Width} × {facts.Height} · {facts.Bytes / 1024.0:0.#} KB";
        if (Recommendation is { } r)
            Advice = ImageProbe.Advise(facts, r.Width, r.Height, r.MaximumOnly, r.MaxKb * 1024L);

        try
        {
            using var stream = File.OpenRead(Path);
            Thumbnail = Bitmap.DecodeToWidth(stream, 160);
        }
        catch (Exception)
        {
            Thumbnail = null;
        }
    }
}

public sealed record IssueRow(bool IsError, string Text);

public sealed record DriveOption(string Drive, string Text)
{
    public string Root => Drive + "\\";

    public override string ToString() => Text;
}
