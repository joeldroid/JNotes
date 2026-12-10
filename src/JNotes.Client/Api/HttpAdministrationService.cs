namespace JNotes.Client.Api;

/// <inheritdoc cref="IAdministrationService"/>
public sealed class HttpAdministrationService(JNotesApiClient api) : IAdministrationService
{
    public async Task<AdminOverview> GetOverviewAsync(CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.AdminOverview, JNotesJsonContext.Default.AdminOverview, cancellationToken: cancellationToken);

    public Task SetPasswordAuthEnabledAsync(bool enabled, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.AdminPasswordAuth,
            new SetPasswordAuthRequest(enabled),
            JNotesJsonContext.Default.SetPasswordAuthRequest,
            cancellationToken: cancellationToken);

    public async Task<AdminRescanResult> RescanMyNotesAsync(CancellationToken cancellationToken = default) =>
        await api.SendAsync(HttpMethod.Post, ApiRoutes.AdminRescan, JNotesJsonContext.Default.AdminRescanResult, cancellationToken: cancellationToken);

    public async Task SetImageCleanupIntervalDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        try
        {
            await api.SendJsonAsync(
                HttpMethod.Put,
                ApiRoutes.AdminImageCleanupInterval,
                new SetImageCleanupIntervalRequest(days),
                JNotesJsonContext.Default.SetImageCleanupIntervalRequest,
                cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.Code == ApiErrorCodes.Validation)
        {
            // The generic `validation` code only means an administration rule on these calls (see HttpApiTokenService).
            throw new AdminValidationException(ex.Message);
        }
    }

    public async Task<AdminImageCleanupResult> CleanUpImagesNowAsync(CancellationToken cancellationToken = default) =>
        await api.SendAsync(HttpMethod.Post, ApiRoutes.AdminImageCleanup, JNotesJsonContext.Default.AdminImageCleanupResult, cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken cancellationToken = default) =>
        await api.GetAsync(ApiRoutes.AdminUsers, JNotesJsonContext.Default.ListAdminUser, cancellationToken: cancellationToken);

    public async Task<AdminUser> CreateUserAsync(string username, bool isAdmin, string? email, string? password, CancellationToken cancellationToken = default)
    {
        try
        {
            return await api.SendJsonAsync(
                HttpMethod.Post,
                ApiRoutes.AdminUsers,
                new CreateUserRequest(username, isAdmin, email, password),
                JNotesJsonContext.Default.CreateUserRequest,
                JNotesJsonContext.Default.AdminUser,
                // Only quoted in a typed exception's message, so spelled as the server stores it.
                email: email?.Trim(),
                cancellationToken: cancellationToken);
        }
        catch (ApiException ex) when (ex.Code == ApiErrorCodes.DuplicateUsername)
        {
            throw new DuplicateUsernameException(username.Trim());
        }
        catch (ApiException ex) when (ex.Code == ApiErrorCodes.InvalidUsername)
        {
            throw new InvalidUsernameException(username.Trim());
        }
        catch (ApiException ex) when (ex.Code == ApiErrorCodes.Validation)
        {
            throw new AdminValidationException(ex.Message);
        }
    }

    public Task UpdateUserProfileAsync(Guid userId, string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Put,
            ApiRoutes.AdminUserProfile(userId),
            new UpdateProfileRequest(firstName, lastName, email),
            JNotesJsonContext.Default.UpdateProfileRequest,
            email: email,
            cancellationToken: cancellationToken);

    public Task ResetUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default) =>
        api.SendJsonAsync(
            HttpMethod.Post,
            ApiRoutes.AdminUserPassword(userId),
            new ResetPasswordRequest(newPassword),
            JNotesJsonContext.Default.ResetPasswordRequest,
            cancellationToken: cancellationToken);

    public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        api.SendAsync(HttpMethod.Delete, ApiRoutes.AdminUser(userId), cancellationToken: cancellationToken);
}
