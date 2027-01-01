using Archive.Core;

namespace Archive.Presentation;

/// <summary>Which save to open, and where the copy made before an upgrade goes.</summary>
public static class SaveLocation
{
    /// <summary>
    /// Works out which save to open.
    /// </summary>
    /// <remarks>
    /// <c>--save &lt;path&gt;</c> wins, then <c>AHISTORY_Archive__DatabasePath</c>, then a default under
    /// the user's local application data. There is always a default because an app that refuses to
    /// start until it is configured is a worse first experience than one that opens an empty
    /// archive and tells you to import something.
    /// </remarks>
    public static ArchiveOptions Resolve(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var index = Array.IndexOf(args, "--save");

        var path = index >= 0 && index + 1 < args.Length
            ? args[index + 1]
            : Environment.GetEnvironmentVariable($"AHISTORY_{ArchiveOptions.SectionName}__{nameof(ArchiveOptions.DatabasePath)}")
              ?? Path.Combine(
                  Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                  "ahistory",
                  "archive.db");

        var options = new ArchiveOptions { DatabasePath = path };
        options.Validate();

        var directory = Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath));

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return options;
    }

    /// <summary>
    /// Where the copy taken before an upgrade goes: beside the save, named for the migration it
    /// predates, never overwriting an existing file.
    /// </summary>
    /// <remarks>Matches what `ahistory init --upgrade` does, so every head leaves the same trail.</remarks>
    public static string BackupPathFor(string savePath, IReadOnlyList<string> pending)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savePath);
        ArgumentNullException.ThrowIfNull(pending);

        var stage = pending[0].Split('_')[0];
        var candidate = $"{savePath}.pre-{stage}";

        for (var n = 2; File.Exists(candidate); n++)
        {
            candidate = $"{savePath}.pre-{stage}-{n}";
        }

        return candidate;
    }
}
