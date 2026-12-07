namespace JNotes.Core.Users;

/// <summary>JNotes's own claim types on the auth cookie (the standard ones live in <see cref="System.Security.Claims.ClaimTypes"/>).</summary>
public static class JNotesClaimTypes
{
    /// <summary>The account's <see cref="Data.UserAccount.SecurityStamp"/> when the cookie was issued.</summary>
    public const string SecurityStamp = "jnotes:security_stamp";

    /// <summary>
    /// When the user last actively signed in, as Unix seconds. Deliberately not the bare name <c>auth_time</c>,
    /// which the OIDC handler and IdP claims use for their own raw value.
    /// </summary>
    public const string AuthenticatedAt = "jnotes:auth_time";

    /// <summary>The id of the access token a bearer principal authenticated with (absent on a cookie principal).</summary>
    public const string TokenId = "jnotes:token_id";

    /// <summary>The <see cref="Contracts.Agents.ApiTokenScope"/> name of that token.</summary>
    public const string TokenScope = "jnotes:token_scope";
}
