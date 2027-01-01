using System.Globalization;
using Archive.Data;
using Archive.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Archive.Presentation;

/// <summary>Hands a stored file to the system.</summary>
/// <remarks>
/// An interface for the same reason as <see cref="IFolderPicker"/>. Only the desktop has one: a
/// browser shows the file itself, and "open" on a server would open it on the server.
/// </remarks>
public interface IFileOpener
{
    /// <summary>Opens a file with whatever the system uses for it.</summary>
    /// <returns>False when nothing on this machine would.</returns>
    Task<bool> OpenAsync(string path);

    /// <summary>Asks where to save a copy of a file, and saves it. Does nothing when cancelled.</summary>
    Task SaveCopyAsync(string path, string suggestedName);
}

/// <summary>Fetches a file from the connected account its message came from (decisions.md D40).</summary>
public interface IAccountFiles
{
    /// <summary>Whether an account is switched on here, so that offering to fetch makes sense.</summary>
    bool CanFetch { get; }

    /// <summary>Fetches one attachment and keeps it in the archive.</summary>
    /// <exception cref="InvalidOperationException">It cannot be had, with the reason to show.</exception>
    Task FetchAsync(long messageId, int ordinal);
}

/// <summary>One attachment as a conversation shows it.</summary>
public sealed partial class AttachmentItem(
    AttachmentRow row, Func<AttachmentItem, Task> open, bool canFetch = false) : ObservableObject
{
    /// <summary>Replaced once a file that was left on the platform has been fetched.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFile), nameof(IsFetchable), nameof(CanOpen), nameof(Label), nameof(Action))]
    private AttachmentRow _row = row;

    /// <summary>False when the archive holds no file for it, which is a normal state (§2).</summary>
    public bool HasFile => Row.Hash is not null;

    /// <summary>Whether there is no file here, and a connected account may still have it.</summary>
    public bool IsFetchable => !HasFile && canFetch && Row.OnPlatform;

    public bool CanOpen => HasFile || IsFetchable;

    /// <summary>What it is, and how long or how large.</summary>
    public string Label => string.Join(" · ", new[]
    {
        AttachmentTypes.Name(Row),
        Row.DurationSeconds is { } seconds
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
            : null,
        Size(Row.ByteSize),
        IsFetchable ? "on Telegram" : null,
    }.OfType<string>());

    public string MissingLabel => $"{AttachmentTypes.Name(Row)} — {AttachmentTypes.WhyMissing(Row)}";

    /// <summary>What pressing it does, which is not the same for every file.</summary>
    public string Action => IsFetchable
        ? "Download it from Telegram and open it"
        : AttachmentTypes.OpensDirectly(Row.Extension) ? "Open" : "Save a copy…";

    [RelayCommand]
    private Task Open() => open(this);

    private static string? Size(long? bytes) => bytes switch
    {
        null => null,
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024} KB",
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1048576.0:0.0} MB"),
    };
}

/// <summary>What messages carried, and a way to open it (decisions.md D7, D39).</summary>
public sealed class MessageAttachments(
    ArchiveAttachments attachments, IMediaStore store, IFileOpener opener, IAccountFiles? accounts = null)
{
    /// <summary>Everything these messages carried. Reads the database, so not from a UI thread.</summary>
    /// <param name="messageIds">Messages known to carry something.</param>
    /// <param name="open">Called when one is pressed; the page puts any failure on screen.</param>
    public ILookup<long, AttachmentItem> Load(
        IEnumerable<long> messageIds, Func<AttachmentItem, Task> open)
    {
        var canFetch = accounts?.CanFetch == true;

        return attachments.ForMessages([.. messageIds])
            .ToLookup(row => row.MessageId, row => new AttachmentItem(row, open, canFetch));
    }

    /// <summary>Opens a file, or offers a copy of one that should not be opened as it is.</summary>
    /// <exception cref="AttachmentException">It could not be opened, with the reason to show.</exception>
    public async Task OpenAsync(AttachmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.IsFetchable && accounts is not null)
        {
            await accounts.FetchAsync(item.Row.MessageId, (int)item.Row.Ordinal).ConfigureAwait(true);

            item.Row = await Task.Run(() => attachments.ForMessages([item.Row.MessageId])
                .First(row => row.Ordinal == item.Row.Ordinal)).ConfigureAwait(true);
        }

        if (item.Row.Hash is not { } hash)
        {
            return;
        }

        // Off this thread: a file left in an export is read again when its date has changed, and
        // that file can be a video on a slow drive.
        var extension = item.Row.Extension;
        var path = await Task.Run(() => store.Exists(hash, extension) ? store.PathFor(hash, extension) : null)
            .ConfigureAwait(true);

        if (path is null)
        {
            throw new AttachmentException(item.Row.OutsideFolder is null
                ? "That file is missing from the media folder beside this archive. If the archive was "
                  + "copied here, copy its media folder as well."
                : "That file was left in the export it came from, and that folder is not connected or "
                  + "its file has changed. The Import page lists the folder, and can be told where it "
                  + "is now.");
        }

        if (!AttachmentTypes.OpensDirectly(item.Row.Extension))
        {
            await opener.SaveCopyAsync(path, SuggestedName(item.Row)).ConfigureAwait(true);
            return;
        }

        if (!await opener.OpenAsync(path).ConfigureAwait(true))
        {
            throw new AttachmentException(
                $"Nothing on this computer is set to open {item.Row.Extension} files.");
        }
    }

    /// <summary>The name it was sent with, without any folders a sender put in it.</summary>
    private static string SuggestedName(AttachmentRow row)
    {
        var sent = row.FileName?.Replace('\\', '/');
        var name = sent?[(sent.LastIndexOf('/') + 1)..];

        return string.IsNullOrWhiteSpace(name) ? "attachment" + row.Extension : name;
    }
}

/// <summary>An attachment that could not be opened, with a sentence fit to show.</summary>
public sealed class AttachmentException : Exception
{
    public AttachmentException()
    {
    }

    public AttachmentException(string message)
        : base(message)
    {
    }

    public AttachmentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
