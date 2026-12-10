namespace JNotes.Contracts.Users;

/// <summary>An administration operation targeted an account that doesn't exist (any more).</summary>
public sealed class UserNotFoundException() : Exception("That user doesn't exist any more.");
