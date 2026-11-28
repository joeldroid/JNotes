namespace JNotes.Contracts.Users;

/// <summary>An account with no password tried to set one without having signed in recently.</summary>
public sealed class ReauthenticationRequiredException : Exception
{
    public ReauthenticationRequiredException()
        : base("Sign in again to set a password.")
    {
    }
}
