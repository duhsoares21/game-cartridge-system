using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GameCartridge.Core.Format;
using GameCartridge.Core.Launching;
using GameCartridge.Core.Library;
using GameCartridge.Core.Logging;
using GameCartridge.Core.Model;
using GameCartridge.Core.Reading;
using GameCartridge.Core.Virtual;
using GameCartridge.Core.IO;
using GameCartridge.Core.Writing;
using GameCartridge.Launcher.Mvvm;
using GameCartridge.Launcher.ViewModels;
using GameCartridge.Production;

namespace GameCartridge.Writer.ViewModels;

/// <summary>What the writer needs from its window and the operating system.</summary>
public interface IWriterHost
{
    Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns);

    Task<string?> PickFolderAsync(string title);

    /// <summary>Shows Windows' Format dialog for the drive. Returns a user-facing result.</summary>
    string FormatDrive(string drive);

    void OpenFolder(string path);

    /// <summary>Opens a virtual cart in the launcher.</summary>
    void PlayVirtualCart(string file) { }

    /// <summary>Tells Explorer that a virtual cart was created or replaced.</summary>
    void VirtualCartChanged(string file) { }
}

public sealed record WriterServices(
    ILog Log,
    TemplateStore Templates,
    CartridgeStager Stager,
    CartridgeWriter Writer,
    ICartridgeLibrary Library,
    IGameLauncherRegistry Launchers,
    Func<IReadOnlyList<DriveOption>> Drives,
    string StagingRoot,
    string Version,
    VirtualCartCatalog VirtualCarts);

public enum PreviewKind
{
    Launcher,
    Floppy,
    Label
}

/// <summary>
/// The Cartridge Writer (SPEC-010): game → origin → artwork → sound → ID → validate → drive → write → verify.
/// Every edit re-stages the cartridge in a temp folder and validates it with the launcher's own reader.
/// </summary>
public sealed class WriterViewModel : ObservableObject
{
    private const string Category = "WriterUI";
    private static readonly TimeSpan ValidateDelay = TimeSpan.FromMilliseconds(450);

    private readonly WriterServices _services;
    private readonly IWriterHost _host;
    private readonly HashSet<string> _writtenIds = new(StringComparer.OrdinalIgnoreCase);
    private string _name = "";
    private string? _description;
    private string? _developer;
    private string? _publisher;
    private string? _releaseDate;
    private string? _genre;
    private bool _audioIsBgm;
    private double _audioVolume = 1.0;
    private string? _accentColor;
    private string? _primaryColor;
    private string? _secondaryColor;
    private string _idPrefix = "";
    private string _cartridgeId = "";
    private string _templateName = "";
    private CartridgeTemplate? _selectedTemplate;
    private DriveOption? _selectedDrive;
    private PreviewKind _preview = PreviewKind.Launcher;
    private StagedCartridge? _staged;
    private bool _isValid;
    private string _sizeText = "";
    private double _sizeFraction;
    private bool _isOverBudget;
    private GameViewModel? _previewGame;
    private CartridgeViewModel? _previewCartridge;
    private Bitmap? _labelPreview;
    private bool _isBusy;
    private string _busyTitle = "";
    private string _busyText = "";
    private double _busyProgress;
    private int _editGeneration;
    private bool _validating;
    private bool _suspendChanges;

    public WriterViewModel(WriterServices services, IWriterHost host)
    {
        _services = services;
        _host = host;

        Banner = Slot("BANNER", "1850 × 500 px · JPG/PNG · ≤ 250 KB", true, true, (1850, 500, false, 250));
        Label = Slot("LABEL (STICKER)", "660 × 510 px · JPG/PNG · ≤ 100 KB", true, true, (660, 510, false, 100));
        Logo = Slot("LOGO", "Transparent PNG · up to 1200 × 400 px", true, true, (1200, 400, true, 150));
        Background = Slot("BACKGROUND", "1920 × 1080 px · JPG/PNG · optional", false, true, (1920, 1080, false, 300));
        Audio = Slot("SOUND", "WAV · MP3 · M4A · AAC · WMA · optional", false, false, null);

        AddOriginCommand = new RelayCommand(() => AddOrigin(Platforms.Steam, ""));
        LabelFromBannerCommand = new AsyncRelayCommand(LabelFromBannerAsync);
        NextNumberCommand = new RelayCommand(AssignNextNumber);
        ValidateCommand = new AsyncRelayCommand(ValidateNowAsync);
        WriteCommand = new AsyncRelayCommand(WriteAsync);
        FormatCommand = new RelayCommand(Format);
        RefreshDrivesCommand = new RelayCommand(RefreshDrives);
        ExportFolderCommand = new AsyncRelayCommand(ExportFolderAsync);
        ExportLabelsCommand = new AsyncRelayCommand(ExportLabelsAsync);
        OpenCartridgeCommand = new AsyncRelayCommand(OpenCartridgeAsync);
        OpenVirtualCartCommand = new AsyncRelayCommand(OpenVirtualCartAsync);
        SaveVirtualCartCommand = new AsyncRelayCommand(SaveVirtualCartAsync);
        NewCommand = new RelayCommand(Reset);
        LoadTemplateCommand = new RelayCommand(LoadTemplate, () => SelectedTemplate is not null);
        SaveTemplateCommand = new RelayCommand(SaveTemplate);
        DeleteTemplateCommand = new RelayCommand(DeleteTemplate, () => SelectedTemplate is not null);
        ShowLauncherPreviewCommand = new RelayCommand(() => Preview = PreviewKind.Launcher);
        ShowFloppyPreviewCommand = new RelayCommand(() => Preview = PreviewKind.Floppy);
        ShowLabelPreviewCommand = new RelayCommand(() => Preview = PreviewKind.Label);

        AddOrigin(Platforms.Steam, "");
        RefreshTemplates();
        RefreshDrives();
    }

    // ---- form ----

    public string VersionText => $"GCS v{_services.Version}";

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value))
                return;

            if (string.IsNullOrWhiteSpace(IdPrefix) || IdPrefix == CartridgeNumbering.SuggestPrefix(_lastNameForPrefix))
            {
                IdPrefix = CartridgeNumbering.SuggestPrefix(value);
                if (string.IsNullOrWhiteSpace(CartridgeId) || CartridgeId.StartsWith(CartridgeNumbering.SuggestPrefix(_lastNameForPrefix) + "-", StringComparison.Ordinal))
                    AssignNextNumber();
            }

            _lastNameForPrefix = value;
            Edited();
        }
    }

    private string _lastNameForPrefix = "";

    public string? Description { get => _description; set { if (SetProperty(ref _description, value)) Edited(); } }

    public string? Developer { get => _developer; set { if (SetProperty(ref _developer, value)) Edited(); } }

    public string? Publisher { get => _publisher; set { if (SetProperty(ref _publisher, value)) Edited(); } }

    public string? ReleaseDate { get => _releaseDate; set { if (SetProperty(ref _releaseDate, value)) Edited(); } }

    public string? Genre { get => _genre; set { if (SetProperty(ref _genre, value)) Edited(); } }

    public ObservableCollection<OriginRowViewModel> Origins { get; } = [];

    public ICommand AddOriginCommand { get; }

    /// <summary>Creates the 660 × 510 sticker from the centre of the banner when there is no dedicated label art.</summary>
    public ICommand LabelFromBannerCommand { get; }

    public AssetSlotViewModel Banner { get; }

    public AssetSlotViewModel Label { get; }

    public AssetSlotViewModel Logo { get; }

    public AssetSlotViewModel Background { get; }

    public AssetSlotViewModel Audio { get; }

    public bool AudioIsBgm
    {
        get => _audioIsBgm;
        set
        {
            if (SetProperty(ref _audioIsBgm, value))
            {
                OnPropertyChanged(nameof(AudioIsSfx));
                Edited();
            }
        }
    }

    public bool AudioIsSfx
    {
        get => !_audioIsBgm;
        set => AudioIsBgm = !value;
    }

    public double AudioVolume { get => _audioVolume; set { if (SetProperty(ref _audioVolume, Math.Round(value, 2))) Edited(); } }

    public string? AccentColor { get => _accentColor; set { if (SetProperty(ref _accentColor, Normalize(value))) Edited(); } }

    public string? PrimaryColor { get => _primaryColor; set { if (SetProperty(ref _primaryColor, Normalize(value))) Edited(); } }

    public string? SecondaryColor { get => _secondaryColor; set { if (SetProperty(ref _secondaryColor, Normalize(value))) Edited(); } }

    public string IdPrefix { get => _idPrefix; set => SetProperty(ref _idPrefix, value.Trim().ToUpperInvariant()); }

    public string CartridgeId { get => _cartridgeId; set { if (SetProperty(ref _cartridgeId, value.Trim())) Edited(); } }

    public ICommand NextNumberCommand { get; }

    // ---- templates ----

    public ObservableCollection<CartridgeTemplate> Templates { get; } = [];

    public CartridgeTemplate? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value))
            {
                ((RelayCommand)LoadTemplateCommand).RaiseCanExecuteChanged();
                ((RelayCommand)DeleteTemplateCommand).RaiseCanExecuteChanged();
                if (value is not null)
                    TemplateName = value.Name;
            }
        }
    }

    public string TemplateName { get => _templateName; set => SetProperty(ref _templateName, value); }

    public ICommand LoadTemplateCommand { get; }

    public ICommand SaveTemplateCommand { get; }

    public ICommand DeleteTemplateCommand { get; }

    public ICommand OpenCartridgeCommand { get; }

    public ICommand OpenVirtualCartCommand { get; }

    public ICommand NewCommand { get; }

    // ---- validation & preview ----

    public ObservableCollection<IssueRow> Issues { get; } = [];

    public bool IsValid { get => _isValid; private set { if (SetProperty(ref _isValid, value)) OnPropertyChanged(nameof(StatusText)); } }

    public string StatusText => IsValid ? "VALID CARTRIDGE" : Issues.Count == 0 ? "NOT VALIDATED" : "NOT READY";

    public string SizeText { get => _sizeText; private set => SetProperty(ref _sizeText, value); }

    public double SizeFraction { get => _sizeFraction; private set => SetProperty(ref _sizeFraction, value); }

    public bool IsOverBudget { get => _isOverBudget; private set => SetProperty(ref _isOverBudget, value); }

    public PreviewKind Preview
    {
        get => _preview;
        set
        {
            if (SetProperty(ref _preview, value))
                OnPropertiesChanged(nameof(IsLauncherPreview), nameof(IsFloppyPreview), nameof(IsLabelPreview));
        }
    }

    public bool IsLauncherPreview => Preview == PreviewKind.Launcher;

    public bool IsFloppyPreview => Preview == PreviewKind.Floppy;

    public bool IsLabelPreview => Preview == PreviewKind.Label;

    public ICommand ShowLauncherPreviewCommand { get; }

    public ICommand ShowFloppyPreviewCommand { get; }

    public ICommand ShowLabelPreviewCommand { get; }

    public GameViewModel? PreviewGame { get => _previewGame; private set { if (SetProperty(ref _previewGame, value)) OnPropertyChanged(nameof(HasPreview)); } }

    public CartridgeViewModel? PreviewCartridge { get => _previewCartridge; private set => SetProperty(ref _previewCartridge, value); }

    public Bitmap? LabelPreview { get => _labelPreview; private set => SetProperty(ref _labelPreview, value); }

    public bool HasPreview => PreviewGame is not null;

    public ICommand ValidateCommand { get; }

    // ---- target & actions ----

    public ObservableCollection<DriveOption> Drives { get; } = [];

    public DriveOption? SelectedDrive { get => _selectedDrive; set => SetProperty(ref _selectedDrive, value); }

    public ICommand RefreshDrivesCommand { get; }

    public ICommand WriteCommand { get; }

    /// <summary>Saves the cartridge as a <c>.vcart</c> file in the virtual carts folder. No floppy needed.</summary>
    public ICommand SaveVirtualCartCommand { get; }

    public ICommand FormatCommand { get; }

    public ICommand ExportFolderCommand { get; }

    public ICommand ExportLabelsCommand { get; }

    public DialogViewModel Dialog { get; } = new();

    public ToastViewModel Toast { get; } = new();

    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public string BusyTitle { get => _busyTitle; private set => SetProperty(ref _busyTitle, value); }

    public string BusyText { get => _busyText; private set => SetProperty(ref _busyText, value); }

    public double BusyProgress { get => _busyProgress; private set => SetProperty(ref _busyProgress, value); }

    // ---- definition ----

    public CartridgeDefinition BuildDefinition() => new()
    {
        CartridgeId = CartridgeId,
        Name = Name,
        Description = Description,
        Developer = Developer,
        Publisher = Publisher,
        ReleaseDate = ReleaseDate,
        Genre = Genre,
        Origins = Origins.Where(o => !string.IsNullOrWhiteSpace(o.Id)).Select(o => new OriginEntry { Platform = o.Platform.Id, Id = o.Id }).ToList(),
        BannerPath = Banner.Path,
        LabelPath = Label.Path,
        LogoPath = Logo.Path,
        BackgroundPath = Background.Path,
        AudioPath = Audio.Path,
        AudioMode = AudioIsBgm ? AudioMode.Bgm : AudioMode.Sfx,
        AudioVolume = AudioVolume,
        AccentColor = AccentColor,
        PrimaryColor = PrimaryColor,
        SecondaryColor = SecondaryColor
    };

    public void Load(CartridgeDefinition definition, string? idPrefix = null)
    {
        _suspendChanges = true;
        try
        {
            _lastNameForPrefix = definition.Name;
            Name = definition.Name;
            Description = definition.Description;
            Developer = definition.Developer;
            Publisher = definition.Publisher;
            ReleaseDate = definition.ReleaseDate;
            Genre = definition.Genre;
            Origins.Clear();
            foreach (var origin in definition.Origins)
                AddOrigin(origin.Platform, origin.Id);
            if (Origins.Count == 0)
                AddOrigin(Platforms.Steam, "");
            Banner.Path = definition.BannerPath;
            Label.Path = definition.LabelPath;
            Logo.Path = definition.LogoPath;
            Background.Path = definition.BackgroundPath;
            Audio.Path = definition.AudioPath;
            AudioIsBgm = definition.AudioMode == AudioMode.Bgm;
            AudioVolume = definition.AudioVolume;
            AccentColor = definition.AccentColor;
            PrimaryColor = definition.PrimaryColor;
            SecondaryColor = definition.SecondaryColor;
            IdPrefix = idPrefix ?? PrefixOf(definition.CartridgeId) ?? CartridgeNumbering.SuggestPrefix(definition.Name);
            CartridgeId = definition.CartridgeId;
            if (string.IsNullOrWhiteSpace(CartridgeId))
                AssignNextNumber();
        }
        finally
        {
            _suspendChanges = false;
        }

        Edited();
    }

    // ---- actions ----

    private void Reset() => Load(new CartridgeDefinition());

    private void AddOrigin(string platform, string id)
    {
        Origins.Add(new OriginRowViewModel(platform, id, Edited, row =>
        {
            Origins.Remove(row);
            Edited();
        }));
        Edited();
    }

    private async Task LabelFromBannerAsync()
    {
        if (Banner.Path is not { } banner)
        {
            Dialog.Show("NO BANNER", "Choose the banner first; the sticker is cut from its centre.");
            return;
        }

        var target = Path.Combine(Path.GetTempPath(), "gcs-writer-art", Guid.NewGuid().ToString("N"), "label.jpg");
        if (await Task.Run(() => ArtworkTools.CropToJpeg(banner, target, 660, 510)))
            Label.Path = target;
        else
            Dialog.Show("CANNOT CREATE LABEL", "The banner could not be read as an image.");
    }

    private void AssignNextNumber()
    {
        var known = _services.Library.GetAll().Select(c => c.CartridgeId)
            .Concat(_services.VirtualCarts.Items.Select(v => v.Cartridge.CartridgeId)).Concat(_writtenIds);
        CartridgeId = CartridgeNumbering.Next(string.IsNullOrWhiteSpace(IdPrefix) ? CartridgeNumbering.SuggestPrefix(Name) : IdPrefix, known);
    }

    private AssetSlotViewModel Slot(string title, string requirement, bool required, bool image, (int, int, bool, int)? recommendation)
    {
        IReadOnlyList<string> patterns = title switch
        {
            "LOGO" => ["*.png"],
            "SOUND" => ["*.wav", "*.mp3", "*.m4a", "*.aac", "*.wma"],
            _ => ["*.jpg", "*.jpeg", "*.png"]
        };

        return new AssetSlotViewModel(title, requirement, required, image, async slot =>
        {
            var file = await _host.PickFileAsync($"Choose the {title.ToLowerInvariant()}", patterns);
            if (file is not null)
                slot.Path = file;
        }, Edited) { Recommendation = recommendation };
    }

    private void Edited()
    {
        if (_suspendChanges)
            return;

        var generation = ++_editGeneration;
        DispatcherTimer.RunOnce(() =>
        {
            if (generation == _editGeneration)
                _ = ValidateNowAsync();
        }, ValidateDelay);
    }

    public async Task ValidateNowAsync()
    {
        if (_validating)
        {
            Edited();
            return;
        }

        _validating = true;
        try
        {
            var definition = BuildDefinition();
            var staged = await Task.Run(() => _services.Stager.StageAsync(definition, _services.StagingRoot, CancellationToken.None));
            _staged = staged;

            Issues.Clear();
            foreach (var issue in staged.Validation.Issues)
                Issues.Add(new IssueRow(issue.Severity == IssueSeverity.Error, Describe(issue)));
            foreach (var slot in new[] { Banner, Label, Logo, Background, Audio })
            {
                if (slot.Advice is { } advice)
                    Issues.Add(new IssueRow(false, $"{slot.Title}: {advice}"));
            }

            IsValid = staged.IsValid;
            OnPropertyChanged(nameof(StatusText));
            SizeFraction = Math.Min(1, (double)staged.TotalBytes / CartridgeStager.FloppyCapacity);
            IsOverBudget = staged.TotalBytes > CartridgeStager.FloppyCapacity;
            SizeText = $"{staged.TotalBytes / 1024.0:0.0} KB of {CartridgeStager.FloppyCapacity / 1024} KB";

            await UpdatePreviewAsync(staged);
            UpdateOriginStatus();
        }
        catch (Exception ex)
        {
            _services.Log.Error(Category, "Validation failed", ex);
            Issues.Clear();
            Issues.Add(new IssueRow(true, $"Could not prepare the cartridge: {ex.Message}"));
            IsValid = false;
        }
        finally
        {
            _validating = false;
        }
    }

    private async Task UpdatePreviewAsync(StagedCartridge staged)
    {
        if (!staged.IsValid)
        {
            PreviewGame = null;
            PreviewCartridge = null;
            LabelPreview = null;
            return;
        }

        var cartridge = staged.Validation.Cartridge!;
        string? Asset(CartridgeAssetKind kind) => staged.Validation.GetAsset(kind)?.FullPath;
        var cached = new CachedCartridge(cartridge, staged.Root, Asset(CartridgeAssetKind.Banner)!, Asset(CartridgeAssetKind.Label)!,
            Asset(CartridgeAssetKind.Logo)!, Asset(CartridgeAssetKind.Background), Asset(CartridgeAssetKind.Audio), DateTime.UtcNow, DateTime.UtcNow, 0);

        var vm = new CartridgeViewModel(cached, _services.Log);
        await Task.WhenAll(vm.EnsureImagesAsync(), vm.EnsureLaunchImagesAsync());
        var game = new GameViewModel(new RelayCommand(() => { }), new RelayCommand(() => { }));
        game.ShowLoaded(vm, "A:", cartridge.Origins.Select(o =>
        {
            var launcher = _services.Launchers.Resolve(o);
            return new OriginOptionViewModel(o, launcher?.CheckAvailability(o) ?? GameAvailability.ProviderMissing, launcher is not null, _ => { });
        }).ToList());

        PreviewCartridge = vm;
        PreviewGame = game;
        LabelPreview = await Task.Run(() => RenderLabel(cached, 220, guides: true));
    }

    private static Bitmap RenderLabel(CachedCartridge cached, int dpi, bool guides)
    {
        using var bitmap = LabelRenderer.Render(LabelContentFor(cached.Cartridge, cached.LabelPath), LabelKind.Front, dpi, showGuides: guides);
        using var stream = new MemoryStream(LabelRenderer.EncodePng(bitmap));
        return new Bitmap(stream);
    }

    private static LabelContent LabelContentFor(Cartridge cartridge, string? labelPath) => new(
        cartridge.Game.Name,
        string.Join(" · ", cartridge.Origins.Select(o => Platforms.DisplayName(o.Type))),
        cartridge.CartridgeId,
        CartridgeNumbering.NumberOf(cartridge.CartridgeId),
        labelPath,
        cartridge.Appearance?.AccentColor);

    private void UpdateOriginStatus()
    {
        foreach (var row in Origins)
        {
            if (string.IsNullOrWhiteSpace(row.Id))
            {
                row.Status = "";
                continue;
            }

            var origin = new GameOrigin(row.Platform.Id, row.Id.Trim());
            var launcher = _services.Launchers.Resolve(origin);
            row.Status = launcher is null
                ? "Not supported"
                : launcher.CheckAvailability(origin) switch
                {
                    GameAvailability.Installed => "Installed on this PC",
                    GameAvailability.NotInstalled => "Not installed on this PC",
                    GameAvailability.ProviderMissing => $"{row.Platform.Name} not found on this PC",
                    _ => ""
                };
        }
    }

    private async Task WriteAsync()
    {
        await ValidateNowAsync();
        if (_staged is not { IsValid: true } staged)
        {
            Dialog.Show("CARTRIDGE NOT READY", "Fix the errors listed under Validation before writing.");
            return;
        }

        if (SelectedDrive is not { } drive)
        {
            Dialog.Show("NO TARGET DRIVE", "Insert a floppy and choose the target drive.");
            return;
        }

        var preflight = _services.Writer.Preflight(staged, drive.Root);
        if (!preflight.CanWrite)
        {
            Dialog.Show("CANNOT WRITE", string.Join("\n", preflight.Problems));
            return;
        }

        if (preflight.NeedsOverwriteConfirmation)
        {
            var what = preflight.ExistingCartridgeId is { } id ? $"Cartridge {id} already exists on {drive.Drive}." : $"{drive.Drive} already contains a GCART folder.";
            Dialog.Show("OVERWRITE CARTRIDGE?", $"{what}\nOnly the GCART folder will be replaced.",
                new DialogButton("OVERWRITE", true, () => _ = WriteConfirmedAsync(staged, drive, overwrite: true)),
                new DialogButton("CANCEL", false, () => { }));
            return;
        }

        await WriteConfirmedAsync(staged, drive, overwrite: false);
    }

    private async Task WriteConfirmedAsync(StagedCartridge staged, DriveOption drive, bool overwrite)
    {
        BusyTitle = $"WRITING {staged.Validation.Cartridge!.CartridgeId}";
        BusyText = "Preparing...";
        BusyProgress = 0;
        IsBusy = true;

        var progress = new Progress<WriteProgress>(p =>
        {
            BusyProgress = p.Fraction * 100;
            BusyText = p.Step switch
            {
                WriteStep.Writing => $"Writing {p.File}...",
                WriteStep.Verifying => $"Verifying {p.File}...",
                WriteStep.Done => "Done",
                _ => "Preparing..."
            };
        });

        var result = await Task.Run(() => _services.Writer.WriteAsync(staged, drive.Root, overwrite, progress, CancellationToken.None));
        IsBusy = false;
        RefreshDrives();

        if (!result.Success)
        {
            Dialog.Show("WRITE FAILED", result.Message);
            return;
        }

        var id = staged.Validation.Cartridge!.CartridgeId;
        _writtenIds.Add(id);
        Dialog.Show("CARTRIDGE COMPLETE", $"{id} was written to {drive.Drive} and every file was verified.\nLabel the disk and insert it in the launcher.",
            new DialogButton("NEXT CARTRIDGE", true, AssignNextNumber),
            new DialogButton("EXPORT LABELS", false, () => _ = ExportLabelsAsync()),
            new DialogButton("DONE", false, () => { }));
    }

    private async Task SaveVirtualCartAsync()
    {
        await ValidateNowAsync();
        if (_staged is not { IsValid: true } staged)
        {
            Dialog.Show("CARTRIDGE NOT READY", "Fix the errors listed under Validation before saving.");
            return;
        }

        var cartridge = staged.Validation.Cartridge!;
        var target = _services.VirtualCarts.GetPathFor(cartridge.Game.Name, cartridge.CartridgeId);
        if (File.Exists(target))
        {
            Dialog.Show("REPLACE VIRTUAL CART?", $"{target} already exists.",
                new DialogButton("REPLACE", true, () => _ = SaveVirtualCartConfirmedAsync(staged, target)),
                new DialogButton("CANCEL", false, () => { }));
            return;
        }

        await SaveVirtualCartConfirmedAsync(staged, target);
    }

    private async Task SaveVirtualCartConfirmedAsync(StagedCartridge staged, string target)
    {
        try
        {
            var result = await Task.Run(() => VirtualCartBuilder.BuildAsync(staged.Root, target, _services.Log));
            if (!result.IsLoaded)
            {
                Dialog.Show("SAVE FAILED", string.Join("\n", result.Errors.Select(e => e.Message)));
                return;
            }
        }
        catch (Exception ex) when (VirtualCartCatalog.IsFileProblem(ex))
        {
            _services.Log.Error(Category, "Could not save the virtual cart", ex);
            Dialog.Show("SAVE FAILED", ex.Message);
            return;
        }

        _writtenIds.Add(staged.Validation.Cartridge!.CartridgeId);
        _host.VirtualCartChanged(target);
        Dialog.Show("VIRTUAL CART READY", $"Saved to {target}\nDouble-click it, or open it in the launcher's Virtual Carts tab.",
            new DialogButton("OPEN IN LAUNCHER", true, () => _host.PlayVirtualCart(target)),
            new DialogButton("SHOW FOLDER", false, () => _host.OpenFolder(Path.GetDirectoryName(target)!)),
            new DialogButton("DONE", false, () => { }));
    }

    private void Format()
    {
        if (SelectedDrive is not { } drive)
        {
            Dialog.Show("NO TARGET DRIVE", "Choose the drive to format.");
            return;
        }

        Dialog.Show("FORMAT DISK?", $"Formatting erases EVERYTHING on {drive.Drive}. Windows will show its Format dialog; check the drive and press Start to confirm.",
            new DialogButton("OPEN FORMAT DIALOG", true, () =>
            {
                var outcome = _host.FormatDrive(drive.Drive);
                Toast.Show("FORMAT", outcome);
                RefreshDrives();
            }),
            new DialogButton("CANCEL", false, () => { }));
    }

    private void RefreshDrives()
    {
        var selected = SelectedDrive?.Drive;
        Drives.Clear();
        foreach (var drive in _services.Drives())
            Drives.Add(drive);
        SelectedDrive = Drives.FirstOrDefault(d => d.Drive == selected) ?? Drives.FirstOrDefault();
    }

    private async Task ExportFolderAsync()
    {
        await ValidateNowAsync();
        var folder = await _host.PickFolderAsync("Choose where to save the cartridge folder");
        if (folder is null)
            return;

        var target = Path.Combine(folder, string.IsNullOrWhiteSpace(CartridgeId) ? "cartridge" : CartridgeId);
        var staged = await Task.Run(() => _services.Stager.StageAsync(BuildDefinition(), target, CancellationToken.None));
        Toast.Show("FOLDER EXPORTED", staged.IsValid ? target : $"{target} (not valid yet)");
        _host.OpenFolder(target);
    }

    private async Task ExportLabelsAsync()
    {
        await ValidateNowAsync();
        if (_staged is not { IsValid: true } staged)
        {
            Dialog.Show("CARTRIDGE NOT READY", "Labels need a valid cartridge.");
            return;
        }

        var folder = await _host.PickFolderAsync("Choose where to save the labels");
        if (folder is null)
            return;

        var cartridge = staged.Validation.Cartridge!;
        var target = Path.Combine(folder, cartridge.CartridgeId);
        await Task.Run(() => LabelExporter.Export(LabelContentFor(cartridge, staged.Validation.GetAsset(CartridgeAssetKind.Label)?.FullPath), target));
        Dialog.Show("LABELS EXPORTED", $"Front and spine labels were saved to {target} (PNG and PDF at 600 DPI).\nPrint the PDF at 100% scale with 'fit to page' disabled, and test on plain paper first.");
        _host.OpenFolder(target);
    }

    private async Task OpenCartridgeAsync()
    {
        var folder = await _host.PickFolderAsync("Choose a cartridge folder or a floppy drive (it must contain GCART)");
        if (folder is not null)
            await LoadCartridgeAsync(folder);
    }

    private async Task OpenVirtualCartAsync()
    {
        var file = await _host.PickFileAsync("Choose a virtual cart to edit", ["*" + VirtualCartFile.Extension]);
        if (file is null)
            return;

        try
        {
            await LoadCartridgeAsync(await Task.Run(() => _services.VirtualCarts.Unpack(file)));
        }
        catch (Exception ex) when (VirtualCartCatalog.IsFileProblem(ex))
        {
            Dialog.Show("UNABLE TO OPEN VIRTUAL CART", ex.Message);
        }
    }

    private async Task LoadCartridgeAsync(string folder)
    {
        var read = await new CartridgeReader(PhysicalFileSystem.Instance, _services.Log).ReadAsync(folder, CancellationToken.None);
        if (read.Cartridge is null)
        {
            var (title, message) = CartridgeMessages.Describe(read.ErrorCode);
            Dialog.Show(title, message);
            return;
        }

        // Copy the files away from the source so editing never depends on the disk staying in the drive.
        var copy = Path.Combine(Path.GetTempPath(), "gcs-writer-open", Guid.NewGuid().ToString("N"));
        CopyFolder(CartridgeLayout.GetFolder(folder), Path.Combine(copy, CartridgeLayout.FolderName));
        Load(CartridgeStager.FromCartridge(read.Cartridge, Path.Combine(copy, CartridgeLayout.FolderName)));
        Toast.Show("CARTRIDGE OPENED", $"{read.Cartridge.CartridgeId} — {read.Cartridge.Game.Name}");
    }

    private void LoadTemplate()
    {
        if (SelectedTemplate is not { } template)
            return;

        Load(template.Definition.Clone(), template.IdPrefix);
        AssignNextNumber();
        Toast.Show("TEMPLATE LOADED", $"{template.Name} — next cartridge {CartridgeId}");
    }

    private void SaveTemplate()
    {
        var name = string.IsNullOrWhiteSpace(TemplateName) ? Name : TemplateName;
        if (string.IsNullOrWhiteSpace(name))
        {
            Dialog.Show("TEMPLATE NAME", "Enter the game name or a template name first.");
            return;
        }

        var template = _services.Templates.Save(name, string.IsNullOrWhiteSpace(IdPrefix) ? CartridgeNumbering.SuggestPrefix(name) : IdPrefix, BuildDefinition());
        RefreshTemplates();
        SelectedTemplate = Templates.FirstOrDefault(t => t.Name == template.Name);
        Toast.Show("TEMPLATE SAVED", template.Name);
    }

    private void DeleteTemplate()
    {
        if (SelectedTemplate is not { } template)
            return;

        Dialog.Show("DELETE TEMPLATE?", $"Delete the template \"{template.Name}\"? Cartridges already written are not affected.",
            new DialogButton("DELETE", true, () =>
            {
                _services.Templates.Delete(template.Name);
                RefreshTemplates();
            }),
            new DialogButton("CANCEL", false, () => { }));
    }

    private void RefreshTemplates()
    {
        Templates.Clear();
        foreach (var template in _services.Templates.List())
            Templates.Add(template);
    }

    private static string Describe(CartridgeIssue issue)
    {
        var field = issue.Field switch
        {
            null => "",
            "cartridgeId" => "Cartridge ID: ",
            "game.name" => "Game name: ",
            "game.releaseDate" => "Release date: ",
            var f when f.StartsWith("origin", StringComparison.Ordinal) => "Stores: ",
            var f when f.StartsWith("artwork.", StringComparison.Ordinal) => f["artwork.".Length..].ToUpperInvariant() + ": ",
            var f when f.StartsWith("audio", StringComparison.Ordinal) => "Sound: ",
            var f when f.StartsWith("appearance.", StringComparison.Ordinal) => "Colors: ",
            var f => f + ": "
        };
        return field + issue.Message;
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        value = value.Trim();
        return value.StartsWith('#') ? value.ToUpperInvariant() : "#" + value.ToUpperInvariant();
    }

    private static string? PrefixOf(string id)
    {
        var dash = id.LastIndexOf('-');
        return dash > 0 && CartridgeNumbering.NumberOf(id) is not null ? id[..dash] : null;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }
}
