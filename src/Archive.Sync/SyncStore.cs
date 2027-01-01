using Archive.Data;
using Archive.Import;

namespace Archive.Sync;

/// <summary>One chat of a connected account, and what the user decided about it.</summary>
/// <param name="Decision">
/// <c>include</c>, <c>ignore</c>, or null for a chat nobody has decided about yet. Null is not
/// "ignore": it is listed to be decided, and including it later reads its history from the start.
/// </param>
/// <param name="MessageCount">How much of it is already in the archive, from any source.</param>
public sealed record SyncChat(
    string ChatId,
    string PeerKind,
    string ThreadKind,
    string? Title,
    string? Decision,
    long? LastMessageUnix,
    long MessageCount)
{
    public bool IsIncluded => Decision == "include";

    public bool IsUndecided => Decision is null;
}

/// <summary>
/// The save's side of a connected account: which chats it contributes, and how far each was read.
/// </summary>
/// <remarks>
/// In the save rather than in <c>sync.json</c>, because these are decisions about the archive
/// rather than about the machine: the same save opened on a laptop keeps them, and a new machine
/// does not have to be told again which channels to leave out.
/// </remarks>
public sealed class SyncStore(Database database)
{
    private readonly Database _database = database ?? throw new ArgumentNullException(nameof(database));

    /// <summary>Every chat known for a source, most recently active first.</summary>
    public IReadOnlyList<SyncChat> Chats(string sourceId, string platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        // The message count comes from the thread this chat lands in, which is keyed the same way
        // an import keys it — so a chat already imported from an export shows what is there before
        // it is ever read from the account.
        command.CommandText = """
            SELECT c.chat_id, c.peer_kind, c.thread_kind, c.title, c.decision, c.last_message_unix,
                   (SELECT count(*) FROM message m WHERE m.thread_id = $platform || ':' || c.chat_id)
            FROM sync_chat c
            WHERE c.source_id = $source
            ORDER BY c.last_message_unix DESC, c.title;
            """;
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$platform", platform);

        var chats = new List<SyncChat>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            chats.Add(new SyncChat(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.GetInt64(6)));
        }

        return chats;
    }

    /// <summary>
    /// Records the chats an account has, without touching what the user decided about them.
    /// </summary>
    /// <remarks>
    /// Titles and last-message times are refreshed on every listing — a group gets renamed — but
    /// the decision is the user's and is never written here. A chat that disappears from the
    /// listing keeps its row: leaving a group does not unsay the decision to keep its history.
    /// </remarks>
    public void RecordChats(string sourceId, IEnumerable<RemoteChat> chats)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(chats);

        var now = DateTimeOffset.UtcNow.ToString("O");

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();

        foreach (var chat in chats)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO sync_chat (source_id, chat_id, peer_kind, thread_kind, title,
                                       last_message_unix, discovered_utc)
                VALUES ($source, $chat, $peer, $kind, $title, $last, $now)
                ON CONFLICT (source_id, chat_id) DO UPDATE SET
                    peer_kind = $peer,
                    thread_kind = $kind,
                    title = $title,
                    last_message_unix = max(ifnull(last_message_unix, 0), ifnull($last, 0));
                """;
            command.Parameters.AddWithValue("$source", sourceId);
            command.Parameters.AddWithValue("$chat", chat.ChatId);
            command.Parameters.AddWithValue("$peer", chat.PeerKind);
            command.Parameters.AddWithValue("$kind", chat.ThreadKind);
            command.Parameters.AddWithValue("$title", (object?)chat.Title ?? DBNull.Value);
            command.Parameters.AddWithValue("$last", (object?)chat.LastMessageUnix ?? DBNull.Value);
            command.Parameters.AddWithValue("$now", now);

            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>Includes or ignores one chat. Null puts it back to undecided.</summary>
    public void Decide(string sourceId, string chatId, string? decision)
    {
        if (decision is not (null or "include" or "ignore"))
        {
            throw new ArgumentException($"A chat is included, ignored or undecided, not '{decision}'.", nameof(decision));
        }

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE sync_chat
            SET decision = $decision, decided_utc = $now
            WHERE source_id = $source AND chat_id = $chat;
            """;
        command.Parameters.AddWithValue("$decision", (object?)decision ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", decision is null ? DBNull.Value : DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$chat", chatId);

        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Decides every chat of a kind at once — "all my direct chats", "none of the channels".
    /// </summary>
    /// <param name="onlyUndecided">
    /// True to leave chats the user has already decided about alone, which is what a bulk button
    /// should do: it must not quietly reverse a per-chat answer given earlier.
    /// </param>
    public int DecideKind(string sourceId, string threadKind, string decision, bool onlyUndecided = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(decision);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            UPDATE sync_chat
            SET decision = $decision, decided_utc = $now
            WHERE source_id = $source AND thread_kind = $kind
              {(onlyUndecided ? "AND decision IS NULL" : string.Empty)};
            """;
        command.Parameters.AddWithValue("$decision", decision);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$kind", threadKind);

        return command.ExecuteNonQuery();
    }

    /// <summary>
    /// The source a connected account of this platform writes into, if one has ever been listed.
    /// </summary>
    /// <remarks>
    /// A save can hold several sources for a platform — an export someone handed over, and your own
    /// account — so this names the one a connection is behind: the one with chats listed against it.
    /// </remarks>
    public string? SourceFor(string platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platform);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.source_id
            FROM sync_chat c
            JOIN import_source s ON s.id = c.source_id
            WHERE s.platform = $platform
            GROUP BY c.source_id
            ORDER BY count(*) DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$platform", platform);

        return command.ExecuteScalar() as string;
    }

    /// <summary>How far a scope has been read, or null if it never has.</summary>
    public string? Cursor(string sourceId, string scope)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT cursor FROM sync_state WHERE source_id = $source AND scope = $scope;";
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$scope", scope);

        return command.ExecuteScalar() as string;
    }

    /// <summary>
    /// Which chat of an account a stored message is in, and its id there.
    /// </summary>
    /// <remarks>
    /// Only within one source. Telegram numbers private messages per account, so the same chat and
    /// number on somebody else's account is a different message, and its photo would be filed under
    /// this one.
    /// </remarks>
    public (RemoteChat Chat, string MessageId, string Uid)? Find(string sourceId, long messageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.chat_id, c.peer_kind, c.thread_kind, c.title, m.uid
            FROM message AS m
            JOIN thread AS t ON t.id = m.thread_id
            JOIN message_source AS ms ON ms.message_id = m.id AND ms.source_id = $source
            JOIN sync_chat AS c ON c.source_id = ms.source_id AND c.chat_id = t.source_thread_id
            WHERE m.id = $message;
            """;
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$message", messageId);

        using var reader = command.ExecuteReader();

        if (!reader.Read())
        {
            return null;
        }

        var uid = reader.GetString(4);

        return (
            new RemoteChat(
                reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3)),
            uid[(uid.LastIndexOf('/') + 1)..],
            uid);
    }

    /// <summary>Gives an attachment the file that was fetched for it, if it still has none.</summary>
    public void Fill(long messageId, int ordinal, NormalizedMedia media, StoredMedia file)
    {
        ArgumentNullException.ThrowIfNull(media);

        using var connection = _database.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();

        // The run that brought the message is the one the file is recorded under. A run per opened
        // photo would bury the history of the source.
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO media (hash, byte_size, mime, extension, media_kind, width, height,
                               duration_seconds, first_import_id, created_utc)
            SELECT $hash, $size, $mime, $extension, $kind, $width, $height, $duration, first_import_id, $now
            FROM message WHERE id = $message
            ON CONFLICT (hash) DO NOTHING;

            DELETE FROM media_location WHERE media_hash = $hash;

            UPDATE message_media
            SET media_hash = $hash, missing_reason = NULL, expected_kind = NULL, expected_bytes = NULL,
                export_path = $path, original_filename = coalesce(original_filename, $filename)
            WHERE message_id = $message AND ordinal = $ordinal AND media_hash IS NULL;
            """;

        command.Parameters.AddWithValue("$hash", file.Hash);
        command.Parameters.AddWithValue("$size", file.ByteSize);
        command.Parameters.AddWithValue("$mime", (object?)media.Mime ?? DBNull.Value);
        command.Parameters.AddWithValue("$extension", file.Extension);
        command.Parameters.AddWithValue("$kind", media.MediaKind);
        command.Parameters.AddWithValue("$width", (object?)media.Width ?? DBNull.Value);
        command.Parameters.AddWithValue("$height", (object?)media.Height ?? DBNull.Value);
        command.Parameters.AddWithValue("$duration", (object?)media.DurationSeconds ?? DBNull.Value);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$message", messageId);
        command.Parameters.AddWithValue("$ordinal", ordinal);
        command.Parameters.AddWithValue("$path", media.ExportPath);
        command.Parameters.AddWithValue("$filename", (object?)media.OriginalFilename ?? DBNull.Value);
        command.ExecuteNonQuery();

        transaction.Commit();
    }

    /// <summary>
    /// Whether this message's attachments are worth downloading: it is not in the archive, or it is
    /// there without one of its files.
    /// </summary>
    /// <remarks>
    /// Asked before anything is downloaded: an attachment that is already stored is a download
    /// nobody needs, and on a re-read of a long chat that is almost all of them. A message imported
    /// from an export taken without media is the exception, and the account is the one place its
    /// files can still come from.
    /// </remarks>
    public bool WantsMedia(string uid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uid);

        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT NOT EXISTS (
                SELECT 1 FROM message AS m
                WHERE m.uid = $uid
                  AND NOT EXISTS (
                      SELECT 1 FROM message_media AS mm
                      WHERE mm.message_id = m.id AND mm.media_hash IS NULL));
            """;
        command.Parameters.AddWithValue("$uid", uid);

        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    /// <summary>
    /// The chats a deletion could refer to, for a platform that reports deletions by message id
    /// alone.
    /// </summary>
    /// <remarks>
    /// Telegram numbers messages in private chats and basic groups per account rather than per
    /// chat, so <c>UpdateDeleteMessages</c> carries ids and no peer. The uid to mark is whichever
    /// of these chats holds that id — a handful of exact lookups rather than a scan.
    /// </remarks>
    public IReadOnlyList<string> IncludedChatIds(string sourceId, params string[] peerKinds)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        var filter = peerKinds.Length == 0
            ? string.Empty
            : " AND peer_kind IN (" + string.Join(", ", peerKinds.Select((_, i) => "$k" + i)) + ")";

        command.CommandText = $"""
            SELECT chat_id FROM sync_chat
            WHERE source_id = $source AND decision = 'include'{filter};
            """;
        command.Parameters.AddWithValue("$source", sourceId);

        for (var i = 0; i < peerKinds.Length; i++)
        {
            command.Parameters.AddWithValue("$k" + i, peerKinds[i]);
        }

        var ids = new List<string>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>Forgets how far everything has been read, so the next run reads from scratch.</summary>
    /// <remarks>
    /// Safe by construction — every message is keyed by uid, so re-reading writes nothing new —
    /// and the way out of a cursor that has ended up ahead of the archive.
    /// </remarks>
    public void ForgetCursors(string sourceId)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM sync_state WHERE source_id = $source;";
        command.Parameters.AddWithValue("$source", sourceId);

        command.ExecuteNonQuery();
    }
}
