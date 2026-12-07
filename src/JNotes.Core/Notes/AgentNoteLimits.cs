namespace JNotes.Core.Notes;

/// <summary>
/// What <see cref="IAgentNoteService"/> accepts, in characters (or counts). The caps keep an agent from filling a user's notes
/// with something enormous in one call; they are enforced in Core, whatever the caller.
/// </summary>
public static class AgentNoteLimits
{
    public const int MaxTitleLength = 300;

    /// <summary>Tags in one add/remove call (after splitting comma-separated entries).</summary>
    public const int MaxTagsPerCall = 50;

    /// <summary>Tags one note may carry after an add.</summary>
    public const int MaxTagsPerNote = 100;

    public const int MaxTagLength = 100;

    /// <summary>The text of one create, append or replace call. Equal to what <c>get_note</c> returns whole, so what an agent can read it can write back.</summary>
    public const int MaxBodyLength = 100_000;

    /// <summary>What a note's body may grow to through repeated appends.</summary>
    public const int MaxNoteBodyLength = 1_000_000;
}
