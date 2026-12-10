using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace JNotes.Web.Components;

/// <summary>
/// Which render mode a request's page runs in. <c>App.razor</c> asks per request, because the choice is per page load
/// (one global router per load). There are two: static SSR for the forms that write the auth cookie and for the error page,
/// and WebAssembly for every interactive page. Prerender is off, so no interactive page ever executes on the server, and
/// ".jn-shell exists" reliably means "interactive".
/// </summary>
internal static class PageRenderModes
{
    public static readonly IComponentRenderMode WebAssembly = new InteractiveWebAssemblyRenderMode(prerender: false);

    public static IComponentRenderMode? ForPath(PathString path)
    {
        if (path.StartsWithSegments("/login") || path.StartsWithSegments("/setup") || path.StartsWithSegments("/Error", StringComparison.OrdinalIgnoreCase))
        {
            return null; // static SSR
        }

        return WebAssembly;
    }
}
