using System.Globalization;
using Archive.Data;
using Archive.Media;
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

/// <summary>One attachment as a conversation shows it.</summary>
public sealed partial class AttachmentItem(AttachmentRow row, Func<AttachmentItem, Task> open)
{
    public AttachmentRow Row { get; } = row;

    /// <summary>False when the archive holds no file for it, which is a normal state (§2).</summary>
    public bool HasFile => Row.Hash is not null;

    /// <summary>What it is, and how long or how large.</summary>
    public string Label => string.Join(" · ", new[]
    {
        AttachmentTypes.Name(Row),
        Row.DurationSeconds is { } seconds
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
            : null,
        Size(Row.ByteSize),
    }.OfType<string>());

    public string MissingLabel => $"{AttachmentTypes.Name(Row)} — {AttachmentTypes.WhyMissing(Row)}";

    /// <summary>What pressing it does, which is not the same for every file.</summary>
    public string Action => AttachmentTypes.OpensDirectly(Row.Extension) ? "Open" : "Save a copy…";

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
public sealed class MessageAttachments(ArchiveAttachments attachments, IMediaStore store, IFileOpener opener)
{
    /// <summary>Everything these messages carried. Reads the database, so not from a UI thread.</summary>
    /// <param name="messageIds">Messages known to carry something.</param>
    /// <param name="open">Called when one is pressed; the page puts any failure on screen.</param>
    public ILookup<long, AttachmentItem> Load(
        IEnumerable<long> messageIds, Func<AttachmentItem, Task> open) =>
        attachments.ForMessages([.. messageIds])
            .ToLookup(row => row.MessageId, row => new AttachmentItem(row, open));

    /// <summary>Opens a file, or offers a copy of one that should not be opened as it is.</summary>
    /// <exception cref="AttachmentException">It could not be opened, with the reason to show.</exception>
    public async Task OpenAsync(AttachmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.Row.Hash is not { } hash)
        {
            return;
        }

        if (!store.Exists(hash, item.Row.Extension))
        {
            throw new AttachmentException(
                "That file is missing from the media folder beside this archive. If the archive was "
                + "copied here, copy its media folder as well.");
        }

        var path = store.PathFor(hash, item.Row.Extension);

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
