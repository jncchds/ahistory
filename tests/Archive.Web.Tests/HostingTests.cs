using Archive.Web.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Archive.Web.Tests;

public sealed class HostingTests
{
    [Fact]
    public void Import_offers_the_folders_under_its_root_and_nothing_else()
    {
        var parent = TestServer.NewDirectory();
        var root = Path.Combine(parent, "imports");
        Directory.CreateDirectory(Path.Combine(root, "telegram", "photos"));
        Directory.CreateDirectory(Path.Combine(root, ".hidden"));
        Directory.CreateDirectory(Path.Combine(parent, "imports-old"));

        var folders = new ImportFolders(new WebOptions { ImportRoot = root });

        Assert.Equal(["telegram"], folders.Inside(string.Empty));
        Assert.Equal(["photos"], folders.Inside("telegram"));
        Assert.Equal(Path.Combine(root, "telegram"), folders.Resolve("telegram"));

        foreach (var outside in new[] { "..", "../imports-old", "telegram/../..", "/", "/etc", "missing" })
        {
            Assert.Null(folders.Resolve(outside));
            Assert.Null(folders.Inside(outside));
        }
    }

    [Fact]
    public void Without_a_root_there_is_nothing_to_import_from()
    {
        var folders = new ImportFolders(new WebOptions());

        Assert.False(folders.IsAvailable);
        Assert.Null(folders.Resolve(string.Empty));
    }

    [Fact]
    public async Task Work_on_the_shared_thread_runs_in_order_and_never_at_once()
    {
        var shared = new SharedThread(NullLogger<SharedThread>.Instance);
        var order = new List<int>();
        var inside = 0;

        // The list is not safe to share and is not locked: that is what is being tested.
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => shared.InvokeAsync(async () =>
        {
            Assert.Equal(1, Interlocked.Increment(ref inside));
            order.Add(i);
            Interlocked.Decrement(ref inside);

            await Task.Yield();

            // Back on the same thread after waiting, as on a desktop's.
            Assert.Same(shared, SynchronizationContext.Current);
        })));

        Assert.Equal(Enumerable.Range(0, 200), order);
    }

    [Fact]
    public async Task A_failure_on_the_shared_thread_reaches_whoever_asked_and_stops_nothing()
    {
        var shared = new SharedThread(NullLogger<SharedThread>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => shared.InvokeAsync(() => throw new InvalidOperationException()));

        shared.Post(_ => throw new InvalidOperationException(), null);

        var ran = false;
        await shared.InvokeAsync(() => { ran = true; });

        Assert.True(ran);
    }

    [Fact]
    public void An_address_does_not_say_who_it_is_about()
    {
        // What a WhatsApp contact's id looks like: the number is all there is to key them by.
        const string id = "p:whatsapp:+491701234567";

        Assert.Matches("^/conversations/[0-9a-f]{16}\\?message=42$", PageKey.Conversation(id, 42));
        Assert.Equal(PageKey.Of(id), PageKey.Of(id));
        Assert.NotEqual(PageKey.Of(id), PageKey.Of(id + "0"));
    }
}
