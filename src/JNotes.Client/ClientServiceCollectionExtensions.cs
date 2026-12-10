using JNotes.Client.Api;
using JNotes.Client.Auth;
using JNotes.Client.Time;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Client;

public static class ClientServiceCollectionExtensions
{
    /// <summary>
    /// Registers the browser-side implementations of the Contracts service interfaces (each one calls the <c>/api</c>
    /// endpoints through <see cref="JNotesApiClient"/>), the session-backed authentication state and the markdown renderer.
    /// </summary>
    public static IServiceCollection AddJNotesClient(this IServiceCollection services, Uri baseAddress)
    {
        // One HttpClient for the whole app (not IHttpClientFactory: its handler scopes don't see the app's NavigationManager).
        services.AddScoped(_ => new HttpClient { BaseAddress = baseAddress });
        services.AddScoped<ClientSession>();
        services.AddScoped<IUnauthorizedHandler, NavigationUnauthorizedHandler>();
        services.AddScoped<JNotesApiClient>();

        services.AddScoped<INoteService, HttpNoteService>();
        services.AddScoped<INoteSharingService, HttpNoteSharingService>();
        services.AddScoped<IImageUploadService, HttpImageUploadService>();
        services.AddScoped<IAccountService, HttpAccountService>();
        services.AddScoped<IApiTokenService, HttpApiTokenService>();
        services.AddScoped<IAdministrationService, HttpAdministrationService>();
        services.AddScoped<IAppTimeZoneProvider, SessionTimeZoneProvider>();
        services.AddSingleton<IMarkdownRenderer, MarkdownRenderer>();

        services.AddAuthorizationCore();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, SessionAuthenticationStateProvider>();

        return services;
    }
}
