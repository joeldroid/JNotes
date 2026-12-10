using System.Net;
using JNotes.ApiTests.Infrastructure;

namespace JNotes.ApiTests;

/// <summary>What the server answers for the Administration page itself: gated by role, and hosted as WebAssembly like every other page.</summary>
[Collection(ApiCollection.Name)]
public class PageHostTests(ApiAppFixture app)
{
    [Fact]
    public async Task Anonymous_Administration_redirects_to_sign_in()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/settings");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", new Uri(new Uri("http://localhost/"), response.Headers.Location!).AbsolutePath);
    }

    [Fact]
    public async Task A_member_is_redirected_to_access_denied()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await alice.GetAsync("/settings");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/access-denied", new Uri(new Uri("http://localhost/"), response.Headers.Location!).AbsolutePath);
    }

    [Fact]
    public async Task An_admin_gets_a_WebAssembly_host_page()
    {
        var admin = await ApiTestClient.SignInAsync(app, app.Admin);

        var response = await admin.GetAsync("/settings");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("\"type\":\"webassembly\"", html);
        Assert.DoesNotContain("\"type\":\"server\"", html);
    }

    [Fact]
    public async Task There_is_no_circuit_to_negotiate()
    {
        var admin = await ApiTestClient.SignInAsync(app, app.Admin);

        // A POST to a URL nothing serves is re-executed as /not-found, whose endpoint refuses it for want of an antiforgery
        // token (400); GET-only routes read as 405. Either way no hub answers. ApiAuthTests checks the route table itself.
        var response = await admin.SendAsync(HttpMethod.Post, "/_blazor/negotiate?negotiateVersion=1", new FormUrlEncodedContent([]));

        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed, HttpStatusCode.BadRequest });
        Assert.DoesNotContain("connectionToken", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
