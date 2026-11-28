namespace JNotes.Contracts.Users;

/// <summary>The current password supplied when changing a password doesn't match.</summary>
public sealed class IncorrectPasswordException : Exception
{
    public IncorrectPasswordException()
        : base("Current password is incorrect.")
    {
    }
}
