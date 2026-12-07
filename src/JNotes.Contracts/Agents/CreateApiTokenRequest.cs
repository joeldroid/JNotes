namespace JNotes.Contracts.Agents;

/// <summary>The body of <c>POST /api/account/tokens</c>.</summary>
public sealed record CreateApiTokenRequest(string Name, ApiTokenScope Scope, int? ExpiresInDays, string? CurrentPassword);
