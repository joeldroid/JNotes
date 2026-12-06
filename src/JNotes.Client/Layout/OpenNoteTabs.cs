namespace JNotes.Client.Layout;

/// <summary>
/// Lets a page tell <c>MainLayout</c>'s note tabs about the note it shows. Handed down as a cascading value, like
/// <see cref="NoteTreeRefresher"/>: a value, not a DI service, so the layout's dual-mode dependencies don't change.
/// </summary>
public sealed class OpenNoteTabs
{
    /// <summary>Set by the layout.</summary>
    public Action<Guid, string>? TitleReported { get; set; }

    /// <summary>Set by the layout.</summary>
    public Action<Guid>? MissingReported { get; set; }

    /// <summary>Set by the layout.</summary>
    public Action<Guid>? CloseRequested { get; set; }

    public void ReportTitle(Guid noteId, string title) => TitleReported?.Invoke(noteId, title);

    /// <summary>The note couldn't be found, or access to it was lost.</summary>
    public void ReportMissing(Guid noteId) => MissingReported?.Invoke(noteId);

    /// <summary>Closes the note's tab without navigating: the page does that itself.</summary>
    public void Close(Guid noteId) => CloseRequested?.Invoke(noteId);
}
