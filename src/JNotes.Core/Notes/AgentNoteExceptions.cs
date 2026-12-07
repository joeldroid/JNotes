namespace JNotes.Core.Notes;

/// <summary>
/// The note's <c>UpdatedAt</c> is not the one the caller read, so a whole-body replacement would overwrite a change it
/// never saw. The message is user-facing and fixed.
/// </summary>
public sealed class AgentNoteConflictException() : Exception("The note changed since you read it; read it again.");

/// <summary>
/// The note's file is not in the format JNotes itself writes (hand-added front matter keys, CRLF, blank lines before the
/// body), so an automated write would silently drop those details. The message is user-facing and fixed.
/// </summary>
public sealed class NonCanonicalNoteException() : Exception("This note has non-standard formatting; edit it in the app.");

/// <summary>An input broke one of <see cref="AgentNoteLimits"/> or a basic rule. The message is user-facing and never carries the input.</summary>
public sealed class AgentNoteValidationException(string message) : Exception(message);
