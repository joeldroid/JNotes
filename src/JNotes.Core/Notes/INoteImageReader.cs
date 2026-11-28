using JNotes.Core.Storage;

namespace JNotes.Core.Notes;

/// <summary>
/// Opens a stored image through a note, on the server only (the browser fetches images over plain GETs). Split out of
/// <see cref="INoteService"/> because its <see cref="ImageContent"/> stream can't cross the HTTP API. <c>NoteService</c>
/// implements both.
/// </summary>
public interface INoteImageReader
{
    /// <summary>
    /// Opens an image referenced by <paramref name="noteId"/> from the note owner's folder. <c>null</c> for an invalid
    /// name, a missing file, or — for a Read recipient — an image the note's text doesn't mention.
    /// </summary>
    /// <exception cref="NoteNotFoundException">No access to the note.</exception>
    Task<ImageContent?> OpenImageAsync(Guid noteId, string fileName, CancellationToken cancellationToken = default);
}
