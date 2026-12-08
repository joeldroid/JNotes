using System.Net;
using JNotes.Core.Data;

namespace JNotes.Core.Users;

/// <inheritdoc cref="IPasswordVerifier"/>
public sealed class PasswordVerifier(IUserRepository userRepository, PasswordAttemptLimiter limiter) : IPasswordVerifier
{
    public async Task<UserAccount?> VerifyAsync(string username, string password, IPAddress? clientAddress, CancellationToken cancellationToken = default)
    {
        var account = await userRepository.GetUserByUsernameAsync(username, cancellationToken);
        var accountKey = PasswordAttemptLimiter.AccountKey(account, username);
        var clientKey = ClientAddressKey.For(clientAddress);

        // Unknown names and accounts without a password are counted and refused like any other.
        // The slot is taken now and stays taken unless the password turns out right, also when the check throws or is cancelled.
        if (!limiter.TryBegin(accountKey, account?.Username, clientKey, out var retryAfter, out var clientSlot))
        {
            throw new TooManyAttemptsException(retryAfter);
        }

        var user = await userRepository.VerifyPasswordAsync(account?.Username ?? username, password, cancellationToken);
        if (user is not null)
        {
            limiter.Succeeded(accountKey, clientSlot);
        }

        return user;
    }
}
