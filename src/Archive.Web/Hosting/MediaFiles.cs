using Archive.Data;
using Archive.Media;
using Microsoft.Net.Http.Headers;

namespace Archive.Web.Hosting;

/// <summary>Serves what messages carried: photos, voice messages, files.</summary>
public static class MediaFiles
{
    /// <summary>
    /// What a browser may open in place. Everything else is handed over as a download.
    /// </summary>
    /// <remarks>
    /// The list is what is allowed rather than what is not, because these files came from other
    /// people. An HTML or SVG attachment opened from this address would run its script signed in
    /// as the owner, with the whole archive in reach. The type comes from here too, never from what
    /// the export claimed the file was.
    /// </remarks>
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

    public static string Url(string hash) => "/media/" + hash;

    /// <summary>How an attachment can be shown: "image", "audio", "video", or null for a download.</summary>
    /// <remarks>
    /// By the kind the platform gave it first: a voice message and a video can share an extension.
    /// </remarks>
    public static string? Shows(AttachmentRow attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        if (attachment.Extension is null || !Inline.TryGetValue(attachment.Extension, out var type))
        {
            return null;
        }

        return attachment.Kind is "voice" or "audio" && !type.StartsWith("image/", StringComparison.Ordinal)
            ? "audio"
            : type[..type.IndexOf('/', StringComparison.Ordinal)];
    }

    public static void MapMediaFiles(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/media/{hash:regex(^[0-9a-f]{{64}}$)}", (
            string hash, HttpContext context, ArchiveAttachments attachments, IMediaStore store) =>
        {
            if (attachments.Find(hash) is not { } file || !store.Exists(file.Hash, file.Extension))
            {
                return Results.NotFound();
            }

            var type = Inline.GetValueOrDefault(file.Extension ?? string.Empty);
            var headers = context.Response.Headers;

            // Asked about every time, and answered "unchanged" from the hash: a photo must not stay
            // readable in a browser that has since been signed out.
            headers.CacheControl = "private, no-cache";
            headers.ContentSecurityPolicy = "default-src 'none'; sandbox";

            return Results.File(
                store.PathFor(file.Hash, file.Extension),
                type ?? "application/octet-stream",
                fileDownloadName: type is null ? file.FileName ?? "attachment" + file.Extension : null,
                entityTag: new EntityTagHeaderValue($"\"{file.Hash}\""),
                enableRangeProcessing: true);
        });
    }
}
