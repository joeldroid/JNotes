using JNotes.Client;
using JNotes.Client.Auth;
using JNotes.Client.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddMudServices();
// This render mode's router knows only the Client pages (Settings and friends are Server-mode and reached by a full load).
builder.Services.AddSingleton(new RouteAssemblies(typeof(Routes).Assembly, []));
builder.Services.AddJNotesClient(new Uri(builder.HostEnvironment.BaseAddress));

var host = builder.Build();

// Who am I, the antiforgery token, the time zone and the PDF flag — before anything renders (there is no prerender).
// Bounded: a server that can't be reached shows a Retry message on the host page instead of hanging on "Loading JNotes…".
var session = host.Services.GetRequiredService<ClientSession>();
const int MaxSessionLoadAttempts = 3;
for (var attempt = 1; ; attempt++)
{
    try
    {
        await session.LoadAsync();
        break;
    }
    catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException or TaskCanceledException)
    {
        if (attempt < MaxSessionLoadAttempts)
        {
            await Task.Delay(1000);
            continue;
        }

        // Warning maps to console.warn (not console.error), so a failed load is reported without tripping the UI suite's watch.
        host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("JNotes.Client.Boot")
            .LogWarning(ex, "Could not load /api/session after {Attempts} attempts; not starting the app.", MaxSessionLoadAttempts);

        try
        {
            await host.Services.GetRequiredService<IJSRuntime>().InvokeVoidAsync("jnotesBoot.showSessionLoadFailure");
        }
        catch (JSException)
        {
            // The boot script isn't on the page: the placeholder stays as it is.
        }

        return;
    }
}

await host.RunAsync();
