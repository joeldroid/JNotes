using JNotes.Core.Agents;
using JNotes.Core.Data;
using JNotes.Core.Storage;

namespace JNotes.Core.Users;

/// <inheritdoc cref="IUserManagementService"/>
public sealed class UserManagementService : IUserManagementService
{
    // Serializes the last-admin check with the delete it guards: two admins deleting each other at once could otherwise
    // both pass the count and leave no admin. In memory, so per process, like PasswordAttemptLimiter (a single instance).
    private static readonly SemaphoreSlim DeleteGate = new(1, 1);

    private readonly IUserRepository _userRepository;
    private readonly INoteFileStore _fileStore;
    private readonly IApiTokenRepository _apiTokens;
    private readonly PasswordAttemptLimiter _passwordAttempts;

    public UserManagementService(
        IUserRepository userRepository, INoteFileStore fileStore, IApiTokenRepository apiTokens, PasswordAttemptLimiter passwordAttempts)
    {
        _userRepository = userRepository;
        _fileStore = fileStore;
        _apiTokens = apiTokens;
        _passwordAttempts = passwordAttempts;
    }

    public async Task DeleteUserAsync(Guid targetUserId, Guid requestingUserId, CancellationToken cancellationToken = default)
    {
        if (targetUserId == requestingUserId)
        {
            throw new CannotDeleteSelfException();
        }

        var requester = await _userRepository.GetUserByIdAsync(requestingUserId, cancellationToken);
        if (requester?.Role != UserRole.Admin)
        {
            throw new AdminRequiredException();
        }

        await DeleteGate.WaitAsync(cancellationToken);
        try
        {
            var target = await _userRepository.GetUserByIdAsync(targetUserId, cancellationToken);
            if (target is null)
            {
                return; // already gone — tolerate as a no-op success, same as a retried delete
            }

            if (target.Role == UserRole.Admin)
            {
                var admins = (await _userRepository.GetAllUsersAsync(cancellationToken)).Count(u => u.Role == UserRole.Admin);
                if (admins <= 1)
                {
                    throw new CannotDeleteLastAdminException();
                }
            }

            // File-move before DB-delete: if the move fails, the account still fully exists and this
            // can just be retried, rather than leaving an index-less orphaned file tree on disk.
            // The row delete below also cascades the user's NoteShares, both as owner and as recipient.
            await _fileStore.ArchiveUserFolderAsync(targetUserId, cancellationToken);
            await _userRepository.DeleteUserAsync(targetUserId, cancellationToken);
        }
        finally
        {
            DeleteGate.Release();
        }
    }

    public async Task UpdateProfileAsync(Guid targetUserId, Guid requestingUserId, string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default)
    {
        var requester = await _userRepository.GetUserByIdAsync(requestingUserId, cancellationToken);
        var requesterIsAdmin = requester?.Role == UserRole.Admin;

        if (targetUserId != requestingUserId && !requesterIsAdmin)
        {
            // Not reachable through the UI today (only the admin-only Administration page can target
            // someone else) — defensive, the same belt-and-suspenders DeleteUserAsync already does.
            throw new InvalidOperationException("Only an admin can edit another user's profile.");
        }

        var target = targetUserId == requestingUserId ? requester : await _userRepository.GetUserByIdAsync(targetUserId, cancellationToken);
        if (target is null)
        {
            return; // gone — nothing to update
        }

        if (!requesterIsAdmin && !string.Equals(email, target.Email, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only an admin can change your email.");
        }

        // Only a changed email is checked, so a value stored before this rule never blocks a save.
        if (email is not null && !string.Equals(email, target.Email, StringComparison.Ordinal) && !UserValidation.IsValidEmail(email))
        {
            throw new InvalidEmailException(email);
        }

        await _userRepository.UpdateProfileAsync(targetUserId, firstName, lastName, email, cancellationToken);
    }

    public async Task ResetPasswordAsync(Guid targetUserId, Guid requestingUserId, string newPassword, CancellationToken cancellationToken = default)
    {
        var requester = await _userRepository.GetUserByIdAsync(requestingUserId, cancellationToken);
        if (requester?.Role != UserRole.Admin)
        {
            throw new AdminRequiredException();
        }

        if (targetUserId == requestingUserId)
        {
            throw new InvalidOperationException("Change your own password from My Account.");
        }

        if (newPassword is null || newPassword.Length < PasswordRules.MinLength)
        {
            throw new PasswordPolicyException($"New password must be at least {PasswordRules.MinLength} characters.");
        }

        // The reset signs the target out everywhere, and their agents' access tokens (which a stolen password could
        // have minted, or which a compromised account's owner can no longer vouch for) go with it. Tokens first, so
        // a failure in between leaves the account without tokens rather than with them.
        await _apiTokens.DeleteAllForUserAsync(targetUserId, cancellationToken);

        // Rotates the target's security stamp, so every session they have is signed out. A target that is
        // already gone is a no-op.
        await _userRepository.SetPasswordAsync(targetUserId, newPassword, cancellationToken);

        // The reset is how a locked-out user gets back in, so the failed attempts against the account are forgotten.
        if (await _userRepository.GetUserByIdAsync(targetUserId, cancellationToken) is { } target)
        {
            _passwordAttempts.Reset(PasswordAttemptLimiter.AccountKey(target, target.Username));
        }
    }
}
