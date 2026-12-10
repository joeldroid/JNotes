namespace JNotes.Contracts.Users;

/// <summary>Thrown by <c>IUserManagementService.DeleteUserAsync</c> when the requesting user tries to delete their own account.</summary>
public sealed class CannotDeleteSelfException : Exception
{
    public CannotDeleteSelfException()
        : base("You can't delete your own account.")
    {
    }
}
