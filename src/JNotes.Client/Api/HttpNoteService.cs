namespace JNotes.Client.Api;

/// <inheritdoc cref="INoteService"/>
public sealed class HttpNoteService(JNotesApiClient api) : INoteService
{
    public async Task<IReadOnlyList<NoteSummary>> ListAsync(NoteSearchQuery query, CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.NoteList(query), JNotesJsonContext.Default.IReadOnlyListNoteSummary, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<string>> GetDistinctTagsAsync(CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.NoteTags, JNotesJsonContext.Default.StringArray, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<string>> SuggestTagsAsync(
        string? term, IReadOnlyCollection<string> exclude, int limit = 10, CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.TagSuggestions(term, exclude, limit), JNotesJsonContext.Default.StringArray, cancellationToken: cancellationToken);

    public async Task<Note> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await GetWithAccessAsync(id, cancellationToken)).Note;

    public Task<NoteWithAccess> GetWithAccessAsync(Guid id, CancellationToken cancellationToken = default) =>
        api.GetAsync(ApiRoutes.Note(id), JNotesJsonContext.Default.NoteWithAccess, id, cancellationToken);

    public Task<Note> CreateAsync(string title, IEnumerable<string> tags, string body, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Post,
            ApiRoutes.Notes,
            new CreateNoteRequest(title, tags.ToList(), body),
            JNotesJsonContext.Default.CreateNoteRequest,
            JNotesJsonContext.Default.Note,
            cancellationToken: cancellationToken);

    public Task<Note> UpdateAsync(Note note, CancellationToken cancellationToken = default) =>
        AutosaveAsync(note, NoteSaveScope.Metadata, cancellationToken);

    public Task<Note> AutosaveAsync(Note note, NoteSaveScope scope, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.Note(note.Id),
            new AutosaveNoteRequest(note, scope),
            JNotesJsonContext.Default.AutosaveNoteRequest,
            JNotesJsonContext.Default.Note,
            note.Id,
            cancellationToken: cancellationToken);

    public Task TrashAsync(Guid id, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, ApiRoutes.Note(id), id, cancellationToken);

    public async Task<IReadOnlyList<TrashedNoteSummary>> ListTrashAsync(CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.Trash, JNotesJsonContext.Default.IReadOnlyListTrashedNoteSummary, cancellationToken: cancellationToken);

    public Task<Note> RestoreAsync(Guid id, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, ApiRoutes.TrashRestore(id), JNotesJsonContext.Default.Note, id, cancellationToken);

    public Task PurgeAsync(Guid id, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, ApiRoutes.TrashItem(id), id, cancellationToken);

    public async Task<string> SaveImageAsync(Guid noteId, Stream content, CancellationToken cancellationToken = default)
    {
        var bytes = await ImageBuffer.ReadAsync(content, cancellationToken);
        return (await api.UploadImageAsync(ApiRoutes.NoteImages(noteId), bytes, noteId, cancellationToken)).FileName;
    }
}
