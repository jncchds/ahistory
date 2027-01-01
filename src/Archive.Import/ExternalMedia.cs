using System.Collections.Concurrent;
using System.Security.Cryptography;
using Archive.Data;
using Archive.Media;

namespace Archive.Import;

/// <summary>An export folder some of this archive's files are still in.</summary>
/// <param name="ImportedFrom">The path it was imported from, which is what identifies it.</param>
/// <param name="Folder">Where it is looked for on this machine.</param>
public sealed record ExternalFolder(
    string ImportedFrom, string Folder, long Files, long Bytes, bool IsReachable);

/// <summary>What copying outside files in came to.</summary>
/// <param name="Unavailable">Files whose folder was not there, or that are no longer the same file.</param>
public sealed record CollectResult(long Copied, long Unavailable);

/// <summary>
/// The media store, and the files an import left where they were (decisions.md D40).
/// </summary>
/// <remarks>
/// Everything that reads a file asks an <see cref="IMediaStore"/>, so this is one: the media folder
/// first, then the recorded places. Neither head nor the AI layer has to know which it got.
/// </remarks>
public sealed class ExternalMedia(IMediaStore inner, Database database, MediaFolders folders) : IMediaStore
{
    private readonly IMediaStore _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly Database _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly MediaFolders _folders = folders ?? throw new ArgumentNullException(nameof(folders));

    /// <summary>
    /// What reading a file whose date had changed came to, so it is read once rather than every time.
    /// </summary>
    /// <remarks>
    /// Copying an export to another disk changes every date in it, and a video is asked for in
    /// dozens of pieces while it plays.
    /// </remarks>
    private readonly ConcurrentDictionary<(string Hash, string Path, long Modified), bool> _checked = new();

    public string Root => _inner.Root;

    public Task<MediaPutResult> PutAsync(
        Stream source, string? extension = null, CancellationToken cancellationToken = default) =>
        _inner.PutAsync(source, extension, cancellationToken);

    public Task<MediaPutResult> PutFileAsync(string path, CancellationToken cancellationToken = default) =>
        _inner.PutFileAsync(path, cancellationToken);

    public bool Holds(string hash, string? extension = null) => _inner.Exists(hash, extension);

    public bool Exists(string hash, string? extension = null) =>
        Holds(hash, extension) || Locate(hash) is not null;

    public string PathFor(string hash, string? extension = null) =>
        Holds(hash, extension)
            ? _inner.PathFor(hash, extension)
            : Locate(hash) ?? _inner.PathFor(hash, extension);

    public Stream OpenRead(string hash, string? extension = null) => File.OpenRead(PathFor(hash, extension));

    /// <summary>
    /// Whether a file looks to be there, without reading it. For a page that lists a hundred.
    /// </summary>
    public bool IsReachable(string hash, string? extension = null) =>
        Holds(hash, extension) || Places(hash).Any(place => FileAt(place) is not null);

    /// <summary>Where an outside file is, or null when it is not there or is not the same file.</summary>
    private string? Locate(string hash)
    {
        foreach (var place in Places(hash))
        {
            if (FileAt(place) is not { } file)
            {
                continue;
            }

            var modified = Modified(file);

            if (modified == place.ModifiedUnixMs
                || _checked.GetOrAdd((hash, file.FullName, modified), _ => HashOf(file.FullName) == hash))
            {
                return file.FullName;
            }
        }

        return null;
    }

    /// <summary>The export folders that files of this archive are still in.</summary>
    public IReadOnlyList<ExternalFolder> Folders()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        command.CommandText = """
            SELECT source_path, count(*), total(byte_size)
            FROM (SELECT DISTINCT i.source_path, l.media_hash, m.byte_size
                  FROM media_location AS l
                  JOIN import AS i ON i.id = l.import_id
                  JOIN media AS m ON m.hash = l.media_hash)
            GROUP BY source_path
            ORDER BY source_path;
            """;

        var found = new List<ExternalFolder>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            var importedFrom = reader.GetString(0);
            var folder = _folders.Resolve(importedFrom);

            found.Add(new ExternalFolder(
                importedFrom, folder, reader.GetInt64(1), (long)reader.GetDouble(2), Directory.Exists(folder)));
        }

        return found;
    }

    /// <summary>Points at where an export is now.</summary>
    /// <exception cref="InvalidDataException">None of its files are in that folder.</exception>
    public void Relocate(string importedFrom, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(importedFrom);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var full = Path.GetFullPath(folder);

        // Read rather than trusted by name and size. The folder picked is often the one above or
        // below, and accepting it would show every photo of a whole export as missing.
        var matches = From(importedFrom)
            .Select(place => (place.Hash, File: FileAt(place with { Folder = full })))
            .Where(found => found.File is not null)
            .Take(5)
            .Any(found => HashOf(found.File!.FullName) == found.Hash);

        if (!matches)
        {
            throw new InvalidDataException(
                "None of that export's files are in this folder. Choose the folder that was imported, "
                + "not the one above it or one inside it.");
        }

        _folders.Move(importedFrom, full);
    }

    /// <summary>
    /// Copies every outside file that can be reached into the media folder.
    /// </summary>
    /// <remarks>
    /// One short write per file, after its copy is complete, so stopping halfway leaves the rest
    /// exactly where it was and running it again carries on.
    /// </remarks>
    public async Task<CollectResult> CollectAsync(
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        long copied = 0, unavailable = 0;

        foreach (var (hash, extension) in Outside())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Holds(hash, extension))
            {
                if (Locate(hash) is not { } path
                    || (await _inner.PutFileAsync(path, cancellationToken).ConfigureAwait(false)).Hash != hash)
                {
                    unavailable++;
                    continue;
                }
            }

            Forget(hash);
            copied++;
            progress?.Report(copied);
        }

        return new CollectResult(copied, unavailable);
    }

    /// <summary>The address a file's contents have, without storing it.</summary>
    internal static string HashOf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);

            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    internal static long Modified(FileInfo file) =>
        new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds();

    /// <summary>The file a place names, if one of the right size is there.</summary>
    private static FileInfo? FileAt(Place place)
    {
        // A save from another system can name C:\exports here, which this one would otherwise read
        // as a folder beside the program.
        if (!Path.IsPathFullyQualified(place.Folder) || ExportPath.Inside(place.Folder, place.Path) is not { } path)
        {
            return null;
        }

        // Opened by its own name, so its own extension decides what opens it. The same bytes can
        // have been sent as photo.jpg and as photo.exe; only the kind that was recorded will do.
        if (MediaAddress.NormalizeExtension(Path.GetExtension(path)) != MediaAddress.NormalizeExtension(place.Extension))
        {
            return null;
        }

        try
        {
            var file = new FileInfo(path);

            return file.Exists && file.Length == place.ByteSize ? file : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private sealed record Place(
        string Hash, string? Extension, long ByteSize, string Folder, string Path, long ModifiedUnixMs);

    private List<Place> Places(string hash) => Read("l.media_hash = $value", hash);

    private List<Place> From(string importedFrom) => Read("i.source_path = $value", importedFrom);

    private List<Place> Read(string where, string value)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        command.CommandText = $"""
            SELECT l.media_hash, m.extension, m.byte_size, i.source_path, l.path, l.modified_unix_ms
            FROM media_location AS l
            JOIN import AS i ON i.id = l.import_id
            JOIN media AS m ON m.hash = l.media_hash
            WHERE {where}
            ORDER BY i.started_utc DESC;
            """;
        command.Parameters.AddWithValue("$value", value);

        var places = new List<Place>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            places.Add(new Place(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetInt64(2),
                _folders.Resolve(reader.GetString(3)),
                reader.GetString(4),
                reader.GetInt64(5)));
        }

        return places;
    }

    private List<(string Hash, string? Extension)> Outside()
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        command.CommandText = """
            SELECT hash, extension FROM media
            WHERE hash IN (SELECT media_hash FROM media_location)
            ORDER BY hash;
            """;

        var found = new List<(string, string?)>();
        using var reader = command.ExecuteReader();

        while (reader.Read())
        {
            found.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
        }

        return found;
    }

    private void Forget(string hash)
    {
        using var connection = _database.Open();
        using var command = connection.CreateCommand();

        command.CommandText = "DELETE FROM media_location WHERE media_hash = $hash;";
        command.Parameters.AddWithValue("$hash", hash);
        command.ExecuteNonQuery();
    }
}
