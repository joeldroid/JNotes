namespace JNotes.Contracts.Users;

/// <summary>An account with no password tried a sensitive step (setting a password, creating an access token) without having signed in recently.</summary>
public sealed class ReauthenticationRequiredException : Exception
{
    public ReauthenticationRequiredException()
        : base("Sign in again to set a password.")
    {
    }

    public ReauthenticationRequiredException(string message)
        : base(message)
    {
    }
}
