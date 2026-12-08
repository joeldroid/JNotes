using System.Security.Cryptography;
using System.Text;
using JNotes.Core.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JNotes.Core.Users;

/// <summary>
/// Counts failed password attempts per account name and per public client address, in fixed windows that start at the first
/// counted attempt. A slot is taken <b>before</b> the password is checked (<see cref="TryBegin"/>), so parallel guesses can't
/// all slip past, and given back only by <see cref="Succeeded"/>. In memory and per process: a restart clears it, which is
/// acceptable for a single-instance app. Hand-written rather than <c>System.Threading.RateLimiting</c> because it has to refuse
/// without spending, refund a success and follow a movable clock.
/// <para>Names that resolve to an account and names that don't are kept apart, so a flood of made-up usernames can never block a
/// real account: the first table is bounded by the number of users, the second by a cap, and a full one drops its oldest entry.</para>
/// </summary>
public sealed class PasswordAttemptLimiter
{
    // A typed name is attacker-supplied and can be megabytes long; the table's size is only bounded if each key is.
    private const int MaxAccountKeyLength = 256;

    private static readonly TimeSpan FullTableWarningInterval = TimeSpan.FromMinutes(1);

    // One lock for all three tables: sign-in volumes are tiny.
    private readonly Lock _gate = new();
    private readonly PasswordAttemptLimitOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PasswordAttemptLimiter> _logger;
    private readonly Table _accounts;
    private readonly Table _unknownNames;
    private readonly Table _clients;
    private DateTimeOffset _lastFullTableWarning = DateTimeOffset.MinValue;
    private long _lastWindowId;

    public PasswordAttemptLimiter(IOptions<PasswordAttemptLimitOptions> options, TimeProvider timeProvider, ILogger<PasswordAttemptLimiter> logger)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
        _accounts = new Table(int.MaxValue, _options.AccountWindow); // one entry per user at most
        _unknownNames = new Table(_options.MaxTrackedUnknownNames, _options.AccountWindow);
        _clients = new Table(_options.MaxTrackedClients, _options.ClientWindow);
    }

    /// <summary>The client window an attempt was counted in, so that a success gives the slot back to that window and no other.</summary>
    public readonly record struct ClientSlot(string ClientKey, long WindowId);

    /// <summary>
    /// The one derivation of an account's counter key, so the password check and the admin reset can't drift: the stored
    /// username when <paramref name="typedName"/> resolved to <paramref name="account"/> (so every spelling the database's
    /// collation accepts shares one counter), otherwise the typed name, trimmed. Lower-cased either way.
    /// </summary>
    public static string AccountKey(UserAccount? account, string typedName)
    {
        var name = (account?.Username ?? typedName.Trim()).ToLowerInvariant();
        return name.Length <= MaxAccountKeyLength
            ? name
            : "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
    }

    /// <summary>
    /// Takes one attempt from the account's budget and, when <paramref name="clientKey"/> isn't null, from the client's. False
    /// means refused (nothing was taken): don't check the password, and try again after <paramref name="retryAfter"/>.
    /// </summary>
    /// <param name="accountName">The stored username; null for a name no account has, which is tracked apart and never logged.</param>
    /// <param name="clientSlot">What to hand to <see cref="Succeeded"/>; null when nothing was counted against a client.</param>
    public bool TryBegin(string accountKey, string? accountName, string? clientKey, out TimeSpan retryAfter, out ClientSlot? clientSlot)
    {
        clientSlot = null;
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            var names = accountName is null ? _unknownNames : _accounts;
            var account = names.Find(accountKey, now);
            var client = clientKey is null ? null : _clients.Find(clientKey, now);

            retryAfter = TimeSpan.Zero;
            var accountSpent = account is not null && account.Count >= _options.AccountMaxFailures;
            if (accountSpent)
            {
                retryAfter = account!.Start + _options.AccountWindow - now;
            }

            if (client is not null && client.Count >= _options.ClientMaxFailures)
            {
                var clientRetryAfter = client.Start + _options.ClientWindow - now;
                retryAfter = clientRetryAfter > retryAfter ? clientRetryAfter : retryAfter;
            }

            if (retryAfter > TimeSpan.Zero)
            {
                // Once per window, and at the first refusal rather than at the last allowed attempt, which may yet succeed.
                if (accountSpent && !account!.Warned)
                {
                    account.Warned = true;
                    _logger.LogWarning(
                        "Password attempts are being throttled for {Account} after {Failures} failures.",
                        accountName ?? "an unknown username",
                        account.Count);
                }

                return false;
            }

            if (account is null)
            {
                // Only the unknown names can be full. Drop the oldest rather than refuse: it guards no password.
                if (names.IsFull(now))
                {
                    names.RemoveOldest();
                    if (now - _lastFullTableWarning >= FullTableWarningInterval)
                    {
                        _lastFullTableWarning = now;
                        _logger.LogWarning(
                            "Over {Limit} unknown usernames have been tried recently; the oldest counts are being dropped.",
                            _options.MaxTrackedUnknownNames);
                    }
                }

                account = names.Add(accountKey, now, ++_lastWindowId);
            }

            account.Count++;

            // Fail open for the address when its table is full: the account limit still holds.
            if (clientKey is not null)
            {
                if (client is null && !_clients.IsFull(now))
                {
                    client = _clients.Add(clientKey, now, ++_lastWindowId);
                }

                if (client is not null)
                {
                    client.Count++;
                    clientSlot = new ClientSlot(clientKey, client.Id);
                }
            }

            return true;
        }
    }

    /// <summary>The password was right: forget the account's failures and give the client its slot back.</summary>
    public void Succeeded(string accountKey, ClientSlot? clientSlot)
    {
        lock (_gate)
        {
            Forget(accountKey);
            // Not if the attempt was never counted, or if its window has since ended and another one is running.
            if (clientSlot is { } slot
                && _clients.Find(slot.ClientKey, _timeProvider.GetUtcNow()) is { } client
                && client.Id == slot.WindowId
                && --client.Count <= 0)
            {
                _clients.Remove(slot.ClientKey);
            }
        }
    }

    /// <summary>Forgets the account's failures (an admin reset its password).</summary>
    public void Reset(string accountKey)
    {
        lock (_gate)
        {
            Forget(accountKey);
        }
    }

    // Both tables, in case the account was created while the name was still being counted as unknown. Callers hold _gate.
    private void Forget(string accountKey)
    {
        _accounts.Remove(accountKey);
        _unknownNames.Remove(accountKey);
    }

    private sealed class Window(string key, DateTimeOffset start, long id)
    {
        public long Id { get; } = id;

        public string Key { get; } = key;

        public DateTimeOffset Start { get; } = start;

        public int Count { get; set; }

        public bool Warned { get; set; }
    }

    /// <summary>
    /// Windows by key, also listed in the order they started. Every window of a table lasts equally long, so that is the order
    /// they expire in: purging and evicting only ever look at the front, and removing one takes it out of both at once.
    /// Callers hold _gate.
    /// </summary>
    private sealed class Table(int capacity, TimeSpan length)
    {
        private readonly Dictionary<string, LinkedListNode<Window>> _byKey = new(StringComparer.Ordinal);
        private readonly LinkedList<Window> _oldestFirst = new();

        /// <summary>The running window for <paramref name="key"/>; an expired one is dropped.</summary>
        public Window? Find(string key, DateTimeOffset now)
        {
            if (!_byKey.TryGetValue(key, out var node))
            {
                return null;
            }

            if (now - node.Value.Start < length)
            {
                return node.Value;
            }

            Remove(key);
            return null;
        }

        /// <summary>Whether there is no room for another window, after dropping the expired ones.</summary>
        public bool IsFull(DateTimeOffset now)
        {
            while (_oldestFirst.First is { } oldest && now - oldest.Value.Start >= length)
            {
                Remove(oldest.Value.Key);
            }

            return _byKey.Count >= capacity;
        }

        /// <summary>A new window for <paramref name="key"/>, which has none.</summary>
        public Window Add(string key, DateTimeOffset now, long id)
        {
            var window = new Window(key, now, id);
            _byKey.Add(key, _oldestFirst.AddLast(window));
            return window;
        }

        public void RemoveOldest()
        {
            if (_oldestFirst.First is { } oldest)
            {
                Remove(oldest.Value.Key);
            }
        }

        public void Remove(string key)
        {
            if (_byKey.Remove(key, out var node))
            {
                _oldestFirst.Remove(node);
            }
        }
    }
}
