namespace JNotes.Contracts.Users;

/// <summary>
/// An administration request broke a rule. The message is a fixed sentence written for the user and never echoes the input.
/// </summary>
public sealed class AdminValidationException(string message) : Exception(message);
