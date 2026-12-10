namespace JNotes.Contracts.Users;

/// <summary>
/// A manual image cleanup failed. The message is fixed on purpose: the underlying error may contain paths, so it only goes
/// to the server log (as its type).
/// </summary>
public sealed class ImageCleanupFailedException() : Exception("Couldn't clean up images. See the server log.");
