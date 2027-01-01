using Archive.Presentation;

namespace Archive.Web.Hosting;

/// <summary>
/// There is no dialog to open: the folder is on the server, and the person is not.
/// </summary>
/// <remarks>The import page lists the server's folders itself, through <see cref="ImportFolders"/>.</remarks>
public sealed class NoFolderPicker : IFolderPicker
{
    public Task<string?> PickAsync(string title) => Task.FromResult<string?>(null);
}
