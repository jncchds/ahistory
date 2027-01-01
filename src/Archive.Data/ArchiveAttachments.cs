using System.Text.Json;

namespace Archive.Data;

/// <summary>A file a message carried, or the record that it carried one the export left out.</summary>
/// <param name="Hash">Null when the export did not include the file, which is a normal state.</param>
/// <param name="Kind">
/// What the platform called it: photo, voice, sticker and so on. Null when there is no file and
/// nothing said what it was.
/// </param>
/// <param name="MissingReason">Why there is no file, as the importer or the connector recorded it.</param>
/// <param name="OutsideFolder">
/// The export folder the file was left in, when the archive was told not to copy it (D40).
/// </param>
/// <param name="OnPlatform">
/// Whether there is no file here but the message belongs to a chat of a connected account, which may
/// still have it.
/// </param>
public sealed record AttachmentRow(
    long MessageId,
    long Ordinal,
    string? Hash,
    string? Kind,
    string? Extension,
    long? Width,
    long? Height,
    long? DurationSeconds,
    long? ByteSize,
    string? FileName,
    string? StickerEmoji,
    string? MissingReason = null,
    string? OutsideFolder = null,
    bool OnPlatform = false);

/// <summary>A stored file, as something to be served.</summary>
public sealed record StoredFile(string Hash, string? Extension, string? FileName);

/// <summary>
/// What messages carried besides text.
/// </summary>
/// <remarks>
/// Asked for a page of messages at a time rather than joined into the page query: most messages
/// carry nothing, and the conversation query is a union whose plan is worth keeping simple
/// (decisions.md D15).
/// </remarks>
public sealed class ArchiveAttachments(Database database)
{
    private readonly Database _database = database ?? throw new ArgumentNullException(nameof(database));

    /// <summary>Everything these messages carried, in the order each message listed it.</summary>
    public IReadOnlyList<AttachmentRow> ForMessages(IReadOnlyCollection<long> messageIds)
    {
        ArgumentNullException.ThrowIfNull(messageIds);

        if (messageIds.Count == 0)
        {
            return [];
        }

        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        // One parameter however many messages there are, so the statement text never varies and
        // never meets SQLite's limit on bound variables.
        command.CommandText = """
            SELECT mm.message_id, mm.ordinal, mm.media_hash, coalesce(me.media_kind, mm.expected_kind),
                   me.extension, me.width, me.height, me.duration_seconds,
                   coalesce(me.byte_size, mm.expected_bytes),
                   mm.original_filename, mm.sticker_emoji, mm.missing_reason,
                   (SELECT i.source_path FROM media_location AS l
                    JOIN import AS i ON i.id = l.import_id
                    WHERE l.media_hash = mm.media_hash
                    ORDER BY i.started_utc DESC LIMIT 1),
                   mm.media_hash IS NULL AND EXISTS (
                       SELECT 1 FROM message AS m
                       JOIN thread AS t ON t.id = m.thread_id
                       JOIN message_source AS ms ON ms.message_id = m.id
                       JOIN sync_chat AS c ON c.source_id = ms.source_id AND c.chat_id = t.source_thread_id
                       WHERE m.id = mm.message_id)
            FROM message_media mm
            LEFT JOIN media me ON me.hash = mm.media_hash
            WHERE mm.message_id IN (SELECT value FROM json_each($ids))
            ORDER BY mm.message_id, mm.ordinal;
            """;
        command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(messageIds));

        var attachments = new List<AttachmentRow>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            attachments.Add(new AttachmentRow(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6),
                reader.IsDBNull(7) ? null : reader.GetInt64(7),
                reader.IsDBNull(8) ? null : reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.GetInt64(13) == 1));
        }

        return attachments;
    }

    /// <summary>
    /// The stored file with this hash, or null if the archive holds none.
    /// </summary>
    /// <remarks>
    /// Looked up rather than trusted: a hash in a URL came from outside, and the extension that
    /// completes the path on disk is only known here.
    /// </remarks>
    public StoredFile? Find(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT me.hash, me.extension,
                   (SELECT mm.original_filename FROM message_media mm
                    WHERE mm.media_hash = me.hash AND mm.original_filename IS NOT NULL LIMIT 1)
            FROM media me
            WHERE me.hash = $hash;
            """;
        command.Parameters.AddWithValue("$hash", hash);

        using var reader = command.ExecuteReader();

        return reader.Read()
            ? new StoredFile(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2))
            : null;
    }
}
