using Archive.Data;
using Archive.Import.Synthetic;
using Archive.Presentation;
using Archive.Ui.Views;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Archive.Ui.Tests;

/// <summary>Opening what a message carried, from both conversation pages.</summary>
[Collection(Headless.Collection)]
public sealed class AttachmentTests
{
    private const string PhotoPath = "photos/photo_1.jpg";
    private const string ScriptPath = "files/setup.bat";

    private static DateTimeOffset At(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix);

    /// <summary>A photo, a file that would run, and a voice message the export left out.</summary>
    private static void Import(TempSave save)
    {
        var folder = save.WriteExport("files", TelegramExportBuilder.Full()
            .Owner(777001, "Owner", "Synthetic")
            .Chat("Sam Ruiz", "personal_chat", 100, c => c
                .Message(1, At(1554221523), TempSave.Sam, "look", m => m.Photo(PhotoPath, 100, 100))
                .Message(2, At(1554221600), TempSave.Sam, "run this", m => m.File(ScriptPath, null, "text/plain"))
                .Message(3, At(1554221700), TempSave.Sam, "listen", m => m.File(
                    "(File not included. Change data exporting settings to download.)", "voice_message", "audio/ogg"))
                .Message(4, At(1554221800), TempSave.Owner, "no thanks")));

        SyntheticMedia.Write(folder, PhotoPath, seed: 1);
        SyntheticMedia.Write(folder, ScriptPath, seed: 2);

        save.Runner.Run(folder);
    }

    [Fact]
    public async Task A_photo_opens_from_both_conversation_pages()
    {
        using var save = new TempSave();
        Import(save);
        var system = new FakeOpener();

        var threads = new ThreadsViewModel(save.Queries, attachments: save.Attachments(system));
        await threads.RefreshAsync();
        await Assert.Single(threads.Messages[0].Attachments).OpenCommand.ExecuteAsync(null);

        var person = new PersonViewModel(save.Queries, save.Conversation, attachments: save.Attachments(system));
        await person.RefreshAsync();
        await Assert.Single(person.Items.OfType<MessageItem>().First().Attachments).OpenCommand.ExecuteAsync(null);

        Assert.Equal(2, system.Opened.Count);
        Assert.All(system.Opened, path => Assert.True(File.Exists(path)));
        Assert.All(system.Opened, path => Assert.EndsWith(".jpg", path, StringComparison.Ordinal));
        Assert.Null(threads.Error);
        Assert.Null(person.Error);
    }

    /// <summary>Opening some kinds of file is running them, and these came from other people.</summary>
    [Fact]
    public async Task A_file_that_could_run_is_saved_rather_than_opened()
    {
        using var save = new TempSave();
        Import(save);
        var system = new FakeOpener();

        var page = new ThreadsViewModel(save.Queries, attachments: save.Attachments(system));
        await page.RefreshAsync();

        var script = Assert.Single(page.Messages[1].Attachments);
        await script.OpenCommand.ExecuteAsync(null);

        Assert.Empty(system.Opened);
        Assert.Single(system.Saved);
        Assert.StartsWith("Save", script.Action, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_the_export_left_out_says_so_and_plain_text_carries_nothing()
    {
        using var save = new TempSave();
        Import(save);

        var page = new ThreadsViewModel(save.Queries, attachments: save.Attachments(new FakeOpener()));
        await page.RefreshAsync();

        var missing = Assert.Single(page.Messages[2].Attachments);

        Assert.False(missing.HasFile);
        Assert.EndsWith("not included in the export", missing.MissingLabel, StringComparison.Ordinal);
        Assert.Empty(page.Messages[3].Attachments);
    }

    /// <summary>A database copied without its media folder is the ordinary way to get here.</summary>
    [Fact]
    public async Task A_file_gone_from_the_media_folder_is_explained_on_the_page()
    {
        using var save = new TempSave();
        Import(save);
        var system = new FakeOpener();

        var page = new ThreadsViewModel(save.Queries, attachments: save.Attachments(system));
        await page.RefreshAsync();

        Directory.Delete(save.MediaStore.Root, recursive: true);
        await Assert.Single(page.Messages[0].Attachments).OpenCommand.ExecuteAsync(null);

        Assert.Empty(system.Opened);
        Assert.Contains("media folder", page.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_system_with_nothing_to_open_it_with_is_said_so()
    {
        using var save = new TempSave();
        Import(save);

        var page = new ThreadsViewModel(save.Queries, attachments: save.Attachments(new FakeOpener { Opens = false }));
        await page.RefreshAsync();
        await Assert.Single(page.Messages[0].Attachments).OpenCommand.ExecuteAsync(null);

        Assert.Contains(".jpg", page.Error!, StringComparison.Ordinal);
    }

    /// <summary>Without a way to open files — the web head — the page does not ask for them.</summary>
    [Fact]
    public async Task Without_an_opener_the_page_only_counts_them()
    {
        using var save = new TempSave();
        Import(save);

        var page = new ThreadsViewModel(save.Queries);
        await page.RefreshAsync();

        Assert.Empty(page.Messages[0].Attachments);
        Assert.True(page.Messages[0].ShowsAttachmentCount);
    }

    [Theory]
    [InlineData("larger than the 20 MB limit in settings", "larger than the 20 MB limit in settings")]
    [InlineData("(File not included. Change data exporting settings to download.)", "not included in the export")]
    [InlineData(null, "not included in the export")]
    public void Why_a_file_is_missing_is_what_was_recorded(string? recorded, string shown) =>
        Assert.Equal(shown, AttachmentTypes.WhyMissing(
            new AttachmentRow(1, 0, null, null, null, null, null, null, null, null, null, recorded)));

    [Theory]
    [InlineData(".JPG", true)]
    [InlineData(".ogg", true)]
    [InlineData(".pdf", true)]
    [InlineData(".exe", false)]
    [InlineData(".desktop", false)]
    [InlineData(".html", false)]
    [InlineData(".docx", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void What_opens_directly(string? extension, bool opens) =>
        Assert.Equal(opens, AttachmentTypes.OpensDirectly(extension));

    /// <summary>A binding that does not resolve draws nothing, and every other test here passes.</summary>
    [Fact]
    public Task Both_pages_draw_a_button_for_a_file_and_words_for_a_missing_one() => Headless.RunAsync(async () =>
    {
        using var save = new TempSave();
        Import(save);
        var attachments = save.Attachments(new FakeOpener());

        var threads = new ThreadsViewModel(save.Queries, attachments: attachments);
        await threads.RefreshAsync();
        var person = new PersonViewModel(save.Queries, save.Conversation, attachments: attachments);
        await person.RefreshAsync();

        foreach (var view in new Control[] { new ThreadsView { DataContext = threads }, new PersonView { DataContext = person } })
        {
            var window = new Window { Width = 1200, Height = 900, Content = view };
            window.Show();
            window.UpdateLayout();

            var buttons = view.GetVisualDescendants().OfType<Button>()
                .Where(b => b.Classes.Contains("attachment") && b.IsEffectivelyVisible).ToArray();
            var words = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty).ToArray();

            Assert.Equal(2, buttons.Length);
            Assert.All(buttons, b => Assert.NotNull(b.Command));
            Assert.Contains(words, t => t.StartsWith("Photo", StringComparison.Ordinal));
            Assert.Contains(words, t => t.EndsWith("not included in the export", StringComparison.Ordinal));
            Assert.DoesNotContain(words, t => t.Contains("attachment(s)", StringComparison.Ordinal));

            window.Close();
        }
    });

    private sealed class FakeOpener : IFileOpener
    {
        internal List<string> Opened { get; } = [];

        internal List<string> Saved { get; } = [];

        internal bool Opens { get; init; } = true;

        public Task<bool> OpenAsync(string path)
        {
            Opened.Add(path);

            return Task.FromResult(Opens);
        }

        public Task SaveCopyAsync(string path, string suggestedName)
        {
            Saved.Add(suggestedName);

            return Task.CompletedTask;
        }
    }
}
