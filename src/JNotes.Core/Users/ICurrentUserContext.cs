namespace JNotes.Core.Users;

/// <summary>
/// Who the current request is acting as. Scoped — resolved once per request.
/// <c>NoteService</c> (and other implicit-current-user Core services) depend on this; Core has no
/// implementation of its own (that lives in <c>JNotes.Web</c> — see
/// <c>AuthenticatedCurrentUserContext</c> — since it inherently needs ASP.NET Core's HTTP context, a
/// hosting-layer concern Core doesn't otherwise depend on).
/// </summary>
/// <remarks>
/// Every scope that resolves this today is a request scope, where <c>HttpContext</c> always exists. A Blazor Server
/// circuit would bring back a constraint: it only guarantees a live <c>HttpContext</c> while its DI scope is being built,
/// so an implementation that reads it in its constructor would have to be resolved from a page's first lifecycle method.
/// </remarks>
public interface ICurrentUserContext
{
    Guid UserId { get; }

    /// <summary>When the user last actively signed in; for an OIDC sign-in, the IdP's <c>auth_time</c>. Null if unknown.</summary>
    DateTimeOffset? AuthenticatedAt { get; }
}
