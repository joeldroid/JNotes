namespace JNotes.Contracts.Users;

/// <summary>
/// A user couldn't be deleted because their notes folder couldn't be archived; the account is left as it was. The message
/// is fixed on purpose: the underlying error contains paths, so it only goes to the server log (as its type).
/// </summary>
public sealed class UserDeleteFailedException() : Exception("Couldn't delete the user. See the server log.");
