using System.Text.Json;

namespace Archive.Import;

/// <summary>
/// Where export folders are on this machine, for the ones that are not where they were imported.
/// </summary>
/// <remarks>
/// Beside <c>sync.json</c> and not in the save, because it is a fact about the machine (P7): the same
/// save opened on a laptop finds the same export on another drive. An export that has not moved has
/// no entry here.
/// </remarks>
public sealed class MediaFolders
{
    private const string FileName = "media-folders.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Lock _lock = new();
    private readonly string _path;

    private Dictionary<string, string>? _moved;

    public MediaFolders(string? directory = null) =>
        _path = Path.Combine(directory ?? DefaultDirectory, FileName);

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ahistory");

    /// <summary>Where to look for an export that was imported from this path.</summary>
    public string Resolve(string importedFrom)
    {
        ArgumentNullException.ThrowIfNull(importedFrom);

        lock (_lock)
        {
            return Load().GetValueOrDefault(importedFrom, importedFrom);
        }
    }

    /// <summary>Remembers where an export is now.</summary>
    public void Move(string importedFrom, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(importedFrom);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        lock (_lock)
        {
            var moved = new Dictionary<string, string>(Load(), StringComparer.Ordinal);

            if (string.Equals(importedFrom, folder, StringComparison.Ordinal))
            {
                moved.Remove(importedFrom);
            }
            else
            {
                moved[importedFrom] = folder;
            }

            // Whole, through a temporary file, like the other settings: a file cut off by a crash is
            // a first run nobody can explain.
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(moved, Json));
            File.Move(temporary, _path, overwrite: true);

            _moved = moved;
        }
    }

    private Dictionary<string, string> Load()
    {
        if (_moved is not null)
        {
            return _moved;
        }

        try
        {
            _moved = File.Exists(_path)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Unreadable means the folders have to be pointed at again, and nothing worse.
            _moved = [];
        }

        return _moved;
    }
}
