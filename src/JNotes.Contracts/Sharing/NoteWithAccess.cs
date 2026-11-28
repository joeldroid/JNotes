using JNotes.Contracts.Notes;

namespace JNotes.Contracts.Sharing;

/// <summary>A note together with the current user's access to it.</summary>
public sealed record NoteWithAccess(Note Note, NoteAccess Access);
