namespace Archive.Data.Tests;

public sealed class ArchiveAttachmentsTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void Every_attachment_comes_back_in_order_including_one_the_export_left_out()
    {
        using var db = Archive();
        var attachments = new ArchiveAttachments(db.Database);

        var found = attachments.ForMessages([1, 2]);

        Assert.Equal([(1, 0), (1, 1)], found.Select(a => (a.MessageId, a.Ordinal)));
        Assert.Equal((".jpg", 640L), (found[0].Extension, found[0].Width));
        Assert.Null(found[1].Hash);
        Assert.Equal("plan.pdf", found[1].FileName);
        Assert.Empty(attachments.ForMessages([]));
    }

    [Fact]
    public void A_file_is_found_by_its_hash_and_nothing_else()
    {
        using var db = Archive();
        var attachments = new ArchiveAttachments(db.Database);

        Assert.Equal(new StoredFile(Hash, ".jpg", "view.jpg"), attachments.Find(Hash));
        Assert.Null(attachments.Find("../archive.db"));
    }

    private static TempDatabase Archive()
    {
        var db = new TempDatabase();
        Seed.Basics(db);
        Seed.Message(db, "1", "one");
        Seed.Message(db, "2", "two");
        db.Execute($"""
            INSERT INTO media (hash, byte_size, extension, media_kind, width, height, first_import_id, created_utc)
            VALUES ('{Hash}', 10, '.jpg', 'photo', 640, 480, '{Seed.ImportId}', '2020-01-01T00:00:00.0000000+00:00');

            INSERT INTO message_media (message_id, ordinal, media_hash, export_path, original_filename)
            VALUES (1, 1, NULL, 'plan.pdf', 'plan.pdf'), (1, 0, '{Hash}', 'view.jpg', 'view.jpg');
            """);

        return db;
    }
}
