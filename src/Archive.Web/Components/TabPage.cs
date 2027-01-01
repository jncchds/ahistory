using Archive.Presentation;
using Archive.Web.Hosting;
using Microsoft.AspNetCore.Components;

namespace Archive.Web.Components;

/// <summary>A page belonging to one browser tab.</summary>
public abstract class TabPage<TModel> : Drawn
    where TModel : ViewModelBase
{
    [Inject] protected TModel Model { get; set; } = null!;

    [Inject] protected OpenSave Save { get; set; } = null!;

    [Inject] protected NavigationManager Navigation { get; set; } = null!;

    protected override void OnInitialized()
    {
        Follow(Model);
        Save.Changed += OnArchiveChanged;
    }

    /// <summary>Loaded on every visit, so a page never shows numbers from before the archive changed.</summary>
    protected override Task OnInitializedAsync() => Model.RefreshAsync();

    /// <summary>Something else changed the archive while this was open: an import on another device, say.</summary>
    private void OnArchiveChanged() => _ = InvokeAsync(() => IsGone ? Task.CompletedTask : Model.RefreshAsync());

    protected override void Dispose(bool disposing)
    {
        Save.Changed -= OnArchiveChanged;

        base.Dispose(disposing);
    }
}
