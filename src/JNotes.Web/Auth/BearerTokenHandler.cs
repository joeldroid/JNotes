using System.Security.Claims;
using System.Text.Encodings.Web;
using JNotes.Core.Agents;
using JNotes.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace JNotes.Web.Auth;

/// <summary>
/// Authenticates <c>Authorization: Bearer jnt_…</c> against the access tokens (<see cref="IApiTokenAuthenticator"/>), which
/// re-reads the token row and its account on every request, so revoking a token, deleting a user or changing a role takes effect
/// at once. Registered (only when <c>MCP_ENABLED</c>) under <see cref="SchemeName"/> and <b>never</b> as a default scheme:
/// the cookie stays the default, so a token never authenticates <c>/api</c> or a page, and a cookie never authenticates the
/// endpoint that asks for this scheme. The secret is never logged.
/// </summary>
internal sealed class BearerTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiTokenAuthenticator authenticator) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "JNotesBearer";

    private const string BearerPrefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult(); // no credentials, or some other scheme's
        }

        var secret = header[BearerPrefix.Length..].Trim();
        var authentication = await authenticator.AuthenticateAsync(secret, Context.RequestAborted);
        if (authentication is null)
        {
            // The same answer for unknown, malformed, revoked and expired: nothing here says which.
            return AuthenticateResult.Fail("Invalid or expired access token.");
        }

        // A token is not a sign-in: stamp the principal with the epoch, so RecentAuthentication.IsFresh is never true for it.
        var principal = ClaimsPrincipalFactory.Create(authentication.User, "ApiToken", DateTimeOffset.UnixEpoch);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(new Claim(JNotesClaimTypes.TokenId, authentication.TokenId.ToString()));
        identity.AddClaim(new Claim(JNotesClaimTypes.TokenScope, authentication.Scope.ToString()));

        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
