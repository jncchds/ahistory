using Archive.Data;
using Archive.Media;
using Archive.Presentation;
using Microsoft.Net.Http.Headers;

namespace Archive.Web.Hosting;

/// <summary>Serves what messages carried: photos, voice messages, files.</summary>
/// <remarks>
/// What opens in place is a list of what is allowed (<see cref="AttachmentTypes"/>), and everything
/// else is handed over as a download. An HTML or SVG attachment opened from this address would run
/// its script signed in as the owner, with the whole archive in reach. The type comes from that
/// list too, never from what the export claimed the file was.
/// </remarks>
public static class MediaFiles
{
    public static string Url(string hash) => "/media/" + hash;

    /// <summary>How an attachment can be shown: "image", "audio", "video", or null for a download.</summary>
    /// <remarks>
    /// By the kind the platform gave it first: a voice message and a video can share an extension.
    /// </remarks>
    public static string? Shows(AttachmentRow attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);

        if (AttachmentTypes.InlineType(attachment.Extension) is not { } type)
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

            var type = AttachmentTypes.InlineType(file.Extension);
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
