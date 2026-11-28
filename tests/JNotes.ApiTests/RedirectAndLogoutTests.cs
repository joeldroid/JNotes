using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Web.Auth;

namespace JNotes.ApiTests;

public class LocalUrlTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/settings")]
    [InlineData("/notes/3f2c?q=a")]
    [InlineData("/?q=http://example.com")]
    public void A_path_on_this_site_is_kept(string url) => Assert.Equal(url, LocalUrl.OrHome(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("notes/abc")]
    [InlineData("https://evil.example/")]
    [InlineData("http://evil.example/")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("/notes\\..\\x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/ok\r\nSet-Cookie: x=1")]
    [InlineData("/ok\tx")]
    public void Anything_else_falls_back_to_the_home_page(string? url) => Assert.Equal("/", LocalUrl.OrHome(url));
}

[Collection(ApiCollection.Name)]
public class LoginRedirectTests(ApiAppFixture app)
{
    [Fact]
    public async Task Sign_in_follows_a_local_returnUrl()
    {
        var user = await app.CreateThrowawayUserAsync();
        using var http = app.CreateClient();

        var location = await ApiTestClient.LoginAsync(http, user.Username, user.Password, "/notes/abc?q=1");

        Assert.Equal("/notes/abc?q=1", PathAndQuery(location));
    }

    [Theory]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("notes/abc")]
    public async Task Sign_in_ignores_a_returnUrl_that_leaves_the_site(string returnUrl)
    {
        var user = await app.CreateThrowawayUserAsync();
        using var http = app.CreateClient();

        var location = await ApiTestClient.LoginAsync(http, user.Username, user.Password, returnUrl);

        Assert.Equal("/", PathAndQuery(location));
        Assert.True(location.StartsWith('/') || location.StartsWith("http://localhost/", StringComparison.Ordinal),
            $"Redirected somewhere unexpected: {location}");
    }

    private static string PathAndQuery(string location) =>
        new Uri(new Uri("http://localhost/"), location).PathAndQuery;
}

[Collection(ApiCollection.Name)]
public class OidcChallengeTests(ApiAppFixture app)
{
    [Fact]
    public async Task Login_oidc_without_oidc_configured_redirects_to_login()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/login/oidc?reauth=true&returnUrl=%2Faccount");

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found);
        Assert.Equal("/login", response.Headers.Location!.ToString());
    }
}

[Collection(ApiCollection.Name)]
public class LogoutTests(ApiAppFixture app)
{
    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task A_post_another_site_started_does_not_sign_out(string fetchSite)
    {
        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());

        var response = await PostLogoutAsync(client, fetchSite);

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found);
        Assert.Equal("/", new Uri(new Uri("http://localhost/"), response.Headers.Location!).PathAndQuery);
        Assert.True(await IsSignedInAsync(client), "A cross-site post must not end the session.");
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task A_same_origin_or_header_less_post_signs_out(string? fetchSite)
    {
        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());

        var response = await PostLogoutAsync(client, fetchSite);

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found);
        Assert.Equal("/login", new Uri(new Uri("http://localhost/"), response.Headers.Location!).PathAndQuery);
        Assert.False(await IsSignedInAsync(client));
    }

    private static async Task<HttpResponseMessage> PostLogoutAsync(ApiTestClient client, string? fetchSite)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/logout");
        if (fetchSite is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", fetchSite);
        }

        return await client.Http.SendAsync(request);
    }

    private static async Task<bool> IsSignedInAsync(ApiTestClient client) =>
        (await ApiTestClient.ReadAsync<SessionInfo>(await client.GetAsync("/api/session"))).IsAuthenticated;
}
