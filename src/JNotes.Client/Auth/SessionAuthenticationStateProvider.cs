using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace JNotes.Client.Auth;

/// <summary>
/// The browser's authentication state, built from <see cref="ClientSession"/> with the same
/// <c>NameIdentifier</c>/<c>Name</c>/<c>Role</c> claims the server's cookie principal carries. Display only — the server
/// authorizes every API call itself.
/// </summary>
public sealed class SessionAuthenticationStateProvider(ClientSession session) : AuthenticationStateProvider
{
    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var current = session.Current;
        if (!current.IsAuthenticated)
        {
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
        }

        var identity = new ClaimsIdentity("jnotes-session");
        if (current.UserId is { } id)
        {
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }

        if (current.Username is { } name)
        {
            identity.AddClaim(new Claim(ClaimTypes.Name, name));
        }

        if (current.Role is { } role)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, role));
        }

        return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
    }
}
