using Archive.Data;

namespace Archive.Web.Hosting;

/// <summary>What the messages on one tab's screen carried, fetched as they arrive.</summary>
public sealed class AttachmentLookup(ArchiveAttachments attachments)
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

        var found = (await Task.Run(() => attachments.ForMessages(missing)).ConfigureAwait(true))
            .ToLookup(a => a.MessageId);

        foreach (var id in missing)
        {
            _known[id] = [.. found[id]];
        }

        return true;
    }
}
