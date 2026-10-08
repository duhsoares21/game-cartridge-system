using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GameCartridge.Windows.Devices;
using GameCartridge.Writer.ViewModels;

namespace GameCartridge.Writer.Views;

public partial class MainWindow : Window, IWriterHost
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public async Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(string.Join(", ", patterns)) { Patterns = patterns.ToList() }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public string FormatDrive(string drive)
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        return FloppyFormatter.ShowFormatDialog(handle, drive) switch
        {
            FormatOutcome.Formatted => $"{drive} was formatted.",
            FormatOutcome.Cancelled => "Formatting was cancelled.",
            FormatOutcome.NotFormattable => $"{drive} cannot be formatted.",
            _ => $"Formatting {drive} failed."
        };
    }

    public void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception)
        {
            // Opening Explorer is a convenience only.
        }
    }
}
