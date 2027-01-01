using Archive.Data;
using Archive.Import;

namespace Archive.Web.Hosting;

/// <summary>What the messages on one tab's screen carried, fetched as they arrive.</summary>
public sealed class AttachmentLookup(ArchiveAttachments attachments, ExternalMedia outside)
{
    private readonly Dictionary<long, IReadOnlyList<AttachmentRow>> _known = [];

    /// <summary>What a message carried, or null while that has not been asked yet.</summary>
    public IReadOnlyList<AttachmentRow>? For(long messageId) => _known.GetValueOrDefault(messageId);

    /// <summary>Fetches whatever is not known yet.</summary>
    /// <returns>True when something new arrived and the page is worth drawing again.</returns>
    public async Task<bool> LoadAsync(IEnumerable<long> messageIds)
    {
        var missing = messageIds.Where(id => !_known.ContainsKey(id)).ToArray();

        if (missing.Length == 0)
        {
            return false;
        }

        await ReadAsync(missing).ConfigureAwait(true);

        return true;
    }

    /// <summary>Asks again about one message, because a file of it has just been fetched.</summary>
    public async Task<IReadOnlyList<AttachmentRow>> ReloadAsync(long messageId)
    {
        await ReadAsync([messageId]).ConfigureAwait(true);

        return _known[messageId];
    }

    private async Task ReadAsync(long[] messageIds)
    {
        var found = (await Task.Run(() => attachments.ForMessages(messageIds).Select(Reachable).ToArray())
            .ConfigureAwait(true)).ToLookup(a => a.MessageId);

        foreach (var id in messageIds)
        {
            _known[id] = [.. found[id]];
        }
    }

    /// <summary>
    /// Says in words that a file's folder is not connected, which would otherwise be drawn as a
    /// broken picture.
    /// </summary>
    private AttachmentRow Reachable(AttachmentRow row) =>
        row is { OutsideFolder: not null, Hash: { } hash } && !outside.IsReachable(hash, row.Extension)
            ? row with { Hash = null, MissingReason = "in an export folder that is not connected" }
            : row;
}
