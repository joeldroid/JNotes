using JNotes.Contracts.Notes;

namespace JNotes.Contracts.Api;

/// <summary>
/// The <c>/api</c> URLs, as relative URLs (no leading slash) for the browser client's <c>HttpClient.BaseAddress</c>.
/// The server maps the same templates; keeping both ends here stops them drifting.
/// </summary>
public static class ApiRoutes
{
    public const string Session = "api/session";
    public const string Account = "api/account";
    public const string AccountProfile = "api/account/profile";
    public const string AccountPassword = "api/account/password";
    public const string AccountTheme = "api/account/theme";
    public const string AccountTokens = "api/account/tokens";
    public const string Notes = "api/notes";
    public const string NoteTags = "api/notes/tags";
    public const string NoteTagSuggestions = "api/notes/tag-suggestions";
    public const string Trash = "api/trash";
    public const string Images = "api/images";
    public const string AdminOverview = "api/admin/overview";
    public const string AdminPasswordAuth = "api/admin/security/password-auth";
    public const string AdminRescan = "api/admin/index/rescan";
    public const string AdminImageCleanupInterval = "api/admin/images/cleanup-interval";
    public const string AdminImageCleanup = "api/admin/images/cleanup";
    public const string AdminUsers = "api/admin/users";

    public static string NoteList(NoteSearchQuery query)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(query.SearchText))
        {
            parts.Add("q=" + Uri.EscapeDataString(query.SearchText));
        }

        if (!string.IsNullOrEmpty(query.Tag))
        {
            parts.Add("tag=" + Uri.EscapeDataString(query.Tag));
        }

        if (query.Scope != NoteListScope.All)
        {
            parts.Add("scope=" + query.Scope);
        }

        if (query.Limit is { } limit)
        {
            parts.Add("limit=" + limit);
        }

        if (query.Offset is { } offset)
        {
            parts.Add("offset=" + offset);
        }

        return parts.Count == 0 ? Notes : Notes + "?" + string.Join('&', parts);
    }

    public static string TagSuggestions(string? term, IEnumerable<string> exclude, int limit)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(term))
        {
            parts.Add("term=" + Uri.EscapeDataString(term));
        }

        parts.AddRange(exclude.Select(e => "exclude=" + Uri.EscapeDataString(e)));
        parts.Add("limit=" + limit);
        return NoteTagSuggestions + "?" + string.Join('&', parts);
    }

    public static string AccountToken(Guid id) => $"api/account/tokens/{id}";

    public static string AdminUser(Guid id) => $"api/admin/users/{id}";

    public static string AdminUserProfile(Guid id) => $"api/admin/users/{id}/profile";

    public static string AdminUserPassword(Guid id) => $"api/admin/users/{id}/password";

    public static string Note(Guid id) => $"api/notes/{id}";

    public static string NoteImages(Guid id) => $"api/notes/{id}/images";

    public static string NoteShares(Guid id) => $"api/notes/{id}/shares";

    public static string NoteShare(Guid id, Guid userId) => $"api/notes/{id}/shares/{userId}";

    public static string NoteShareCandidates(Guid id, string? term, int limit) =>
        $"api/notes/{id}/share-candidates?term={Uri.EscapeDataString(term ?? "")}&limit={limit}";

    public static string NoteLeave(Guid id) => $"api/notes/{id}/leave";

    public static string TrashRestore(Guid id) => $"api/trash/{id}/restore";

    public static string TrashItem(Guid id) => $"api/trash/{id}";
}
