using System.ComponentModel;
using System.Globalization;
using JNotes.Core.Notes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace JNotes.Web.Mcp;

/// <summary>
/// The MCP tools that change notes. Thin like <see cref="NoteTools"/>: each checks the token's scope first (a <c>Read</c> token
/// gets a clear error, never an empty success), takes a request from the token's write bucket, then calls
/// <see cref="IAgentNoteService"/>, which acts on the caller's <b>own</b> notes only and applies its own caps. They are narrow
/// and additive on purpose (add a tag, append text); the one overwrite, <c>replace_note_body</c>, needs the <c>updatedAt</c> the
/// agent read. There is no tool to trash, share or delete anything. Nothing here logs a title, tag or text.
/// </summary>
[McpServerToolType]
internal sealed class NoteWriteTools(
    IAgentNoteService notes,
    McpCaller caller,
    McpWriteRateLimiter writeLimiter,
    ILogger<NoteWriteTools> logger)
{
    [McpServerTool(Name = "create_note", Title = "Create a note", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Creates a new note in the user's own notes and returns its id and updatedAt. Reuse existing tags (call list_tags first). " +
        "Limits: title up to 300 characters, up to 50 tags of up to 100 characters, body up to 100000 characters. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> CreateNote(
        [Description("The note's title (required, one line).")] string title,
        [Description("Tags; a comma-separated entry adds several. Nested tags look like projects/home.")] string[]? tags = null,
        [Description("The markdown body. Omit for an empty note.")] string? body = null,
        CancellationToken cancellationToken = default) =>
        RunAsync("create_note", () => notes.CreateAsync(title, tags ?? [], body ?? "", cancellationToken));

    [McpServerTool(Name = "add_tags", Title = "Add tags to a note", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description(
        "Adds tags to one of the user's own notes. Tags the note already has (in any letter case) are skipped, so calling it again " +
        "changes nothing. Reuse existing tags (call list_tags first). Returns the note's resulting tags and updatedAt. " +
        "If the user has this note open in the editor, its next autosave can revert this change. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> AddTags(
        [Description("The note's id (a GUID).")] string id,
        [Description("The tags to add; a comma-separated entry adds several.")] string[] tags,
        CancellationToken cancellationToken = default) =>
        RunAsync("add_tags", () => notes.AddTagsAsync(ParseId(id), tags, cancellationToken));

    [McpServerTool(Name = "remove_tags", Title = "Remove tags from a note", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Removes tags from one of the user's own notes, matching the spelling exactly (case-sensitive). A tag the note doesn't have is " +
        "skipped, so calling it again changes nothing. Returns the note's resulting tags and updatedAt. " +
        "If the user has this note open in the editor, its next autosave can revert this change. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> RemoveTags(
        [Description("The note's id (a GUID).")] string id,
        [Description("The tags to remove, spelled exactly as get_note returned them.")] string[] tags,
        CancellationToken cancellationToken = default) =>
        RunAsync("remove_tags", () => notes.RemoveTagsAsync(ParseId(id), tags, cancellationToken));

    [McpServerTool(Name = "set_title", Title = "Rename a note", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description(
        "Sets the title of one of the user's own notes (one line, up to 300 characters). Returns the note's title, tags and updatedAt. " +
        "If the user has this note open in the editor, its next autosave can revert this change. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> SetTitle(
        [Description("The note's id (a GUID).")] string id,
        [Description("The new title.")] string title,
        CancellationToken cancellationToken = default) =>
        RunAsync("set_title", () => notes.SetTitleAsync(ParseId(id), title, cancellationToken));

    [McpServerTool(Name = "append_to_note", Title = "Append text to a note", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description(
        "Adds markdown text to the end of one of the user's own notes, as a new paragraph, leaving everything already there as it is " +
        "(up to 100000 characters per call). Calling it twice appends twice. Returns the note's updatedAt. " +
        "If the user has this note open in the editor, its next autosave can overwrite the appended text. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> AppendToNote(
        [Description("The note's id (a GUID).")] string id,
        [Description("The markdown text to add.")] string text,
        CancellationToken cancellationToken = default) =>
        RunAsync("append_to_note", () => notes.AppendAsync(ParseId(id), text, cancellationToken));

    [McpServerTool(Name = "replace_note_body", Title = "Replace a note's body", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description(
        "Replaces the WHOLE markdown body of one of the user's own notes (up to 100000 characters). Prefer append_to_note or add_tags " +
        "when they are enough. Call get_note first and pass its updatedAt exactly as returned: if the note changed since, the call " +
        "fails and nothing is written, so read it again. A note longer than get_note returns (truncated) is refused: use append_to_note. " +
        "If the user has this note open in the editor, its next autosave can overwrite the new body. " +
        "Needs a read/write token. " + McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> ReplaceNoteBody(
        [Description("The note's id (a GUID).")] string id,
        [Description("The complete new markdown body.")] string body,
        [Description("The updatedAt that get_note returned for this note, unchanged.")] string expectedUpdatedAt,
        CancellationToken cancellationToken = default) =>
        RunAsync("replace_note_body", () =>
        {
            if (!DateTimeOffset.TryParse(expectedUpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expected))
            {
                throw McpErrors.InvalidArgument("expectedUpdatedAt must be the updatedAt timestamp exactly as get_note returned it.");
            }

            return notes.ReplaceBodyAsync(ParseId(id), body, expected, cancellationToken);
        });

    private static Guid ParseId(string id) =>
        Guid.TryParse(id, out var noteId) ? noteId : throw McpErrors.NoteNotFound();

    /// <summary>The scope check, the write budget, then the write. Everything an agent can get wrong comes back as a tool error.</summary>
    private async Task<CallToolResult> RunAsync(string tool, Func<Task<AgentWriteResult>> write)
    {
        logger.LogDebug("MCP tool {Tool} called by token {TokenId} (user {UserId}).", tool, caller.TokenId, caller.UserId);
        return await McpErrors.RunAsync(tool, caller, logger, async () =>
        {
            // First, before anything else is looked at: a read-only token is told so rather than seeing an empty success.
            if (caller.Scope != ApiTokenScope.ReadWrite)
            {
                throw new McpToolException(McpErrors.ReadOnlyTokenMessage);
            }

            if (!writeLimiter.TryAcquire(caller.TokenId, out var retryAfter))
            {
                var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                throw new McpToolException($"Too many write requests for this token. Nothing was written; retry after {seconds} seconds.");
            }

            var result = await write();
            return new McpWriteResult(result.Note.Id, result.Note.Title, result.Note.Tags, result.Note.UpdatedAt, result.Changed);
        });
    }
}
