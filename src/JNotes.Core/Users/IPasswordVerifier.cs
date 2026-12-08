using System.Net;
using JNotes.Core.Data;

namespace JNotes.Core.Users;

/// <summary>
/// Every password check a caller makes: <see cref="IUserRepository.VerifyPasswordAsync"/> behind the limits on failed attempts
/// (<see cref="PasswordAttemptLimiter"/>).
/// </summary>
public interface IPasswordVerifier
{
    /// <summary>The account, or null for a wrong password, an unknown username or an account without a password.</summary>
    /// <param name="clientAddress">Where the attempt came from, for the per-address limit; null to apply the account limit only.</param>
    /// <exception cref="TooManyAttemptsException">Too many failed attempts: the password was not checked.</exception>
    Task<UserAccount?> VerifyAsync(string username, string password, IPAddress? clientAddress, CancellationToken cancellationToken = default);
}
