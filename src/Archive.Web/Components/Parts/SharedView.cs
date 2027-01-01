using Archive.Web.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Archive.Web.Components.Parts;

/// <summary>Draws a shared page while nothing is changing it.</summary>
public sealed class SharedView : ComponentBase
{
    [Inject] private SharedThread Shared { get; set; } = null!;

    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder) =>
        Shared.Read(() => ChildContent?.Invoke(builder));
}
