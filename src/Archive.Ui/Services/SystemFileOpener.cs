using Archive.Presentation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace Archive.Ui.Services;

/// <summary>Opens files with the system's own programs, via Avalonia's launcher.</summary>
public sealed class SystemFileOpener : IFileOpener
{
    public async Task<bool> OpenAsync(string path) =>
        Window() is { } window
        && await window.Launcher.LaunchFileInfoAsync(new FileInfo(path)).ConfigureAwait(true);

    public async Task SaveCopyAsync(string path, string suggestedName)
    {
        if (Window()?.StorageProvider is not { CanSave: true } storage)
        {
            throw new AttachmentException("This system offers no dialog to save a file with.");
        }

        using var target = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a copy",
            SuggestedFileName = suggestedName,
        }).ConfigureAwait(true);

        if (target is null)
        {
            return;
        }

        await using var source = File.OpenRead(path);
        await using var destination = await target.OpenWriteAsync().ConfigureAwait(true);

        await source.CopyToAsync(destination).ConfigureAwait(true);
    }

    private static Window? Window() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
}
