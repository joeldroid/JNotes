using System.Net;
using System.Text;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class ApiAuthTests(ApiAppFixture app)
{
    [Fact]
    public async Task Anonymous_request_gets_401_with_no_redirect_and_no_html()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("https://localhost/login", true)]
    [InlineData("http://localhost/login", false)] // a plain-http install on a home network must keep working
    public async Task The_antiforgery_cookie_is_secure_exactly_when_the_request_is_https(string url, bool secure)
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync(url);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(".AspNetCore.Antiforgery.", StringComparison.Ordinal));
        Assert.Equal(secure, cookie.Split(';').Any(part => part.Trim().Equals("secure", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Anonymous_session_reports_not_authenticated_and_hands_out_no_token()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/api/session");
        var session = await ApiTestClient.ReadAsync<SessionInfo>(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(session.IsAuthenticated);
        Assert.Null(session.AntiforgeryToken);
        Assert.Equal("UTC", session.TimeZoneId);
        Assert.False(session.PdfExportEnabled);
        Assert.True(session.McpEnabled); // the fixture starts the host with MCP_ENABLED=true
    }

    [Fact]
    public async Task Signed_in_session_carries_identity_and_a_token()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var session = await ApiTestClient.ReadAsync<SessionInfo>(await client.GetAsync("/api/session"));

        Assert.True(session.IsAuthenticated);
        Assert.Equal(app.Alice.Id, session.UserId);
        Assert.Equal("alice", session.Username);
        Assert.Equal("Member", session.Role);
        Assert.False(string.IsNullOrEmpty(session.AntiforgeryToken));
    }

    [Fact]
    public async Task Post_without_the_antiforgery_header_is_400_antiforgery()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("x", [], ""), csrf: false);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }

    [Fact]
    public async Task Post_with_another_users_token_is_400()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);

        var response = await alice.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("x", [], ""), token: bob.CsrfToken);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }

    [Fact]
    public async Task Gets_do_not_need_the_antiforgery_header()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await client.SendAsync(HttpMethod.Get, "/api/notes", csrf: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_deleted_users_next_call_is_401()
    {
        var doomed = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, doomed);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/notes")).StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(doomed.Id, app.Admin.Id);
        }

        var response = await client.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task A_role_change_invalidates_the_old_cookie()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/notes")).StatusCode);

        var dbFactory = app.Services.GetRequiredService<IDbContextFactory<JNotesDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var account = await db.Users.SingleAsync(u => u.Id == user.Id);
            account.Role = UserRole.Admin;
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- endpoint enumeration: every /api route, found from the route table so a new one can't skip these checks ----

    private sealed record ApiRoute(string Method, string Template, string Path, RouteEndpoint Endpoint)
    {
        public string Display => $"{Method} {Template}";

        public bool IsSession => Method == "GET" && Template == "/api/session";
    }

    private static List<ApiRoute> ApiRoutes(IServiceProvider services)
    {
        var routes = new List<ApiRoute>();
        foreach (var endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
        {
            var template = new StringBuilder();
            var path = new StringBuilder();
            foreach (var segment in endpoint.RoutePattern.PathSegments)
            {
                template.Append('/');
                path.Append('/');
                foreach (var part in segment.Parts)
                {
                    switch (part)
                    {
                        case RoutePatternLiteralPart literal:
                            template.Append(literal.Content);
                            path.Append(literal.Content);
                            break;
                        case RoutePatternParameterPart parameter:
                            template.Append('{').Append(parameter.Name).Append('}');
                            path.Append(Guid.NewGuid());
                            break;
                    }
                }
            }

            if (!template.ToString().StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"];
            routes.AddRange(methods.Select(m => new ApiRoute(m.ToUpperInvariant(), template.ToString(), path.ToString(), endpoint)));
        }

        return routes;
    }

    private static StringContent EmptyJson() => new("{}", Encoding.UTF8, "application/json");

    [Fact]
    public void Api_endpoint_enumeration_finds_the_expected_routes()
    {
        var found = ApiRoutes(app.Services).Select(r => r.Display).ToHashSet();

        string[] expected =
        [
            "PUT /api/notes/{id}",
            "DELETE /api/notes/{id}",
            "DELETE /api/trash/{id}",
            "PUT /api/account/profile",
            "PUT /api/account/theme",
            "GET /api/account/tokens",
            "POST /api/account/tokens",
            "DELETE /api/account/tokens/{id}",
            "PUT /api/notes/{id}/shares/{userId}",
            "POST /api/images",
            "GET /api/session",
            "GET /api/admin/overview",
            "PUT /api/admin/security/password-auth",
            "POST /api/admin/index/rescan",
            "PUT /api/admin/images/cleanup-interval",
            "POST /api/admin/images/cleanup",
            "GET /api/admin/users",
            "POST /api/admin/users",
            "PUT /api/admin/users/{id}/profile",
            "POST /api/admin/users/{id}/password",
            "DELETE /api/admin/users/{id}",
        ];
        foreach (var route in expected)
        {
            Assert.Contains(route, found);
        }
    }

    [Fact]
    public void Every_api_endpoint_requires_authorization_except_GET_session()
    {
        var routes = ApiRoutes(app.Services);

        foreach (var route in routes)
        {
            Assert.True(
                route.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(),
                $"{route.Display} has no authorization metadata.");
        }

        var anonymous = routes.Where(r => r.Endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null).Select(r => r.Display);
        Assert.Equal(["GET /api/session"], anonymous);
    }

    [Fact]
    public async Task Every_api_endpoint_answers_401_to_an_anonymous_caller_except_GET_session()
    {
        using var http = app.CreateClient();

        foreach (var route in ApiRoutes(app.Services).Where(r => !r.IsSession))
        {
            var request = new HttpRequestMessage(new HttpMethod(route.Method), route.Path);
            if (route.Method != "GET")
            {
                request.Content = EmptyJson();
            }

            var response = await http.SendAsync(request);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{route.Display} answered {(int)response.StatusCode}, not 401.");
            Assert.Null(response.Headers.Location);
        }
    }

    [Fact]
    public async Task Every_non_GET_api_endpoint_requires_the_antiforgery_header()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var admin = await ApiTestClient.SignInAsync(app, app.Admin);

        foreach (var route in ApiRoutes(app.Services).Where(r => r.Method is not ("GET" or "HEAD" or "OPTIONS")))
        {
            // A Member is refused an admin route before the antiforgery filter runs, so those need an Admin.
            var client = IsAdminRoute(route) ? admin : alice;
            var response = await client.SendAsync(new HttpMethod(route.Method), route.Path, EmptyJson(), csrf: false);

            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{route.Display} answered {(int)response.StatusCode}: {body}");
            Assert.True(await ApiTestClient.CodeAsync(response) == ApiErrorCodes.Antiforgery, $"{route.Display} did not answer 'antiforgery': {body}");
        }
    }

    private static bool IsAdminRoute(ApiRoute route) => route.Template.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresAdminOnly(ApiRoute route) =>
        route.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(data => data.Policy == "AdminOnly");

    [Fact]
    public void Admin_operations_live_only_under_api_admin_behind_the_admin_policy()
    {
        string[] adminWords = ["admin", "users", "settings", "reconcile", "rescan", "cleanup"];
        var routes = ApiRoutes(app.Services);

        foreach (var route in routes)
        {
            // Literal segments only, so a parameter such as {userId} doesn't trip it.
            var looksAdministrative = route.Endpoint.RoutePattern.PathSegments
                .SelectMany(segment => segment.Parts.OfType<RoutePatternLiteralPart>())
                .Any(part => adminWords.Any(word => part.Content.Contains(word, StringComparison.OrdinalIgnoreCase)));
            if (looksAdministrative || IsAdminRoute(route))
            {
                Assert.True(IsAdminRoute(route), $"{route.Display} is administrative but not under /api/admin.");
                Assert.True(RequiresAdminOnly(route), $"{route.Display} doesn't require the AdminOnly policy.");
            }
        }

        Assert.Contains(routes, IsAdminRoute);
    }

    [Fact]
    public async Task Every_admin_endpoint_answers_403_to_a_member()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var routes = ApiRoutes(app.Services).Where(IsAdminRoute).ToList();
        Assert.NotEmpty(routes);

        foreach (var route in routes)
        {
            var response = await alice.SendAsync(new HttpMethod(route.Method), route.Path, route.Method == "GET" ? null : EmptyJson());

            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{route.Display} answered {(int)response.StatusCode}: {body}");
            Assert.Null(response.Headers.Location);
            Assert.DoesNotContain(app.NotesPath, body, StringComparison.Ordinal);
            Assert.DoesNotContain("username", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void No_blazor_server_endpoint_is_mapped()
    {
        var patterns = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => (endpoint.RoutePattern.RawText ?? "").TrimStart('/'))
            .ToList();

        Assert.NotEmpty(patterns);
        Assert.DoesNotContain(patterns, pattern => pattern.StartsWith("_blazor", StringComparison.OrdinalIgnoreCase));
    }
}
