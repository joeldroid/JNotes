using System.Net;

namespace JNotes.Client.Api;

/// <inheritdoc cref="IApiTokenService"/>
public sealed class HttpApiTokenService(JNotesApiClient api) : IApiTokenService
{
    public async Task<IReadOnlyList<ApiTokenInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.AccountTokens, JNotesJsonContext.Default.ListApiTokenInfo, cancellationToken: cancellationToken);

    public async Task<CreatedApiToken> CreateAsync(string name, ApiTokenScope scope, int? expiresInDays, string? currentPassword, CancellationToken cancellationToken = default)
    {
        try
        {
            return await api.SendJsonAsync(
                HttpMethod.Post,
                ApiRoutes.AccountTokens,
                new CreateApiTokenRequest(name, scope, expiresInDays, currentPassword),
                JNotesJsonContext.Default.CreateApiTokenRequest,
                JNotesJsonContext.Default.CreatedApiToken,
                cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.Status == (int)HttpStatusCode.BadRequest && ex.Code == ApiErrorCodes.Validation)
        {
            // The generic 400 `validation` code is shared by every endpoint; only here does it mean a broken token rule,
            // so only here does it become the typed exception the Core service throws. Its detail is written for the user.
            throw new ApiTokenValidationException(ex.Message);
        }
    }

    public async Task<bool> RevokeAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            await api.SendAsync(HttpMethod.Delete, ApiRoutes.AccountToken(id), cancellationToken: cancellationToken);
            return true;
        }
        catch (ApiException ex) when (ex.Status == (int)HttpStatusCode.NotFound && ex.Code == ApiErrorCodes.TokenNotFound)
        {
            return false;
        }
    }
}
