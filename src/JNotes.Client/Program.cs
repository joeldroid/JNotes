using JNotes.Client;
using JNotes.Client.Auth;
using JNotes.Client.Routing;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddMudServices();
// This render mode's router knows only the Client pages (Settings and friends are Server-mode and reached by a full load).
builder.Services.AddSingleton(new RouteAssemblies(typeof(Routes).Assembly, []));
builder.Services.AddJNotesClient(new Uri(builder.HostEnvironment.BaseAddress));

var host = builder.Build();

// Who am I, the antiforgery token, the time zone and the PDF flag — before anything renders (there is no prerender).
await host.Services.GetRequiredService<ClientSession>().LoadAsync();

await host.RunAsync();
