using JNotes.Core;
using JNotes.Core.Agents;
using JNotes.Core.Data;
using JNotes.Core.Export;
using JNotes.Core.Indexing;
using JNotes.Core.Notes;
using JNotes.Core.Serialization;
using JNotes.Core.Sharing;
using JNotes.Core.Storage;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using JNotes.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Tests.Integration;

/// <summary>
/// Wires up the real <c>AddJNotesCore</c> DI graph against a temp folder, and a real PostgreSQL
/// database created and dropped per test class (see <see cref="TestPostgresDatabase"/>) — not EF
/// Core's in-memory provider, so real PostgreSQL behaviour, the ICU collation, the filtered unique
/// indexes and the migration itself are exercised. Seeds two users (<see cref="UserAId"/>,
/// <see cref="UserBId"/>) so tests can verify per-user scoping; <see cref="ActAsUserA"/>/
/// <see cref="ActAsUserB"/> switch which one <see cref="NoteService"/> (implicit-current-user)
/// acts as — <c>INoteFileStore</c>/<c>INoteIndexReconciler</c> take explicit userIds instead, so
/// tests exercising those pass <see cref="UserAId"/>/<see cref="UserBId"/> directly.
/// </summary>
internal sealed class CoreServicesFixture : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly string _rootDir;
    private readonly TestPostgresDatabase _database;
    private readonly TestCurrentUserContext _currentUserContext;

    private CoreServicesFixture(
        ServiceProvider provider,
        IServiceScope scope,
        string rootDir,
        string notesFolder,
        TestPostgresDatabase database,
        TestCurrentUserContext currentUserContext,
        Guid userAId,
        Guid userBId,
        RecordingPdfRenderer pdfRenderer,
        TestTimeProvider clock)
    {
        _provider = provider;
        _scope = scope;
        _rootDir = rootDir;
        NotesFolder = notesFolder;
        _database = database;
        _currentUserContext = currentUserContext;
        UserAId = userAId;
        UserBId = userBId;
        PdfRenderer = pdfRenderer;
        Clock = clock;
    }

    public string NotesFolder { get; }

    /// <summary>The scope every service above resolves from — for tests that need one the fixture doesn't expose directly.</summary>
    public IServiceScope Scope => _scope;

    public Guid UserAId { get; }

    public Guid UserBId { get; }

    /// <summary>Stands in for Gotenberg; <see cref="INoteExportService"/> renders through it.</summary>
    public RecordingPdfRenderer PdfRenderer { get; }

    /// <summary>The clock services read (a <c>TimeProvider</c> registered after <c>AddJNotesCore</c>, so it wins over its <c>TryAdd</c>).</summary>
    public TestTimeProvider Clock { get; }

    public INoteExportService NoteExportService => _scope.ServiceProvider.GetRequiredService<INoteExportService>();

    public INoteService NoteService => _scope.ServiceProvider.GetRequiredService<INoteService>();

    public INoteIndexReconciler Reconciler => _scope.ServiceProvider.GetRequiredService<INoteIndexReconciler>();

    public IAllUsersIndexReconciler AllUsersReconciler => _scope.ServiceProvider.GetRequiredService<IAllUsersIndexReconciler>();

    public INoteFileStore FileStore => _scope.ServiceProvider.GetRequiredService<INoteFileStore>();

    public INoteMarkdownSerializer Serializer => _scope.ServiceProvider.GetRequiredService<INoteMarkdownSerializer>();

    public IUserRepository UserRepository => _scope.ServiceProvider.GetRequiredService<IUserRepository>();

    public INoteIndexRepository IndexRepository => _scope.ServiceProvider.GetRequiredService<INoteIndexRepository>();

    public IAccountService Account => _scope.ServiceProvider.GetRequiredService<IAccountService>();

    /// <summary>The agent (MCP) writes of the acting user.</summary>
    public IAgentNoteService AgentNotes => _scope.ServiceProvider.GetRequiredService<IAgentNoteService>();

    public INoteSharingService NoteSharing => _scope.ServiceProvider.GetRequiredService<INoteSharingService>();

    public INoteShareRepository ShareRepository => _scope.ServiceProvider.GetRequiredService<INoteShareRepository>();

    /// <summary>The caller's own access tokens (acts as whoever <see cref="ActAs"/> last selected).</summary>
    public IApiTokenService ApiTokens => _scope.ServiceProvider.GetRequiredService<IApiTokenService>();

    public IApiTokenAuthenticator ApiTokenAuthenticator => _scope.ServiceProvider.GetRequiredService<IApiTokenAuthenticator>();

    public IApiTokenRepository ApiTokenRepository => _scope.ServiceProvider.GetRequiredService<IApiTokenRepository>();

    public IDbContextFactory<JNotesDbContext> DbContextFactory => _scope.ServiceProvider.GetRequiredService<IDbContextFactory<JNotesDbContext>>();

    public IUserManagementService UserManagement => _scope.ServiceProvider.GetRequiredService<IUserManagementService>();

    /// <summary>Sets when the acting user "last signed in" (<see cref="ICurrentUserContext.AuthenticatedAt"/>).</summary>
    public void SetAuthenticatedAt(DateTimeOffset? authenticatedAt) => _currentUserContext.AuthenticatedAt = authenticatedAt;

    public void ActAsUserA() => _currentUserContext.UserId = UserAId;

    public void ActAsUserB() => _currentUserContext.UserId = UserBId;

    /// <summary>Acts as <paramref name="userId"/> — for users beyond A and B (see <see cref="CreateUserAsync"/>).</summary>
    public void ActAs(Guid userId) => _currentUserContext.UserId = userId;

    /// <summary>Creates an extra account (password "password123") and returns its id.</summary>
    public async Task<Guid> CreateUserAsync(string username, UserRole role = UserRole.Member) =>
        (await UserRepository.CreateUserAsync(username, role, email: null, password: "password123")).Id;

    public static async Task<CoreServicesFixture> CreateAsync()
    {
        var rootDir = Path.Combine(Path.GetTempPath(), "jnotes-tests-" + Guid.NewGuid());
        var notesFolder = Path.Combine(rootDir, "notes");
        var database = await TestPostgresDatabase.CreateAsync();

        var currentUserContext = new TestCurrentUserContext();

        var services = new ServiceCollection();
        // AddJNotesCore resolves ILogger<T> for a couple of services (e.g. AppTimeZoneProvider,
        // AllUsersIndexReconciler) — a plain ServiceCollection has no logging provider registered
        // by default the way a real host (Program.cs) does, so this is needed for those to resolve.
        services.AddLogging();
        services.AddJNotesCore(new ConfigurationBuilder().Build());
        services.Configure<JNotesOptions>(o =>
        {
            o.NotesFolderPath = notesFolder;
            o.PostgresConnectionString = database.ConnectionString;
        });
        // AddJNotesCore deliberately doesn't register this (see its doc comment) — normally
        // JNotes.Web does, backed by a cookie; here a simple mutable stub stands in.
        services.AddSingleton<ICurrentUserContext>(currentUserContext);
        // PDF export: enabled, but rendered by a recording stub instead of Gotenberg (the last IPdfRenderer
        // registration wins over AddJNotesCore's typed HttpClient), with stub assets instead of Web's wwwroot.
        services.Configure<PdfExportOptions>(o => o.GotenbergUrl = "http://gotenberg.test:3000");
        var pdfRenderer = new RecordingPdfRenderer();
        services.AddSingleton<IPdfRenderer>(pdfRenderer);
        services.AddSingleton<IPdfExportAssetSource, StubPdfExportAssetSource>();
        // A movable clock in place of TimeProvider.System, so time-dependent rules (e.g. the recent-sign-in window) can be crossed without waiting.
        var clock = new TestTimeProvider();
        services.AddSingleton<TimeProvider>(clock);

        var provider = services.BuildServiceProvider();
        await provider.MigrateJNotesDatabaseAsync();

        var scope = provider.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var userA = await userRepository.CreateUserAsync("user-a", UserRole.Member, email: null, password: "password123");
        var userB = await userRepository.CreateUserAsync("user-b", UserRole.Member, email: null, password: "password123");
        currentUserContext.UserId = userA.Id; // default to acting as user A

        return new CoreServicesFixture(provider, scope, rootDir, notesFolder, database, currentUserContext, userA.Id, userB.Id, pdfRenderer, clock);
    }

    public async ValueTask DisposeAsync()
    {
        _scope.Dispose();
        await _provider.DisposeAsync();
        await _database.DisposeAsync();

        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }
}
