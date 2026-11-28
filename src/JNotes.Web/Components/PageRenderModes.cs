using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace JNotes.Web.Components;

/// <summary>
/// Which render mode a request's page runs in. <c>App.razor</c> asks per request, because the choice is per page load
/// (one global router per load): static SSR for the forms that write the auth cookie, a Server circuit for
/// Administration (it needs Core's services directly), and WebAssembly for everything else. Prerender is off in both
/// interactive modes, so no page ever executes on the server before its own mode starts, and ".mud-layout exists"
/// reliably means "interactive".
/// </summary>
internal static class PageRenderModes
{
    public static readonly IComponentRenderMode WebAssembly = new InteractiveWebAssemblyRenderMode(prerender: false);

    public static readonly IComponentRenderMode Server = new InteractiveServerRenderMode(prerender: false);

    public static IComponentRenderMode? ForPath(PathString path)
    {
        if (path.StartsWithSegments("/login") || path.StartsWithSegments("/setup") || path.StartsWithSegments("/Error", StringComparison.OrdinalIgnoreCase))
        {
            return null; // static SSR
        }

        // Administration is the only page left on a circuit. /account and /account/change-password run in WebAssembly.
        if (path.StartsWithSegments("/settings"))
        {
            return Server;
        }

        return WebAssembly;
    }
}
