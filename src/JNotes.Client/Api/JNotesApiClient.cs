using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;
using JNotes.Client.Auth;

namespace JNotes.Client.Api;

/// <summary>
/// The one place the browser talks to <c>/api</c>: JSON through <see cref="JNotesJsonContext"/>, the antiforgery header on
/// every non-GET (re-fetching the session and retrying once when the server says the token is stale, but only if it is still
/// the same signed-in user), a 401 handed to
/// <see cref="IUnauthorizedHandler"/>, and <see cref="ApiProblem"/> codes turned back into the domain exceptions the
/// Core services throw — so page code written against the Contracts interfaces behaves the same in either place.
/// </summary>
public sealed class JNotesApiClient(HttpClient http, ClientSession session, IUnauthorizedHandler unauthorized)
{
    /// <summary>GET, deserialized with <paramref name="typeInfo"/>.</summary>
    /// <param name="noteId">The note the call is about, for <see cref="NoteNotFoundException"/>/<see cref="NoteAccessDeniedException"/>.</param>
    public async Task<T> GetAsync<T>(string url, JsonTypeInfo<T> typeInfo, Guid? noteId = null, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Get, url, null, noteId, null, cancellationToken);
        return await ReadAsync(response, typeInfo, cancellationToken);
    }

    /// <summary>A request with a JSON body and a JSON response.</summary>
    public async Task<TResponse> SendJsonAsync<TRequest, TResponse>(
        HttpMethod method,
        string url,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        Guid? noteId = null,
        string? email = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(method, url, () => JsonContent.Create(body, requestTypeInfo), noteId, email, cancellationToken);
        return await ReadAsync(response, responseTypeInfo, cancellationToken);
    }

    /// <summary>A request with a JSON body and no response body.</summary>
    public async Task SendJsonAsync<TRequest>(
        HttpMethod method,
        string url,
        TRequest body,
        JsonTypeInfo<TRequest> requestTypeInfo,
        Guid? noteId = null,
        string? email = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(method, url, () => JsonContent.Create(body, requestTypeInfo), noteId, email, cancellationToken);
    }

    /// <summary>A request with no body and no response body (DELETE, POST …/leave).</summary>
    public async Task SendAsync(HttpMethod method, string url, Guid? noteId = null, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(method, url, null, noteId, null, cancellationToken);
    }

    /// <summary>A request with no body and a JSON response (POST …/restore).</summary>
    public async Task<T> SendAsync<T>(HttpMethod method, string url, JsonTypeInfo<T> typeInfo, Guid? noteId = null, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(method, url, null, noteId, null, cancellationToken);
        return await ReadAsync(response, typeInfo, cancellationToken);
    }

    /// <summary>
    /// A raw-bytes upload (<c>application/octet-stream</c>). The bytes are already in memory, so a retry after a stale
    /// antiforgery token can resend them.
    /// </summary>
    public async Task<ImageUploadResult> UploadImageAsync(string url, byte[] bytes, Guid? noteId = null, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            url,
            () =>
            {
                var content = new ByteArrayContent(bytes);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return content;
            },
            noteId,
            null,
            cancellationToken);
        return await ReadAsync(response, JNotesJsonContext.Default.ImageUploadResult, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync(typeInfo, cancellationToken)
            ?? throw new ApiException((int)response.StatusCode, null, "The server sent an empty response.");

    /// <summary>Returns the successful response (the caller disposes it); throws for anything else.</summary>
    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, Func<HttpContent>? content, Guid? noteId, string? email, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, url);
            if (content is not null)
            {
                request.Content = content();
            }

            if (method != HttpMethod.Get && method != HttpMethod.Head && session.Current.AntiforgeryToken is { } token)
            {
                request.Headers.TryAddWithoutValidation(ApiHeaders.Antiforgery, token);
            }

            var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                var problem = await ReadProblemAsync(response, cancellationToken);

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    unauthorized.OnUnauthorized();
                    throw new ApiException(401, problem?.Code, problem?.Detail);
                }

                // A stale antiforgery token (key rotation): refresh the session and retry once, but only as the same user.
                if (problem?.Code == ApiErrorCodes.Antiforgery && attempt == 0)
                {
                    if (await session.RefreshIfSameUserAsync(cancellationToken))
                    {
                        continue;
                    }

                    // Another tab signed out or signed in as someone else: never resend this write under the new identity.
                    unauthorized.OnUnauthorized();
                    throw new ApiException(401, ApiErrorCodes.Antiforgery, "You were signed in as someone else in another tab. Sign in again.");
                }

                throw ToException((int)response.StatusCode, problem, noteId, email);
            }
        }
    }

    private static async Task<ApiProblem?> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync(JNotesJsonContext.Default.ApiProblem, cancellationToken);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or InvalidOperationException)
        {
            return null; // not a problem document (a proxy's error page, say)
        }
    }

    private static Exception ToException(int status, ApiProblem? problem, Guid? noteId, string? email)
    {
        var detail = problem?.Detail;
        return problem?.Code switch
        {
            ApiErrorCodes.NoteNotFound => new NoteNotFoundException(noteId ?? Guid.Empty),
            ApiErrorCodes.NoteAccessDenied => new NoteAccessDeniedException(noteId ?? Guid.Empty, detail ?? "You don't have access to do that."),
            ApiErrorCodes.UnsupportedImage => new UnsupportedImageException(),
            ApiErrorCodes.ImageTooLarge => new ImageTooLargeException(),
            ApiErrorCodes.DuplicateEmail => new DuplicateEmailException(email ?? ""),
            ApiErrorCodes.InvalidEmail => new InvalidEmailException(email ?? ""),
            ApiErrorCodes.InvalidOperation => new InvalidOperationException(detail),
            ApiErrorCodes.IncorrectPassword => new IncorrectPasswordException(),
            ApiErrorCodes.ReauthRequired => detail is null ? new ReauthenticationRequiredException() : new ReauthenticationRequiredException(detail),
            ApiErrorCodes.PasswordPolicy => new PasswordPolicyException(detail ?? "That password isn't allowed."),
            ApiErrorCodes.TooManyAttempts => new TooManyAttemptsException(detail ?? "Too many attempts. Try again later."),
            ApiErrorCodes.SaveConflict => new IOException(detail),
            ApiErrorCodes.AdminRequired => new AdminRequiredException(detail ?? "Only an admin can do that."),
            ApiErrorCodes.UserNotFound => new UserNotFoundException(),
            ApiErrorCodes.CannotDeleteSelf => new CannotDeleteSelfException(),
            ApiErrorCodes.CannotDeleteLastAdmin => new CannotDeleteLastAdminException(),
            ApiErrorCodes.ImageCleanupFailed => new ImageCleanupFailedException(),
            ApiErrorCodes.UserDeleteFailed => new UserDeleteFailedException(),
            ApiErrorCodes.RescanFailed => new NotesRescanFailedException(),
            _ => new ApiException(status, problem?.Code, detail),
        };
    }
}
