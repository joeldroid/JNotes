namespace JNotes.Contracts.Users;

/// <summary>An administration operation was asked for by someone whose account isn't (or is no longer) an Admin.</summary>
public sealed class AdminRequiredException : Exception
{
    public AdminRequiredException()
        : base("Only an admin can do that.")
    {
    }

    public AdminRequiredException(string message)
        : base(message)
    {
    }
}
