using System.Security.Claims;
using JNotes.Core.Users;

namespace JNotes.Web.Mcp;

/// <summary>
/// Who is calling the MCP endpoint: the token the request authenticated with, the scope it carries and the account behind it,
/// read from the bearer principal's claims (<see cref="JNotesClaimTypes.TokenId"/>/<see cref="JNotesClaimTypes.TokenScope"/>,
/// <see cref="ClaimTypes.NameIdentifier"/>). Scoped, and resolved from <c>HttpContext.User</c>, which the endpoint's
/// <c>JNotesBearer</c> authorization policy sets to the bearer principal, so the tools and <see cref="ICurrentUserContext"/>
/// always agree on the user. Display-free: nothing here is ever logged except the two ids.
/// </summary>
internal sealed class McpCaller(IHttpContextAccessor accessor)
{
    private ClaimsPrincipal Principal => accessor.HttpContext?.User
        ?? throw new InvalidOperationException("No HttpContext available to resolve the MCP caller.");

    public Guid UserId => ParseGuid(ClaimTypes.NameIdentifier);

    public Guid TokenId => ParseGuid(JNotesClaimTypes.TokenId);

    public ApiTokenScope Scope =>
        Enum.TryParse<ApiTokenScope>(Principal.FindFirst(JNotesClaimTypes.TokenScope)?.Value, out var scope) && Enum.IsDefined(scope)
            ? scope
            : throw new InvalidOperationException("The request is not authenticated with an access token.");

    private Guid ParseGuid(string claimType) =>
        Guid.TryParse(Principal.FindFirst(claimType)?.Value, out var id)
            ? id
            : throw new InvalidOperationException("The request is not authenticated with an access token.");
}
