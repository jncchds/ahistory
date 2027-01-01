using Archive.Presentation;
using Archive.Web.Hosting;
using Microsoft.AspNetCore.Components;

namespace Archive.Web.Components;

/// <summary>
/// A page every device sees the same one of: Import, Accounts.
/// </summary>
/// <remarks>
/// Nothing here may touch the model directly. Changes go through <see cref="Do(Action)"/>, and what
/// is drawn goes inside a <c>SharedView</c>; see <see cref="SharedThread"/> for why.
/// </remarks>
public abstract class SharedPage<TModel> : Drawn
    where TModel : ViewModelBase
{
    [Inject] protected TModel Model { get; set; } = null!;

    [Inject] protected SharedThread Shared { get; set; } = null!;

    protected override void OnInitialized() => Follow(Model);

    protected override Task OnInitializedAsync() => Do(Model.RefreshAsync);

    protected Task Do(Func<Task> work) => Shared.InvokeAsync(work);

    protected Task Do(Action work) => Shared.InvokeAsync(work);
}
