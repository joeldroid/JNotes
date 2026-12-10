namespace JNotes.Contracts.Users;

/// <summary>
/// An admin's rescan of their notes folder failed on the filesystem. The message is fixed on purpose: the underlying error
/// may contain paths, so it only goes to the server log (as its type).
/// </summary>
public sealed class NotesRescanFailedException() : Exception("Couldn't rescan the notes folder. See the server log.");
