using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Codex.Web.Components.Shared;

/// <summary>Leaves its content as it was last drawn while <see cref="When"/> is true: a long list behind an open dialog, which a letter
/// typed in the dialog would draw again. The first render after it turns false brings the content up to date.</summary>
public sealed class RenderHold : ComponentBase
{
    [Parameter] public bool When { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }

    protected override bool ShouldRender() => !When;

    protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, ChildContent);
}
