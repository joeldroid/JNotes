namespace JNotes.Contracts.Users;

/// <summary>The signed-in user's own account, as the My Account page and the account widget show it.</summary>
public sealed record MyAccount(
    Guid Id,
    string Username,
    string? FirstName,
    string? LastName,
    string? Email,
    bool IsAdmin,
    bool HasPassword,
    string DisplayName,
    string Initials,
    bool MustReauthenticateToSetPassword,
    ThemePreference Theme);
