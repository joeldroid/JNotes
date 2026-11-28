namespace JNotes.Client.Api;

/// <inheritdoc cref="INoteSharingService"/>
public sealed class HttpNoteSharingService(JNotesApiClient api) : INoteSharingService
{
    public async Task<IReadOnlyList<NoteShareEntry>> ListSharesAsync(Guid noteId, CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.NoteShares(noteId), JNotesJsonContext.Default.IReadOnlyListNoteShareEntry, noteId, cancellationToken);

    public async Task<IReadOnlyList<ShareRecipientCandidate>> SearchRecipientsAsync(
        Guid noteId, string? term, int limit = 10, CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.NoteShareCandidates(noteId, term, limit), JNotesJsonContext.Default.IReadOnlyListShareRecipientCandidate, noteId, cancellationToken);

    public Task ShareAsync(Guid noteId, Guid recipientUserId, NoteSharePermission permission, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.NoteShare(noteId, recipientUserId),
            new SetShareRequest(permission),
            JNotesJsonContext.Default.SetShareRequest,
            noteId,
            cancellationToken: cancellationToken);

    public Task UnshareAsync(Guid noteId, Guid recipientUserId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, ApiRoutes.NoteShare(noteId, recipientUserId), noteId, cancellationToken);

    public Task LeaveAsync(Guid noteId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Post, ApiRoutes.NoteLeave(noteId), noteId, cancellationToken);
}
