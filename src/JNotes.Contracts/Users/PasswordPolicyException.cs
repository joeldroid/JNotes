namespace JNotes.Contracts.Users;

/// <summary>The new password breaks a password rule (see <see cref="PasswordRules"/>).</summary>
public sealed class PasswordPolicyException(string message) : Exception(message);
