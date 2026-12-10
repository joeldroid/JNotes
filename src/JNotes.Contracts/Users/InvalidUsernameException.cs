namespace JNotes.Contracts.Users;

/// <summary>Thrown by <c>IUserRepository.CreateUserAsync</c> when the username isn't all lowercase.</summary>
public sealed class InvalidUsernameException : Exception
{
    public string Username { get; }

    public InvalidUsernameException(string username)
        : base($"Username '{username}' must be lowercase.")
    {
        Username = username;
    }
}
