namespace JNotes.Contracts.Agents;

/// <summary>A token request breaks a rule (see <see cref="ApiTokenRules"/>); the message is written for the user.</summary>
public sealed class ApiTokenValidationException(string message) : Exception(message);
