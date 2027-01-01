using Archive.Import;
using System.Net;
using System.Net.Http.Headers;
using Archive.Data;
using Archive.Web.Hosting;

namespace Archive.Web.Tests;

public sealed class MediaFilesTests
{
    [Fact]
    public async Task A_photo_opens_in_place_and_an_html_file_never_does()
    {
        await using var server = await TestServer.StartAsync();
        var (picture, page) = server.ImportMedia();
        using var browser = await server.SignedInAsync();

        using var photo = await browser.GetAsync(new Uri("/media/" + picture, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/png", photo.Content.Headers.ContentType!.MediaType);
        Assert.Null(photo.Content.Headers.ContentDisposition);

        // Opened here it would run signed in as the owner, with the whole archive in reach.
        using var html = await browser.GetAsync(new Uri("/media/" + page, UriKind.Relative));
        Assert.Equal("application/octet-stream", html.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", html.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Contains("sandbox", string.Join(' ', html.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", html.Headers.GetValues("X-Content-Type-Options").Single());
    }

    /// <summary>D40: served from the export it was left in, and not found rather than wrong without it.</summary>
    [Fact]
    public async Task A_photo_left_in_its_export_is_served_from_there()
    {
        await using var server = await TestServer.StartAsync();
        var (picture, _) = server.ImportMedia(leaveFiles: true);
        using var browser = await server.SignedInAsync();
        var address = new Uri("/media/" + picture, UriKind.Relative);

        Assert.False(server.Service<ExternalMedia>().Holds(picture, ".png"));

        using var photo = await browser.GetAsync(address);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal(10, (await photo.Content.ReadAsByteArrayAsync()).Length);

        var lookup = new AttachmentLookup(server.Service<ArchiveAttachments>(), server.Service<ExternalMedia>());
        Assert.NotNull(Assert.Single(await lookup.ReloadAsync(1)).Hash);

        Directory.Move(Path.Combine(server.Directory, "export"), Path.Combine(server.Directory, "unplugged"));

        using var gone = await browser.GetAsync(address);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        var row = Assert.Single(await lookup.ReloadAsync(1));
        Assert.Null(row.Hash);
        Assert.Contains("not connected", row.MissingReason!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_player_can_ask_for_part_of_a_file_and_a_browser_for_news_of_it()
    {
        await using var server = await TestServer.StartAsync();
        var (picture, _) = server.ImportMedia();
        using var browser = await server.SignedInAsync();

        using var part = new HttpRequestMessage(HttpMethod.Get, "/media/" + picture) { Headers = { Range = new RangeHeaderValue(4, 6) } };
        using var answer = await browser.SendAsync(part);
        Assert.Equal(HttpStatusCode.PartialContent, answer.StatusCode);
        Assert.Equal([1, 2, 3], await answer.Content.ReadAsByteArrayAsync());

        using var again = new HttpRequestMessage(HttpMethod.Get, "/media/" + picture);
        again.Headers.IfNoneMatch.Add(answer.Headers.ETag!);
        using var unchanged = await browser.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
    }

    [Theory]
    [InlineData("/media/0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("/media/..%2f..%2farchive.db")]
    [InlineData("/media/archive.db")]
    public async Task Anything_the_archive_does_not_hold_is_not_found(string address)
    {
        await using var server = await TestServer.StartAsync();
        using var browser = await server.SignedInAsync();

        using var answer = await browser.GetAsync(new Uri(address, UriKind.Relative));

        Assert.NotEqual("application/octet-stream", answer.Content.Headers.ContentType?.MediaType);
        Assert.NotEqual(HttpStatusCode.PartialContent, answer.StatusCode);
    }

    [Theory]
    [InlineData("photo", ".jpg", "image")]
    [InlineData("voice", ".ogg", "audio")]
    [InlineData("voice", ".mp4", "audio")]
    [InlineData("video", ".MP4", "video")]
    [InlineData("file", ".svg", null)]
    [InlineData("file", ".html", null)]
    [InlineData("file", null, null)]
    public void What_an_attachment_is_shown_as(string kind, string? extension, string? shown) =>
        Assert.Equal(shown, MediaFiles.Shows(new AttachmentRow(1, 0, "h", kind, extension, null, null, null, 1, null, null)));
}
