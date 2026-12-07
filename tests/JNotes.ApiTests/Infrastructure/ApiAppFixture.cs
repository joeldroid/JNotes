using System.Globalization;
using System.Security.Cryptography;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using JNotes.Web.Mcp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace JNotes.ApiTests.Infrastructure;

public sealed record ApiUser(Guid Id, string Username, string Password);

/// <summary>
/// One real JNotes.Web per test run (Program.cs unmodified, hosted on TestServer), one throwaway PostgreSQL database and
/// temp notes/keys folders. Users are created through <see cref="IUserRepository"/> and tests sign in through the real
/// <c>/login</c> form (see <see cref="ApiTestClient"/>). Configuration is process environment variables set only while the
/// host starts, exactly like the browser suite's fixture: <c>Program.cs</c> reads some keys before <c>Build()</c>.
/// </summary>
public class ApiAppFixture : IAsyncLifetime
{
    // The environment is process-wide, so two fixtures starting at once would trample each other's values.
    private static readonly SemaphoreSlim EnvironmentGate = new(1, 1);

    private string _root = "";
    private TestPostgresDatabase? _database;
    private WebApplicationFactory<global::Program>? _factory;

    /// <summary>The <c>MCP_ENABLED</c> value the host starts with; <see cref="ApiAppFixtureMcpOff"/> overrides it.</summary>
    protected virtual string? McpEnabledValue => "true";

    /// <summary>Everything the host logged at the configured levels (the same filters as production), for "no Error" and "never logs content" checks.</summary>
    public RecordingLoggerProvider Logs { get; } = new();

    /// <summary>Lets a fixture override services after <c>Program.cs</c> registered its own (for example a tiny MCP rate limit).</summary>
    protected virtual void ConfigureHostServices(IServiceCollection services) =>
        // The product's write budget (10 calls, one back every 6 s) would throttle ordinary tests that call write tools a lot;
        // the fixture that tests the limit itself sets its own.
        services.Configure<McpRateLimitOptions>(options => options.WriteBurst = 10_000);

    public IServiceProvider Services => _factory!.Services;

    public string NotesPath => Path.Combine(_root, "notes");

    public ApiUser Admin { get; private set; } = null!;

    public ApiUser Alice { get; private set; } = null!;

    public ApiUser Bob { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _root = Path.Combine(Path.GetTempPath(), "jnotes-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(NotesPath);
        Directory.CreateDirectory(Path.Combine(_root, "keys"));
        _database = await TestPostgresDatabase.CreateAsync("jnotes_api_");
        var pg = new NpgsqlConnectionStringBuilder(_database.ConnectionString);

        // A null value is removed from the environment for the duration, so a developer's own OIDC_*
        // can't leak into the app.
        var environment = new Dictionary<string, string?>
        {
            ["POSTGRES_HOST"] = pg.Host,
            ["POSTGRES_PORT"] = pg.Port.ToString(CultureInfo.InvariantCulture),
            ["POSTGRES_DB"] = pg.Database,
            ["POSTGRES_USER"] = pg.Username,
            ["POSTGRES_PASSWORD"] = pg.Password,
            ["NOTES_PATH"] = NotesPath,
            ["DATA_PROTECTION_KEYS_PATH"] = Path.Combine(_root, "keys"),
            ["GOTENBERG_URL"] = null,
            ["MCP_ENABLED"] = McpEnabledValue,
            ["AUTO_INDEX_INTERVAL_MINUTES"] = "0",
            ["TZ"] = "UTC",
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
            // Under `dotnet test` the entry assembly is testhost; name the app after Web so MapStaticAssets finds
            // JNotes.Web.staticwebassets.endpoints.json.
            ["ASPNETCORE_APPLICATIONNAME"] = typeof(global::Program).Assembly.GetName().Name,
            ["OIDC_AUTHORITY"] = null,
            ["OIDC_CLIENT_ID"] = null,
            ["OIDC_CLIENT_SECRET"] = null,
            ["OIDC_DISPLAY_NAME"] = null,
            ["ASPNETCORE_URLS"] = null,
            ["ASPNETCORE_HTTP_PORTS"] = null,
            ["ASPNETCORE_HTTPS_PORTS"] = null,
            ["DOTNET_URLS"] = null,
        };

        _factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(host =>
        {
            host.ConfigureServices(ConfigureHostServices);
            host.ConfigureLogging(logging => logging.AddProvider(Logs));
        });
        await EnvironmentGate.WaitAsync();
        var saved = environment.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var (key, value) in environment)
            {
                Environment.SetEnvironmentVariable(key, value);
            }

            _ = _factory.Server; // builds and starts the host: migrate, setup state, reconcile
        }
        finally
        {
            // CreateBuilder() has already snapshotted the environment, so restoring it is safe now.
            foreach (var (key, value) in saved)
            {
                Environment.SetEnvironmentVariable(key, value);
            }

            EnvironmentGate.Release();
        }

        Admin = await CreateUserAsync("admin", UserRole.Admin, "admin@example.com");
        Alice = await CreateUserAsync("alice", UserRole.Member);
        Bob = await CreateUserAsync("bob", UserRole.Member);
    }

    /// <summary>Creates an account with a random password (this also flips the <c>/setup</c> gate, so no restart is needed).</summary>
    public async Task<ApiUser> CreateUserAsync(string username, UserRole role, string? email = null, string? password = null)
    {
        password ??= Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        await using var scope = Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, role, email, password);
        return new ApiUser(account.Id, username, password);
    }

    /// <summary>An account with an email and no password, as an admin pre-creates one for OIDC.</summary>
    public async Task<ApiUser> CreateOidcOnlyUserAsync()
    {
        var username = "o" + Guid.NewGuid().ToString("N")[..12];
        await using var scope = Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .CreateUserAsync(username, UserRole.Member, $"{Guid.NewGuid():N}@example.com", password: null);
        return new ApiUser(account.Id, username, "");
    }

    /// <summary>A throwaway account with a unique name.</summary>
    public Task<ApiUser> CreateThrowawayUserAsync(UserRole role = UserRole.Member, string? email = null) =>
        CreateUserAsync("t" + Guid.NewGuid().ToString("N")[..12], role, email);

    /// <summary>An in-process client with a cookie jar and no automatic redirects (so a 302 stays visible).</summary>
    public HttpClient CreateClient(params DelegatingHandler[] handlers)
    {
        // Each handler wraps the next, so the cookie jar goes last: it sits closest to the server and sees the final request.
        DelegatingHandler[] chain = [.. handlers, new CookieHandler()];
        return _factory!.CreateDefaultClient(new Uri("http://localhost/"), chain);
    }

    /// <summary>A client whose cookie jar already holds the given auth cookie (no sign-in through the form).</summary>
    public HttpClient CreateClientWithCookie(string name, string value, params DelegatingHandler[] handlers)
    {
        var jar = new CookieHandler();
        jar.Add(new Uri("http://localhost/"), new System.Net.Cookie(name, value, "/", "localhost"));
        DelegatingHandler[] chain = [.. handlers, jar];
        return _factory!.CreateDefaultClient(new Uri("http://localhost/"), chain);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync(); // ClearAllPools also clears the in-process app's pools
        }

        if (_root.Length > 0 && Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}

/// <summary>The same host with <c>MCP_ENABLED</c> unset: agent access must not exist at all.</summary>
public sealed class ApiAppFixtureMcpOff : ApiAppFixture
{
    protected override string? McpEnabledValue => null;
}

/// <summary>The same host with a tiny per-token MCP budget (3 requests, no refill within a test), so the 429 is reachable.</summary>
public sealed class ApiAppFixtureTinyMcpRateLimit : ApiAppFixture
{
    public const int Burst = 3;

    protected override void ConfigureHostServices(IServiceCollection services) =>
        services.Configure<McpRateLimitOptions>(options =>
        {
            options.WriteBurst = 10_000;
            options.Burst = Burst;
            options.RefillPerPeriod = 1;
            options.RefillPeriod = TimeSpan.FromHours(1);
        });
}

/// <summary>The same host with a tiny per-token budget for write tool calls (2, no refill within a test); the read budget stays at its default.</summary>
public sealed class ApiAppFixtureTinyMcpWriteRateLimit : ApiAppFixture
{
    public const int WriteBurst = 2;

    protected override void ConfigureHostServices(IServiceCollection services) =>
        services.Configure<McpRateLimitOptions>(options =>
        {
            options.WriteBurst = WriteBurst;
            options.WriteRefillPerPeriod = 1;
            options.WriteRefillPeriod = TimeSpan.FromHours(1);
        });
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiAppFixture>
{
    public const string Name = "Api";
}

[CollectionDefinition(Name)]
public sealed class ApiMcpOffCollection : ICollectionFixture<ApiAppFixtureMcpOff>
{
    public const string Name = "ApiMcpOff";
}

[CollectionDefinition(Name)]
public sealed class ApiMcpRateLimitCollection : ICollectionFixture<ApiAppFixtureTinyMcpRateLimit>
{
    public const string Name = "ApiMcpRateLimit";
}

[CollectionDefinition(Name)]
public sealed class ApiMcpWriteRateLimitCollection : ICollectionFixture<ApiAppFixtureTinyMcpWriteRateLimit>
{
    public const string Name = "ApiMcpWriteRateLimit";
}
