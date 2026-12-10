namespace JNotes.Contracts.Users;

/// <summary>Thrown by <c>IUserRepository.CreateUserAsync</c> when the username is already taken (case-insensitively).</summary>
public sealed class DuplicateUsernameException : Exception
{
    public string Username { get; }

    public DuplicateUsernameException(string username, Exception? innerException = null)
        : base($"Username '{username}' is already taken.", innerException)
    {
        Username = username;
    }
}
