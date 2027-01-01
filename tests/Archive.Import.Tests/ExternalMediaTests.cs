using Archive.Import.Synthetic;

namespace Archive.Import.Tests;

/// <summary>An import that leaves its files where they are (decisions.md D40).</summary>
public sealed class ExternalMediaTests
{
    private const string PhotoPath = "photos/photo_1.jpg";

    private static readonly TelegramAccount Sam = TelegramAccount.User(5001, "Sam Ruiz");

    private static string Write(TempSave save, string name = "account", int seed = 1)
    {
        var folder = save.Export(name, TelegramExportBuilder.Full()
            .Owner(777001, "Owner", "Synthetic")
            .Chat("Sam Ruiz", "personal_chat", 100, c => c
                .Message(1, DateTimeOffset.FromUnixTimeSeconds(1554221523), Sam, "look", m => m.Photo(PhotoPath, 100, 100))));

        SyntheticMedia.Write(folder, PhotoPath, seed);

        return folder;
    }

    private static ExternalMedia Outside(TempSave save) =>
        new(save.MediaStore, save.Database, new MediaFolders(save.ExportFolder("settings")));

    private static string HashOf(TempSave save) => save.Scalar<string>("SELECT hash FROM media;")!;

    private static long Places(TempSave save) => save.Scalar<long>("SELECT count(*) FROM media_location;");

    [Fact]
    public void Nothing_is_left_outside_unless_it_was_asked_for()
    {
        using var save = new TempSave();

        save.Import(Write(save));

        Assert.Equal(0, Places(save));
        Assert.Single(save.MediaFiles());
        Assert.Empty(Outside(save).Folders());
    }

    [Fact]
    public void A_file_left_in_its_export_is_found_there_and_not_copied()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);

        var stats = save.RunnerWith(outside).Run(folder, leaveFiles: true);

        Assert.Equal(1, stats.MediaLeftOutside);
        Assert.Equal(0, stats.MediaStored);
        Assert.Empty(save.MediaFiles());

        var hash = HashOf(save);
        Assert.True(outside.Exists(hash, ".jpg"));
        Assert.False(outside.Holds(hash, ".jpg"));
        Assert.Equal(Path.Combine(folder, "photos", "photo_1.jpg"), outside.PathFor(hash, ".jpg"));

        // P7: what is added to the save is the path inside the folder, the same on every system.
        Assert.Equal(PhotoPath, save.Scalar<string>("SELECT path FROM media_location;"));
    }

    [Fact]
    public void Importing_it_again_changes_nothing()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var runner = save.RunnerWith(Outside(save));

        runner.Run(folder, leaveFiles: true);
        var before = save.Digest();
        var place = save.Scalar<string>("SELECT import_id FROM media_location;");

        runner.Run(folder, leaveFiles: true);

        Assert.Equal(before, save.Digest());
        Assert.Equal(1, Places(save));
        Assert.Equal(place, save.Scalar<string>("SELECT import_id FROM media_location;"));
    }

    /// <summary>The next export of the same account reuses the name for another picture.</summary>
    [Fact]
    public void Another_picture_under_the_same_name_is_not_shown()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        SyntheticMedia.Write(folder, PhotoPath, seed: 2);
        File.SetLastWriteTimeUtc(Path.Combine(folder, PhotoPath), DateTime.UtcNow.AddMinutes(5));

        Assert.False(outside.Exists(HashOf(save), ".jpg"));
    }

    [Fact]
    public void A_copied_export_with_new_dates_is_still_recognised()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        File.SetLastWriteTimeUtc(Path.Combine(folder, PhotoPath), DateTime.UtcNow.AddDays(1));

        Assert.True(outside.Exists(HashOf(save), ".jpg"));
    }

    [Fact]
    public void A_folder_that_moved_is_found_once_it_is_pointed_at()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        var moved = folder + "-moved";
        Directory.Move(folder, moved);

        Assert.False(Assert.Single(outside.Folders()).IsReachable);
        Assert.False(outside.Exists(HashOf(save), ".jpg"));

        // The folder inside it has none of the files at the recorded paths.
        Assert.Throws<InvalidDataException>(() => outside.Relocate(folder, Path.Combine(moved, "photos")));

        outside.Relocate(folder, moved);

        Assert.True(outside.Exists(HashOf(save), ".jpg"));

        // Kept for the next start, and not in the save.
        Assert.True(Outside(save).Exists(HashOf(save), ".jpg"));
        Assert.Equal(folder, save.Scalar<string>("SELECT source_path FROM import;"));
    }

    [Fact]
    public async Task Copying_in_makes_the_archive_need_nothing_else()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        Assert.Equal(new CollectResult(1, 0), await outside.CollectAsync());
        Directory.Delete(folder, recursive: true);

        Assert.Empty(outside.Folders());
        Assert.True(outside.Holds(HashOf(save), ".jpg"));
    }

    [Fact]
    public async Task Copying_in_while_a_folder_is_gone_keeps_its_place()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);
        Directory.Delete(folder, recursive: true);

        Assert.Equal(new CollectResult(0, 1), await outside.CollectAsync());
        Assert.Equal(1, Places(save));
    }

    [Fact]
    public void Importing_again_the_usual_way_copies_what_was_left()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var runner = save.RunnerWith(Outside(save));
        runner.Run(folder, leaveFiles: true);

        runner.Run(folder);

        Assert.Equal(0, Places(save));
        Assert.Single(save.MediaFiles());
    }

    [Fact]
    public void A_file_the_archive_already_has_is_not_made_to_depend_on_a_folder()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var runner = save.RunnerWith(Outside(save));
        runner.Run(folder);

        runner.Run(folder, leaveFiles: true);

        Assert.Equal(0, Places(save));
        Assert.Single(save.MediaFiles());
    }

    /// <summary>A save somebody hands over can say anything in this table.</summary>
    [Theory]
    [InlineData("../secret.jpg")]
    [InlineData("photos/../../secret.jpg")]
    public void A_recorded_place_cannot_lead_out_of_the_folder(string path)
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        File.Move(Path.Combine(folder, PhotoPath), Path.Combine(Path.GetDirectoryName(folder)!, "secret.jpg"));
        save.Execute($"UPDATE media_location SET path = '{path}';");

        Assert.False(outside.Exists(HashOf(save), ".jpg"));
    }

    /// <summary>The same bytes under a name that would run must not be what opens.</summary>
    [Fact]
    public void A_recorded_place_with_another_kind_of_name_is_not_opened()
    {
        using var save = new TempSave();
        var folder = Write(save);
        var outside = Outside(save);
        save.RunnerWith(outside).Run(folder, leaveFiles: true);

        File.Move(Path.Combine(folder, PhotoPath), Path.Combine(folder, "photos", "photo_1.bat"));
        save.Execute("UPDATE media_location SET path = 'photos/photo_1.bat';");

        Assert.False(outside.Exists(HashOf(save), ".jpg"));
    }
}
