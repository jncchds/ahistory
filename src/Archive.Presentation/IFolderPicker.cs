namespace Archive.Presentation;

/// <summary>
/// Asks the user for a folder.
/// </summary>
/// <remarks>
/// An interface so view models stay free of Avalonia and can be tested without a window. The
/// web head has no dialog to open — the folder is on the server, not on the device holding the
/// browser — so it lists the server's folders in the page instead (decisions.md D37).
/// </remarks>
public interface IFolderPicker
{
    Task<string?> PickAsync(string title);
}
