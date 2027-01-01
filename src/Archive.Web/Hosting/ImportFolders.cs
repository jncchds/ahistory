namespace Archive.Web.Hosting;

/// <summary>
/// The folders on the server an import can be pointed at.
/// </summary>
/// <remarks>
/// Only what is inside one chosen folder. The desktop opens the system's folder dialog and can
/// reach anything its user can; a page in a browser listing the whole of a server's disk would be a
/// different thing, signed in or not.
/// </remarks>
public sealed class ImportFolders
{
    private readonly string? _root;

    public ImportFolders(WebOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _root = string.IsNullOrWhiteSpace(options.ImportRoot)
            ? null
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.ImportRoot));
    }

    /// <summary>Whether there is a folder to choose from at all.</summary>
    public bool IsAvailable => _root is not null && Directory.Exists(_root);

    public string? Root => _root;

    /// <summary>The folders directly inside one, by path relative to the root, or null if it is not one of ours.</summary>
    public IReadOnlyList<string>? Inside(string relative)
    {
        if (Resolve(relative) is not { } folder)
        {
            return null;
        }

        return [.. new DirectoryInfo(folder)
            .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true })
            .Where(d => !d.Name.StartsWith('.'))
            .Select(d => d.Name)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// The full path of a folder under the root, or null when it is not under it.
    /// </summary>
    /// <remarks>
    /// Compared after resolving, with the separator included: <c>../secrets</c> resolves out of the
    /// root, and <c>/imports-old</c> begins with <c>/imports</c> without being inside it.
    /// </remarks>
    public string? Resolve(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);

        if (_root is null)
        {
            return null;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(_root, relative)));

        var inside = string.Equals(full, _root, StringComparison.Ordinal)
            || full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

        return inside && Directory.Exists(full) ? full : null;
    }
}
