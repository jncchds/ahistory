using Archive.Data;

namespace Archive.Presentation;

/// <summary>Which attachments may be opened, and how an attachment is described in words.</summary>
/// <remarks>
/// One list for both heads, because the danger is the same in both: these files came from other
/// people. What is listed is what is allowed rather than what is not.
/// </remarks>
public static class AttachmentTypes
{
    /// <summary>What a browser plays or draws in the page, with the type it is served as.</summary>
    private static readonly Dictionary<string, string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".bmp"] = "image/bmp",
        [".avif"] = "image/avif",
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".webm"] = "video/webm",
        [".mov"] = "video/quicktime",
        [".3gp"] = "video/3gpp",
        [".ogg"] = "audio/ogg",
        [".oga"] = "audio/ogg",
        [".opus"] = "audio/ogg",
        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".wav"] = "audio/wav",
        [".flac"] = "audio/flac",
        [".amr"] = "audio/amr",
    };

    /// <summary>The type to serve a file as so a browser shows it, or null for a download.</summary>
    public static string? InlineType(string? extension) => Inline.GetValueOrDefault(extension ?? string.Empty);

    /// <summary>
    /// Whether the desktop app may hand this file to whatever the system opens it with.
    /// </summary>
    /// <remarks>
    /// Opening is running for some kinds of file: a <c>.exe</c>, a <c>.bat</c>, a <c>.desktop</c>.
    /// The stored file is also the archive's only copy, and an editor that saves over it leaves
    /// bytes that no longer match the hash they are filed under. So what only gets looked at opens,
    /// and everything else is saved as a copy first.
    /// </remarks>
    public static bool OpensDirectly(string? extension) =>
        InlineType(extension) is not null
        || extension?.ToLowerInvariant() is ".heic" or ".heif" or ".pdf";

    /// <summary>What an attachment is called in a conversation.</summary>
    public static string Name(AttachmentRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var name = row.Kind switch
        {
            "photo" => "Photo",
            "voice" => "Voice message",
            "video_message" => "Video message",
            "sticker" => "Sticker",
            "animation" => "Animation",
            "thumbnail" => "Preview image",
            "video" => row.FileName ?? "Video",
            "audio" => row.FileName ?? "Audio",
            _ => row.FileName ?? "attachment",
        };

        return row.StickerEmoji is { } emoji ? $"{emoji} {name}" : name;
    }

    /// <summary>
    /// Why there is no file, in the words the importer or the connector recorded.
    /// </summary>
    /// <remarks>
    /// "Not included in the export" was said of all of them, which is wrong for a download the user's
    /// own size limit skipped. Telegram's marker is a sentence of its own in brackets, written for
    /// its export dialog, and is the one that is reworded.
    /// </remarks>
    public static string WhyMissing(AttachmentRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return string.IsNullOrWhiteSpace(row.MissingReason) || row.MissingReason.StartsWith('(')
            ? "not included in the export"
            : row.MissingReason;
    }
}
