using System.Net;

namespace JNotes.Client.Api;

/// <inheritdoc cref="IAccountService"/>
public sealed class HttpAccountService(JNotesApiClient api) : IAccountService
{
    public async Task<MyAccount?> GetMyAccountAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await api.GetAsync(ApiRoutes.Account, JNotesJsonContext.Default.MyAccount, cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.Status == (int)HttpStatusCode.NotFound && ex.Code == ApiErrorCodes.AccountNotFound)
        {
            return null;
        }
    }

    public Task UpdateMyProfileAsync(string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.AccountProfile,
            new UpdateProfileRequest(firstName, lastName, email),
            JNotesJsonContext.Default.UpdateProfileRequest,
            email: email,
            cancellationToken: cancellationToken);

    public Task ChangeMyPasswordAsync(string? currentPassword, string newPassword, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Post,
            ApiRoutes.AccountPassword,
            new ChangePasswordRequest(currentPassword, newPassword),
            JNotesJsonContext.Default.ChangePasswordRequest,
            cancellationToken: cancellationToken);

    public Task SetMyThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.AccountTheme,
            new SetThemeRequest(theme),
            JNotesJsonContext.Default.SetThemeRequest,
            cancellationToken: cancellationToken);
}
