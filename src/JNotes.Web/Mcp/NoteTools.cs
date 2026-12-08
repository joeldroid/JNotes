using System.ComponentModel;
using JNotes.Contracts.Sharing;
using JNotes.Core.Notes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace JNotes.Web.Mcp;

/// <summary>
/// The read-only MCP tools. Thin on purpose: they call the same <see cref="INoteService"/> the app uses, whose
/// <c>ICurrentUserContext</c> is the bearer principal's user, so every access check is Core's and an agent can never see
/// more than its token's owner. Tools answer with a <see cref="CallToolResult"/> and report expected failures as deliberate
/// <c>isError</c> results (<see cref="McpErrors"/>), because the SDK logs anything a tool throws at Error. Nothing here logs a title, tag, body or search text, only the tool name and the token and user ids.
/// </summary>
[McpServerToolType]
internal sealed class NoteTools(INoteService notes, McpCaller caller, ILogger<NoteTools> logger)
{
    /// <summary>Largest page <c>search_notes</c> and <c>list_untagged_notes</c> return.</summary>
    public const int MaxPageSize = 50;

    public const int DefaultPageSize = 20;

    /// <summary>The longest body <c>get_note</c> returns, in characters. A larger body is cut and flagged.</summary>
    public const int MaxBodyCharacters = AgentNoteLimits.MaxBodyLength;

    [McpServerTool(Name = "search_notes", Title = "Search notes", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Searches the user's notes by free text (title, body and tags, partial words match) and/or an exact tag, newest first. " +
        "Returns a page of notes without their bodies; use get_note to read one. " +
        McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> SearchNotes(
        [Description("Text to look for in the title, body or tags. Omit to list every note.")] string? query = null,
        [Description("Only notes carrying exactly this tag (case-sensitive).")] string? tag = null,
        [Description("Also include notes other users shared with the user. Default false: only the user's own notes.")] bool includeShared = false,
        [Description("Page size, 1 to 50 (larger values are reduced to 50).")] int limit = DefaultPageSize,
        [Description("How many notes to skip, for the next page: pass nextOffset from the previous result.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        RunAsync("search_notes", async () =>
        {
            var (pageSize, skip) = ValidatePaging(limit, offset);
            var found = await notes.ListAsync(
                new NoteSearchQuery(
                    string.IsNullOrWhiteSpace(query) ? null : query,
                    string.IsNullOrWhiteSpace(tag) ? null : tag,
                    includeShared ? NoteListScope.All : NoteListScope.Own,
                    Limit: pageSize + 1,
                    Offset: skip),
                cancellationToken);

            return ToPage(found.Take(pageSize), found.Count > pageSize, skip + pageSize);
        });

    [McpServerTool(Name = "list_untagged_notes", Title = "List notes without a tag", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Lists the user's own notes that have no usable tag (the same rule as the app's Untagged folder), newest first, " +
        "without their bodies. Use it to find notes that still need tags. " +
        McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> ListUntaggedNotes(
        [Description("Page size, 1 to 50 (larger values are reduced to 50).")] int limit = DefaultPageSize,
        [Description("How many notes to skip, for the next page: pass nextOffset from the previous result.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        RunAsync("list_untagged_notes", async () =>
        {
            var (pageSize, skip) = ValidatePaging(limit, offset);

            // The sidebar's own rule (TagTree.UntaggedNotes, e.g. a whitespace-only tag is not a tag) applies to the whole own
            // list, so it can't be a SQL filter: one unbounded index-only query without bodies, then paged here.
            var own = await notes.ListAsync(new NoteSearchQuery(Scope: NoteListScope.Own), cancellationToken);
            var untagged = TagTree.UntaggedNotes(own);

            var page = untagged.Skip(skip).Take(pageSize + 1).ToList();
            return ToPage(page.Take(pageSize), page.Count > pageSize, skip + pageSize);
        });

    [McpServerTool(Name = "get_note", Title = "Read a note", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Reads one note: title, tags, markdown body and dates, plus the caller's access (owner, edit or read). " +
        "Works for the user's own notes and for notes shared with them. A long body is cut at " +
        "100000 characters (truncated and totalLength say so). " +
        McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> GetNote(
        [Description("The note's id (a GUID, as returned by search_notes).")] string id,
        CancellationToken cancellationToken = default) =>
        RunAsync("get_note", async () =>
        {
            if (!Guid.TryParse(id, out var noteId))
            {
                throw McpErrors.NoteNotFound();
            }

            var result = await notes.GetWithAccessAsync(noteId, cancellationToken);
            var note = result.Note;
            var access = result.Access;

            var body = note.Body ?? "";
            var truncated = body.Length > MaxBodyCharacters;
            if (truncated)
            {
                body = body[..CutPoint(body, MaxBodyCharacters)];
            }

            return new McpNoteDetail(
                note.Id,
                note.Title,
                note.Tags,
                body,
                note.CreatedAt,
                note.UpdatedAt,
                access.Level.ToString().ToLowerInvariant(),
                access.IsOwner,
                access.IsOwner ? null : access.OwnerDisplayName,
                truncated,
                note.Body?.Length ?? 0);
        });

    [McpServerTool(Name = "list_tags", Title = "List the user's tags", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Lists every distinct tag on the user's own notes. Call it before choosing or suggesting tags, so existing spellings " +
        "(including nested ones like projects/home) are reused. " +
        McpServerInstructions.UntrustedDataWarning)]
    public Task<CallToolResult> ListTags(CancellationToken cancellationToken = default) =>
        RunAsync("list_tags", async () => new McpTags(
            // The sidebar's tag tree and "untagged" rule ignore a tag with no usable segment (blank, or only "/"), so don't offer it.
            [.. (await notes.GetDistinctTagsAsync(cancellationToken)).Where(tag => TagTree.PathSegments(tag).Count > 0)]));

    /// <summary>The page size clamped to 1..<see cref="MaxPageSize"/> and the offset, which must not be negative.</summary>
    private static (int PageSize, int Offset) ValidatePaging(int limit, int offset)
    {
        if (offset < 0)
        {
            throw McpErrors.InvalidArgument("offset must not be negative.");
        }

        return (Math.Clamp(limit, 1, MaxPageSize), offset);
    }

    private static McpNotePage ToPage(IEnumerable<NoteSummary> page, bool hasMore, int nextOffset) =>
        new([.. page.Select(ToItem)], hasMore, hasMore ? nextOffset : null);

    private static McpNoteItem ToItem(NoteSummary note) => new(
        note.Id,
        note.Title,
        note.Tags,
        note.CreatedAt,
        note.UpdatedAt,
        Owned: note.SharedWithMe is null,
        SharedBy: note.SharedWithMe?.OwnerDisplayName);

    /// <summary>The length to cut <paramref name="text"/> at so a surrogate pair is never split.</summary>
    internal static int CutPoint(string text, int max) =>
        max > 0 && max < text.Length && char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;

    private async Task<CallToolResult> RunAsync<T>(string tool, Func<Task<T>> body)
    {
        logger.LogDebug("MCP tool {Tool} called by token {TokenId} (user {UserId}).", tool, caller.TokenId, caller.UserId);
        return await McpErrors.RunAsync(tool, caller, logger, body);
    }
}
