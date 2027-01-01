namespace Archive.Import;

/// <summary>Turns a path an export wrote down into a file in that export.</summary>
public static class ExportPath
{
    /// <summary>
    /// The full path of an attachment, or null when it is not inside the export folder.
    /// </summary>
    /// <remarks>
    /// The path comes out of a file someone may have been handed. <c>../../.ssh/id_rsa</c> as a
    /// photo's path would otherwise copy that file into the archive, and the web head would then
    /// serve it. Compared after resolving, and with the separator included, because
    /// <c>/exports-old</c> begins with <c>/exports</c> without being inside it.
    /// </remarks>
    public static string? Inside(string exportFolder, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exportFolder);
        ArgumentNullException.ThrowIfNull(relativePath);

        string root;
        string full;

        try
        {
            root = Path.GetFullPath(exportFolder);
            full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Not a path this system can name, so not a file in the folder either.
            return null;
        }

        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        return full.StartsWith(prefix, StringComparison.Ordinal) ? full : null;
    }
}
