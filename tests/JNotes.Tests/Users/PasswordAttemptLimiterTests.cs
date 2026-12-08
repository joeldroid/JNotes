using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JNotes.Tests.Users;

public class PasswordAttemptLimiterTests
{
    private sealed class RecordingLogger : ILogger<PasswordAttemptLimiter>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private readonly TestTimeProvider _clock = new();
    private readonly RecordingLogger _logger = new();

    public PasswordAttemptLimiterTests() => _clock.Freeze(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));

    private PasswordAttemptLimiter Create(Action<PasswordAttemptLimitOptions>? configure = null)
    {
        var options = new PasswordAttemptLimitOptions();
        configure?.Invoke(options);
        return new PasswordAttemptLimiter(Options.Create(options), _clock, _logger);
    }

    private static bool Begin(PasswordAttemptLimiter limiter, string account, string? client = null) =>
        limiter.TryBegin(account, account, client, out _, out _);

    [Fact]
    public void The_defaults_are_the_products_numbers()
    {
        var options = new PasswordAttemptLimitOptions();

        Assert.Equal((10, TimeSpan.FromMinutes(15)), (options.AccountMaxFailures, options.AccountWindow));
        Assert.Equal((50, TimeSpan.FromMinutes(15)), (options.ClientMaxFailures, options.ClientWindow));
        Assert.Equal((50_000, 50_000), (options.MaxTrackedUnknownNames, options.MaxTrackedClients));
    }

    [Fact]
    public void The_eleventh_attempt_is_refused_until_the_window_that_began_at_the_first_one_ends()
    {
        var limiter = Create();
        for (var i = 0; i < 10; i++)
        {
            Assert.True(Begin(limiter, "ann"));
            _clock.Advance(TimeSpan.FromSeconds(10));
        }

        Assert.False(limiter.TryBegin("ann", "ann", null, out var retryAfter, out _));
        Assert.Equal(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(100), retryAfter);

        // Refused attempts don't extend the window.
        _clock.Advance(retryAfter - TimeSpan.FromSeconds(1));
        Assert.False(Begin(limiter, "ann"));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(Begin(limiter, "ann"));
    }

    [Fact]
    public void A_success_clears_the_account_and_gives_the_client_its_slot_back()
    {
        var limiter = Create(o =>
        {
            o.AccountMaxFailures = 3;
            o.ClientMaxFailures = 3;
        });
        Assert.True(Begin(limiter, "ann", "client"));
        Assert.True(Begin(limiter, "ann", "client"));
        Assert.True(limiter.TryBegin("ann", "ann", "client", out _, out var slot));
        limiter.Succeeded("ann", slot);

        // The account starts over; the client keeps the two failures and has one attempt left.
        Assert.True(Begin(limiter, "ann", "client"));
        Assert.False(Begin(limiter, "ann", "client"));
        Assert.True(Begin(limiter, "ann"));
        Assert.True(Begin(limiter, "ann"));
        Assert.False(Begin(limiter, "ann"));
    }

    [Fact]
    public void A_success_after_its_window_ended_gives_nothing_back_to_the_next_one()
    {
        var limiter = Create(o => o.ClientMaxFailures = 1);
        Assert.True(limiter.TryBegin("ann", "ann", "client", out _, out var slow));
        _clock.Advance(TimeSpan.FromMinutes(15));
        Assert.True(Begin(limiter, "bob", "client"));

        limiter.Succeeded("ann", slow);

        Assert.False(Begin(limiter, "cat", "client"));
    }

    [Fact]
    public void A_success_that_was_never_counted_against_the_client_gives_nothing_back()
    {
        var limiter = Create(o =>
        {
            o.ClientMaxFailures = 1;
            o.MaxTrackedClients = 1;
        });
        Assert.True(Begin(limiter, "ann", "first"));
        Assert.True(limiter.TryBegin("bob", "bob", "second", out _, out var untracked)); // the table is full
        Assert.Null(untracked);
        _clock.Advance(TimeSpan.FromMinutes(15));
        Assert.True(Begin(limiter, "cat", "second"));

        limiter.Succeeded("bob", untracked);

        Assert.False(Begin(limiter, "dan", "second"));
    }

    [Fact]
    public void Accounts_are_counted_independently()
    {
        var limiter = Create(o => o.AccountMaxFailures = 1);

        Assert.True(Begin(limiter, "ann"));
        Assert.False(Begin(limiter, "ann"));
        Assert.True(Begin(limiter, "ben"));
    }

    [Fact]
    public void The_client_limit_holds_across_accounts_and_a_refusal_takes_nothing()
    {
        var limiter = Create(o =>
        {
            o.AccountMaxFailures = 1;
            o.ClientMaxFailures = 2;
        });
        Assert.True(Begin(limiter, "ann", "client"));
        Assert.True(Begin(limiter, "ben", "client"));

        Assert.False(limiter.TryBegin("cat", "cat", "client", out var retryAfter, out _));
        Assert.Equal(TimeSpan.FromMinutes(15), retryAfter);
        Assert.True(Begin(limiter, "cat", "other-client")); // the refused attempt did not count against "cat"
    }

    [Fact]
    public void A_refusal_by_the_account_does_not_count_against_the_client()
    {
        var limiter = Create(o =>
        {
            o.AccountMaxFailures = 1;
            o.ClientMaxFailures = 2;
        });
        Assert.True(Begin(limiter, "ann", "client"));
        Assert.False(Begin(limiter, "ann", "client"));
        Assert.False(Begin(limiter, "ann", "client"));

        Assert.True(Begin(limiter, "ben", "client"));
    }

    [Fact]
    public void Without_a_client_key_there_is_no_client_limit()
    {
        var limiter = Create(o => o.ClientMaxFailures = 1);

        Assert.True(Begin(limiter, "ann"));
        Assert.True(Begin(limiter, "ben"));
        Assert.True(Begin(limiter, "cat"));
    }

    // A name no account has: no stored username goes with it.
    private static bool BeginUnknown(PasswordAttemptLimiter limiter, string name) => limiter.TryBegin(name, null, null, out _, out _);

    [Fact]
    public void A_flood_of_unknown_names_never_blocks_an_existing_account_which_is_still_limited_at_ten()
    {
        var limiter = Create(o => o.MaxTrackedUnknownNames = 5);

        for (var i = 0; i < 1_000; i++)
        {
            Assert.True(BeginUnknown(limiter, $"made-up-{i}"));
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.True(Begin(limiter, "ann"));
        }

        Assert.False(Begin(limiter, "ann"));
        Assert.True(Begin(limiter, "ben"));
    }

    [Fact]
    public void A_throttled_account_stays_throttled_through_a_flood()
    {
        var limiter = Create(o => o.MaxTrackedUnknownNames = 2);
        for (var i = 0; i < 10; i++)
        {
            Begin(limiter, "ann");
        }

        for (var i = 0; i < 1_000; i++)
        {
            BeginUnknown(limiter, $"made-up-{i}");
        }

        Assert.False(Begin(limiter, "ann"));
    }

    [Fact]
    public void Existing_accounts_are_not_capped()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedUnknownNames = 1;
            o.AccountMaxFailures = 1;
        });

        for (var i = 0; i < 100; i++)
        {
            Assert.True(Begin(limiter, $"user-{i}"));
        }

        Assert.False(Begin(limiter, "user-0"));
    }

    [Fact]
    public void A_full_table_of_unknown_names_drops_the_oldest_and_never_grows_past_its_cap()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedUnknownNames = 3;
            o.AccountMaxFailures = 1;
        });
        for (var i = 0; i < 100; i++)
        {
            Assert.True(BeginUnknown(limiter, $"name-{i}"));
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        // The last three are still counted (a refusal changes nothing), and the one before them is forgotten.
        Assert.False(BeginUnknown(limiter, "name-99"));
        Assert.False(BeginUnknown(limiter, "name-98"));
        Assert.False(BeginUnknown(limiter, "name-97"));
        Assert.True(BeginUnknown(limiter, "name-96")); // adding it again drops name-97, now the oldest
        Assert.False(BeginUnknown(limiter, "name-98"));
        Assert.True(BeginUnknown(limiter, "name-97"));

        var warnings = _logger.Entries.Where(e => e.Message.Contains("unknown usernames have been tried")).ToList();
        Assert.Equal(2, warnings.Count); // at most once a minute over the 99 seconds
        Assert.All(warnings, e => Assert.Equal(LogLevel.Warning, e.Level));
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("name-"));
    }

    [Fact]
    public void A_name_forgotten_and_counted_again_is_the_newest_not_the_next_to_be_dropped()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedUnknownNames = 2;
            o.AccountMaxFailures = 1;
        });
        BeginUnknown(limiter, "first");
        BeginUnknown(limiter, "second");
        limiter.Reset("first");
        Assert.True(BeginUnknown(limiter, "first"));

        Assert.True(BeginUnknown(limiter, "third")); // drops "second"

        Assert.False(BeginUnknown(limiter, "first"));
        Assert.True(BeginUnknown(limiter, "second"));
    }

    [Fact]
    public void Forgotten_names_leave_nothing_behind_to_take_up_room()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedUnknownNames = 2;
            o.AccountMaxFailures = 1;
        });
        BeginUnknown(limiter, "kept");

        for (var i = 0; i < 1_000; i++)
        {
            Assert.True(BeginUnknown(limiter, "passing"));
            limiter.Succeeded("passing", null);
        }

        Assert.False(BeginUnknown(limiter, "kept"));
    }

    [Fact]
    public void Expired_entries_make_room_before_anything_running_is_dropped()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedUnknownNames = 2;
            o.AccountMaxFailures = 1;
        });
        BeginUnknown(limiter, "old");
        _clock.Advance(TimeSpan.FromMinutes(10));
        BeginUnknown(limiter, "recent");
        _clock.Advance(TimeSpan.FromMinutes(5)); // "old" has expired

        Assert.True(BeginUnknown(limiter, "new"));

        Assert.False(BeginUnknown(limiter, "recent"));
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("unknown usernames have been tried"));
    }

    [Fact]
    public void A_full_client_table_lets_new_clients_through_unlimited_but_keeps_the_tracked_ones()
    {
        var limiter = Create(o =>
        {
            o.MaxTrackedClients = 1;
            o.ClientMaxFailures = 1;
        });
        Assert.True(Begin(limiter, "ann", "first"));

        Assert.True(Begin(limiter, "ben", "second"));
        Assert.True(Begin(limiter, "cat", "second"));
        Assert.False(Begin(limiter, "dan", "first"));
    }

    [Fact]
    public void Parallel_attempts_never_get_more_than_the_maximum()
    {
        var limiter = Create();
        var granted = 0;

        Parallel.For(0, 500, new ParallelOptions { MaxDegreeOfParallelism = 32 }, _ =>
        {
            if (Begin(limiter, "ann"))
            {
                Interlocked.Increment(ref granted);
            }
        });

        Assert.Equal(10, granted);
    }

    [Fact]
    public void Reset_forgets_the_account()
    {
        var limiter = Create(o => o.AccountMaxFailures = 1);
        Assert.True(Begin(limiter, "ann"));

        limiter.Reset("ann");

        Assert.True(Begin(limiter, "ann"));
    }

    [Fact]
    public void One_warning_per_window_at_the_first_refusal_and_never_the_typed_text_of_an_unknown_name()
    {
        var limiter = Create(o => o.AccountMaxFailures = 2);

        limiter.TryBegin("hunter2-typed-in-the-wrong-box", null, null, out _, out _);
        limiter.TryBegin("hunter2-typed-in-the-wrong-box", null, null, out _, out _);
        Assert.Empty(_logger.Entries); // the last allowed attempt might still succeed

        limiter.TryBegin("hunter2-typed-in-the-wrong-box", null, null, out _, out _);
        limiter.TryBegin("hunter2-typed-in-the-wrong-box", null, null, out _, out _);
        var warning = Assert.Single(_logger.Entries);
        Assert.Equal((LogLevel.Warning, "Password attempts are being throttled for an unknown username after 2 failures."), warning);

        for (var i = 0; i < 4; i++)
        {
            Begin(limiter, "ann");
        }

        Assert.Equal("Password attempts are being throttled for ann after 2 failures.", _logger.Entries[^1].Message);
        Assert.Equal(2, _logger.Entries.Count);

        _clock.Advance(TimeSpan.FromMinutes(15));
        for (var i = 0; i < 4; i++)
        {
            Begin(limiter, "ann");
        }

        Assert.Equal(3, _logger.Entries.Count); // a new window warns again
    }

    [Fact]
    public void The_account_key_is_the_stored_name_when_there_is_one_and_the_trimmed_lowercase_text_otherwise()
    {
        var account = new UserAccount
        {
            Id = Guid.NewGuid(),
            Username = "alice",
            CreatedAt = _clock.GetUtcNow(),
            Role = UserRole.Member,
            SecurityStamp = "",
        };

        Assert.Equal("alice", PasswordAttemptLimiter.AccountKey(account, "al­ice"));
        Assert.Equal("nobody", PasswordAttemptLimiter.AccountKey(null, "  NoBody "));
    }

    [Fact]
    public void An_enormous_typed_name_still_makes_a_short_distinct_key()
    {
        var first = PasswordAttemptLimiter.AccountKey(null, new string('a', 100_000));
        var second = PasswordAttemptLimiter.AccountKey(null, new string('a', 100_000) + "b");

        Assert.True(first.Length < 100);
        Assert.NotEqual(first, second);
        Assert.Equal(first, PasswordAttemptLimiter.AccountKey(null, new string('A', 100_000)));
    }
}
