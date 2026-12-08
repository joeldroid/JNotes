using JNotes.Client.Routing;
using JNotes.Contracts;
using JNotes.Contracts.Api;
using JNotes.Core;
using JNotes.Core.Agents;
using JNotes.Core.Data;
using JNotes.Core.Export;
using JNotes.Core.Images;
using JNotes.Core.Notes;
using JNotes.Core.Storage;
using JNotes.Core.Users;
using JNotes.Web;
using JNotes.Web.Api;
using JNotes.Web.Auth;
using JNotes.Web.Components;
using JNotes.Web.Export;
using JNotes.Web.Hosting;
using JNotes.Web.Images;
using JNotes.Web.Indexing;
using JNotes.Web.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.Net.Http.Headers;

// No args: command-line arguments are deliberately not a configuration source (see EnvironmentOnlyConfiguration).
var builder = WebApplication.CreateBuilder();
builder.UseEnvironmentVariablesOnly();

// Add services to the container.
builder.Services.AddJNotesCore(builder.Configuration);
// Periodic index reconciliation — interval controlled by AUTO_INDEX_INTERVAL_MINUTES (0 disables).
builder.Services.AddHostedService<AutoIndexBackgroundService>();
// Periodic unused-image cleanup — unlike the above, the interval is an admin setting in the app (default 7 days, 0 = off).
builder.Services.AddHostedService<ImageCleanupBackgroundService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserContext, AuthenticatedCurrentUserContext>();
// Same Core-interface, Web-implementation split as ICurrentUserContext: the PDF's static assets are Web's
// wwwroot. Registered always (even with the feature off) so Development's ValidateOnBuild can resolve NoteExportService.
builder.Services.AddSingleton<IPdfExportAssetSource, WebRootPdfExportAssetSource>();

// Persisted alongside the notes (the same bind-mounted volume in Docker) rather than the
// container's ephemeral filesystem — without this, the keys used to sign the auth cookie are
// regenerated on every restart, silently signing everyone out (ASP.NET Core logs a DataProtection
// warning about exactly this if left at its default).
// This used to derive from the old SQLite database file's directory; there is no local database
// file any more (Postgres may be on another host entirely), so it's its own key. When unset it
// falls back to a "keys" folder beside NOTES_PATH, which reproduces the old location for both defaults
// (App_Data/notes -> App_Data/keys, /data/notes -> /data/keys). Read directly off IConfiguration,
// like the OIDC values below, since this must be decided before the DI container exists.
// A blank value counts as unset (a compose `KEY=${KEY:-}` passthrough yields an empty string).
var notesPath = string.IsNullOrWhiteSpace(builder.Configuration["NOTES_PATH"]) ? "notes" : builder.Configuration["NOTES_PATH"]!;
var keysDirectory = string.IsNullOrWhiteSpace(builder.Configuration["DATA_PROTECTION_KEYS_PATH"])
    ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(notesPath))!, "keys")
    : builder.Configuration["DATA_PROTECTION_KEYS_PATH"]!;
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(nameof(UserRole.Admin)));
});
builder.Services.AddCascadingAuthenticationState();
// Registered after AddCascadingAuthenticationState() so it wins (last registration for a service wins).
builder.Services.AddScoped<AuthenticationStateProvider, JNotesRevalidatingAuthenticationStateProvider>();

var authBuilder = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/access-denied";
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = CookiePrincipalValidator.ValidateAsync;
        // The JSON API must never answer with a 302 to an HTML page (or the access-denied page): a 401/403 with no redirect.
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else
            {
                context.Response.Redirect(context.RedirectUri);
            }

            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
            }
            else
            {
                context.Response.Redirect(context.RedirectUri);
            }

            return Task.CompletedTask;
        };
    });

// Access tokens for the MCP endpoint: a second, never-default scheme, and only when MCP_ENABLED. Registration-time decision
// like OIDC below, so the same flat key is read off IConfiguration here (AddJNotesCore reads it into McpOptions too).
var mcpEnabled = McpOptions.ParseEnabled(builder.Configuration["MCP_ENABLED"]);
if (mcpEnabled)
{
    authBuilder.AddScheme<AuthenticationSchemeOptions, BearerTokenHandler>(BearerTokenHandler.SchemeName, configureOptions: null);

    // The MCP server (streamable HTTP, stateless: every POST stands alone, so no session state and nothing to scale or lose
    // on a restart) with the note tools: the read-only ones and the write ones (owner-only, scope-checked per tool). Per-token request
    // budget: McpRateLimiter, applied by middleware below; the tighter per-token write budget (McpWriteRateLimiter) is taken by the write tools.
    builder.Services.AddScoped<McpCaller>();
    builder.Services.AddOptions<McpRateLimitOptions>();
    builder.Services.AddSingleton<McpRateLimiter>();
    builder.Services.AddSingleton<McpWriteRateLimiter>();
    builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = "jnotes", Title = "JNotes", Version = AppVersion.Current };
            options.ServerInstructions = McpServerInstructions.Text;
        })
        .WithHttpTransport(options => options.Stateless = true)
        .WithTools<NoteTools>()
        .WithTools<NoteWriteTools>();
}

// OidcOptions is normally resolved through DI once the container is built, but AddOpenIdConnect
// must be decided here, at registration time — read the same flat env vars AddJNotesCore reads,
// directly off IConfiguration, just for this one startup-time decision.
var oidcAuthority = builder.Configuration["OIDC_AUTHORITY"];
var oidcClientId = builder.Configuration["OIDC_CLIENT_ID"];
var oidcClientSecret = builder.Configuration["OIDC_CLIENT_SECRET"];
var oidcConfigured = !string.IsNullOrWhiteSpace(oidcAuthority) && !string.IsNullOrWhiteSpace(oidcClientId) && !string.IsNullOrWhiteSpace(oidcClientSecret);

if (oidcConfigured)
{
    authBuilder.AddOpenIdConnect(options =>
    {
        options.Authority = oidcAuthority;
        options.ClientId = oidcClientId;
        options.ClientSecret = oidcClientSecret;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.UsePkce = true;
        options.SaveTokens = false;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("email");
        options.Scope.Add("profile");
        // Raw IdP claim names ("sub"/"email") come through unmapped — avoids legacy long-URI remapping surprises.
        options.MapInboundClaims = false;
        options.Events = new OpenIdConnectEvents { OnTokenValidated = OidcAccountLinker.OnTokenValidatedAsync };
    });
}

// The /api group validates this header on every non-GET (ApiAntiforgeryFilter); GET /api/session hands out the token.
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = ApiHeaders.Antiforgery;
    // Secure whenever the request is HTTPS, as the sign-in cookie already is. This cookie's default is never.
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddProblemDetails();
// Source-generated JSON for every /api DTO — the same context the browser client serializes with.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, JNotesJsonContext.Default));

// The Server-mode router (Settings, Login, Setup, Error) knows only Web's own pages; the browser registers the
// Client assembly instead, so a link into the other mode is a full page load (PageRenderModes, CLAUDE.md "Render-mode split").
builder.Services.AddSingleton(new RouteAssemblies(typeof(Program).Assembly, []));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

var app = builder.Build();

// Apply pending EF Core migrations, seed the in-memory "has anyone been set up yet" flag, and
// reconcile every user's PostgreSQL note index against their notes folder before serving traffic, so
// files added/edited/removed while the app wasn't running are picked up immediately. See
// JNotes.Core.HostExtensions. There's no more auto-created default user — the first admin is
// created for real, with a real password, through /setup.
await app.Services.MigrateJNotesDatabaseAsync();
await app.Services.InitializeSetupStateAsync();
await app.Services.RunStartupReconciliationAsync();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") || (mcpEnabled && context.Request.Path.StartsWithSegments("/mcp")))
    {
        // /api and /mcp answer with JSON (problems, JSON-RPC) or a bare 401, never the HTML /not-found page, and nothing in
        // them is cacheable (this also covers the 401s the endpoint filters never see).
        context.Features.Get<IStatusCodePagesFeature>()!.Enabled = false;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
    }

    return next(context);
});
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();
if (mcpEnabled)
{
    // After UseAuthorization: only there is HttpContext.User the bearer principal, and a request without a valid token was already answered 401.
    app.UseMiddleware<McpRateLimitMiddleware>();
}

// Redirects every request to /setup until the first admin exists — no way to use the app (or even
// see /login) before that — and, symmetrically, redirects a stale/bookmarked /setup away once an
// admin exists, so it's never a way to mint a second "first admin". Both directions are handled
// here, in plain middleware, rather than the latter also being attempted as a NavigateTo() inside
// Setup.razor's OnInitialized: a component-level redirect during static SSR only short-circuits
// rendering if it fires before the response has started, which this app's page (nested under
// App.razor's <head>/<Routes> output) cannot rely on — it was silently falling through to render
// EditForm with a null Model and crashing with "EditForm requires either a Model parameter, or an
// EditContext parameter". Requests for a static asset (css/js/fonts/images — anything with a file
// extension) and the SignalR circuit endpoint are let through untouched either way, or /setup's own
// page would render unstyled/non-interactive.
app.Use(async (context, next) =>
{
    var setupState = context.RequestServices.GetRequiredService<ISetupStateProvider>();
    var path = context.Request.Path;
    var isAsset = Path.HasExtension(path.Value) || path.StartsWithSegments("/_blazor") || path.StartsWithSegments("/api")
        || (mcpEnabled && path.StartsWithSegments("/mcp"));

    if (isAsset)
    {
        await next(context);
        return;
    }

    if (!setupState.IsSetupComplete && !path.StartsWithSegments("/setup"))
    {
        context.Response.Redirect("/setup");
        return;
    }

    if (setupState.IsSetupComplete && path.StartsWithSegments("/setup"))
    {
        context.Response.Redirect("/");
        return;
    }

    await next(context);
});

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(JNotes.Client.Routes).Assembly);
app.MapJNotesApi();
if (mcpEnabled)
{
    // Its own scheme only: the cookie never authenticates /mcp (and the bearer token never authenticates /api). With MCP off
    // this is never mapped, so /mcp is an ordinary 404.
    app.MapMcp("/mcp").RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = BearerTokenHandler.SchemeName });
}

app.MapGet("/login/oidc", (string? returnUrl, bool? reauth) =>
    {
        // The OIDC scheme exists only when configured; challenging it otherwise would throw.
        if (!oidcConfigured)
        {
            return Results.Redirect("/login");
        }

        var properties = new OpenIdConnectChallengeProperties { RedirectUri = LocalUrl.OrHome(returnUrl) };
        if (reauth == true)
        {
            // Force a real re-prompt (used before an OIDC-only account sets its first password).
            properties.Prompt = "login";
            properties.MaxAge = TimeSpan.Zero;
        }

        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    })
    .AllowAnonymous();

// Serves an uploaded image from the *caller's own* images folder, so another user's file name is
// just a 404 — no user id in the URL to spoof. Names are generated GUIDs and never reused, hence
// the long immutable cache; nosniff so a browser never second-guesses the image content type.
app.MapGet("/images/{fileName}", async (string fileName, IImageService images, HttpContext context, CancellationToken cancellationToken) =>
{
    var image = await images.OpenAsync(fileName, cancellationToken);
    if (image is null)
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    return Results.Stream(image.Stream, image.ContentType);
}).RequireAuthorization();

// The same, for a viewer who isn't the note's owner: an image of a note shared with them, served from the
// *owner's* folder after INoteService re-checks access to the note on every request (a Read viewer also needs the
// note's text to mention the file). Still no user id in the URL. Unlike /images this can't be immutable: a revoked
// share must stop working, so it's `no-cache` (revalidate every time) with an ETag, which makes the revalidation a
// cheap 304 once the access check has passed. Runs in an ordinary request scope, so the ICurrentUserContext gotcha doesn't apply.
app.MapGet("/notes/{noteId:guid}/images/{fileName}", async (Guid noteId, string fileName, INoteImageReader notes, HttpContext context, CancellationToken cancellationToken) =>
{
    ImageContent? image;
    try
    {
        image = await notes.OpenImageAsync(noteId, fileName, cancellationToken);
    }
    catch (NoteNotFoundException)
    {
        return Results.NotFound();
    }

    if (image is null)
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "private, no-cache";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    return Results.Stream(image.Stream, image.ContentType, entityTag: new EntityTagHeaderValue($"\"{fileName}\""));
}).RequireAuthorization();

// Optional PDF export: mapped only when GOTENBERG_URL is valid, so with the feature off the route simply 404s like any unknown URL.
var pdfExport = app.Services.GetRequiredService<IOptions<PdfExportOptions>>().Value;
if (pdfExport.IsEnabled)
{
    app.MapNotePdfExport();
}
else if (!string.IsNullOrWhiteSpace(pdfExport.GotenbergUrl))
{
    // Never log the URL itself; it may contain credentials.
    app.Logger.LogWarning("GOTENBERG_URL is set but isn't an absolute http(s) URL — PDF export is disabled.");
}

app.MapPost("/logout", async (HttpContext context) =>
{
    // The sign-out form carries no antiforgery token (see SameOriginRequest), so refuse a post another site started.
    if (!SameOriginRequest.IsAllowed(context.Request))
    {
        return Results.Redirect("/");
    }

    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).RequireAuthorization();

app.Run();
