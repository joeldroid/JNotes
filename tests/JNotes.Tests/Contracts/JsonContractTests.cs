using System.Text.Json;
using JNotes.Contracts.Api;

namespace JNotes.Tests.Contracts;

public class JsonContractTests
{
    private static readonly Guid Owner = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static T RoundTrip<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.Deserialize(JsonSerializer.Serialize(value, info), info)!;

    [Fact]
    public void NoteSummary_round_trips_its_init_only_sharing_properties()
    {
        var summary = new NoteSummary(Guid.NewGuid(), "Title", ["a", "b"], DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow)
        {
            OwnerUserId = Owner,
            SharedWithMe = new SharedNoteInfo(Owner, "Olivia Owner", NoteSharePermission.Edit),
            OutgoingShareCount = 3,
        };

        var back = RoundTrip<IReadOnlyList<NoteSummary>>([summary], JNotesJsonContext.Default.IReadOnlyListNoteSummary).Single();

        Assert.Equal(summary.Id, back.Id);
        Assert.Equal(["a", "b"], back.Tags);
        Assert.Equal(summary.UpdatedAt, back.UpdatedAt);
        Assert.Equal(Owner, back.OwnerUserId);
        Assert.Equal(summary.SharedWithMe, back.SharedWithMe);
        Assert.Equal(3, back.OutgoingShareCount);
    }

    [Fact]
    public void Note_round_trips_including_its_required_members()
    {
        var note = new Note
        {
            Id = Guid.NewGuid(),
            Title = "T",
            Tags = ["x"],
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-2),
            UpdatedAt = DateTimeOffset.UtcNow,
            Body = "# body",
        };

        var back = RoundTrip(note, JNotesJsonContext.Default.Note);

        Assert.Equal(note.Id, back.Id);
        Assert.Equal("T", back.Title);
        Assert.Equal(["x"], back.Tags);
        Assert.Equal(note.CreatedAt, back.CreatedAt);
        Assert.Equal(note.UpdatedAt, back.UpdatedAt);
        Assert.Equal("# body", back.Body);
    }

    [Fact]
    public void NoteWithAccess_recomputes_IsOwner_and_CanEditBody_and_writes_enums_as_names()
    {
        var note = new Note { Id = Guid.NewGuid(), Title = "T", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Body = "" };
        var value = new NoteWithAccess(note, new NoteAccess(NoteAccessLevel.Read, Owner, "Olivia"));

        var json = JsonSerializer.Serialize(value, JNotesJsonContext.Default.NoteWithAccess);
        var back = JsonSerializer.Deserialize(json, JNotesJsonContext.Default.NoteWithAccess)!;

        Assert.Contains("\"level\":\"Read\"", json);
        Assert.Equal(NoteAccessLevel.Read, back.Access.Level);
        Assert.False(back.Access.IsOwner);
        Assert.False(back.Access.CanEditBody);
        Assert.Equal("Olivia", back.Access.OwnerDisplayName);
    }

    [Fact]
    public void Requests_use_camel_case_and_string_enums()
    {
        var note = new Note { Id = Guid.NewGuid(), Title = "T", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, Body = "b" };
        var json = JsonSerializer.Serialize(new AutosaveNoteRequest(note, NoteSaveScope.ContentOnly), JNotesJsonContext.Default.AutosaveNoteRequest);

        Assert.Contains("\"scope\":\"ContentOnly\"", json);
        Assert.Contains("\"note\":{", json);

        var share = JsonSerializer.Serialize(new SetShareRequest(NoteSharePermission.Edit), JNotesJsonContext.Default.SetShareRequest);
        Assert.Equal("{\"permission\":\"Edit\"}", share);
    }

    [Fact]
    public void ApiProblem_reads_a_ProblemDetails_body_with_a_code_extension()
    {
        const string json = """{"type":"about:blank","title":"Not Found","status":404,"detail":"nope","code":"note_not_found"}""";

        var problem = JsonSerializer.Deserialize(json, JNotesJsonContext.Default.ApiProblem)!;

        Assert.Equal(404, problem.Status);
        Assert.Equal("nope", problem.Detail);
        Assert.Equal(ApiErrorCodes.NoteNotFound, problem.Code);
    }

    [Fact]
    public void An_explicit_null_for_non_nullable_Note_members_deserializes_as_null()
    {
        var id = Guid.NewGuid();
        var json = $$"""{"note":{"id":"{{id}}","title":null,"tags":null,"createdAt":"2020-01-01T00:00:00Z","updatedAt":"2020-01-01T00:00:00Z","body":null},"scope":"ContentOnly"}""";

        var request = JsonSerializer.Deserialize(json, JNotesJsonContext.Default.AutosaveNoteRequest)!;

        // Why PUT /api/notes/{id} validates these itself: nullable annotations aren't enforced by System.Text.Json.
        Assert.Null(request.Note.Title);
        Assert.Null(request.Note.Tags);
        Assert.Null(request.Note.Body);
    }

    [Fact]
    public void An_undefined_numeric_scope_deserializes_to_an_undefined_enum_value()
    {
        var id = Guid.NewGuid();
        var json = $$"""{"note":{"id":"{{id}}","title":"t","tags":[],"createdAt":"2020-01-01T00:00:00Z","updatedAt":"2020-01-01T00:00:00Z","body":"b"},"scope":99}""";

        var request = JsonSerializer.Deserialize(json, JNotesJsonContext.Default.AutosaveNoteRequest)!;

        Assert.False(Enum.IsDefined(request.Scope));
    }

    [Fact]
    public void The_theme_request_and_MyAccount_round_trip_with_the_theme_as_a_name()
    {
        var request = JsonSerializer.Serialize(new SetThemeRequest(ThemePreference.Dark), JNotesJsonContext.Default.SetThemeRequest);
        Assert.Equal("{\"theme\":\"Dark\"}", request);
        Assert.Equal(ThemePreference.Dark, JsonSerializer.Deserialize(request, JNotesJsonContext.Default.SetThemeRequest)!.Theme);

        var me = new MyAccount(Owner, "olivia", "Olivia", null, null, false, true, "Olivia", "OL", false, ThemePreference.Light);

        Assert.Equal(me, RoundTrip(me, JNotesJsonContext.Default.MyAccount));
    }

    [Fact]
    public void The_access_token_dtos_round_trip_with_the_scope_as_a_name()
    {
        var info = new ApiTokenInfo(Guid.NewGuid(), "Claude Code", ApiTokenScope.ReadWrite, DateTimeOffset.UtcNow.AddDays(-1), null, DateTimeOffset.UtcNow.AddDays(30));

        var request = JsonSerializer.Serialize(new CreateApiTokenRequest("laptop", ApiTokenScope.Read, null, "pw"), JNotesJsonContext.Default.CreateApiTokenRequest);
        Assert.Equal("{\"name\":\"laptop\",\"scope\":\"Read\",\"expiresInDays\":null,\"currentPassword\":\"pw\"}", request);
        Assert.Equal(new CreateApiTokenRequest("laptop", ApiTokenScope.Read, null, "pw"), JsonSerializer.Deserialize(request, JNotesJsonContext.Default.CreateApiTokenRequest));

        var created = new CreatedApiToken(info, "jnt_secret");
        Assert.Equal(created, RoundTrip(created, JNotesJsonContext.Default.CreatedApiToken));

        var list = RoundTrip<IReadOnlyList<ApiTokenInfo>>([info], JNotesJsonContext.Default.IReadOnlyListApiTokenInfo);
        Assert.Equal(info, Assert.Single(list));
    }

    [Fact]
    public void The_session_carries_the_mcp_flag()
    {
        var session = new SessionInfo(true, Owner, "olivia", "Member", "token", "UTC", false, true);

        Assert.True(RoundTrip(session, JNotesJsonContext.Default.SessionInfo).McpEnabled);
        Assert.Contains("\"mcpEnabled\":true", JsonSerializer.Serialize(session, JNotesJsonContext.Default.SessionInfo));
    }

    [Fact]
    public void The_administration_requests_round_trip()
    {
        var passwordAuth = new SetPasswordAuthRequest(true);
        Assert.Equal(passwordAuth, RoundTrip(passwordAuth, JNotesJsonContext.Default.SetPasswordAuthRequest));

        var interval = new SetImageCleanupIntervalRequest(14);
        Assert.Equal(interval, RoundTrip(interval, JNotesJsonContext.Default.SetImageCleanupIntervalRequest));

        var create = new CreateUserRequest("olivia", true, "olivia@example.com", "password123");
        Assert.Equal(create, RoundTrip(create, JNotesJsonContext.Default.CreateUserRequest));

        var reset = new ResetPasswordRequest("password123");
        Assert.Equal(reset, RoundTrip(reset, JNotesJsonContext.Default.ResetPasswordRequest));
    }

    [Fact]
    public void The_administration_models_round_trip()
    {
        var overview = new AdminOverview(true, true, "https://id.example.com", "/data/notes", 3, 15, 7, DateTimeOffset.UtcNow);
        Assert.Equal(overview, RoundTrip(overview, JNotesJsonContext.Default.AdminOverview));

        var user = new AdminUser(Owner, "olivia", "Olivia", "Owner", "olivia@example.com", true, true, false, DateTimeOffset.UtcNow);
        Assert.Equal(user, RoundTrip(user, JNotesJsonContext.Default.AdminUser));
        Assert.Equal(user, Assert.Single(RoundTrip<IReadOnlyList<AdminUser>>([user], JNotesJsonContext.Default.IReadOnlyListAdminUser)));
        Assert.Equal(user, Assert.Single(RoundTrip<List<AdminUser>>([user], JNotesJsonContext.Default.ListAdminUser)));

        var rescan = new AdminRescanResult(1, 2, 3, ["broken.md: bad front matter"], 4);
        var rescanned = RoundTrip(rescan, JNotesJsonContext.Default.AdminRescanResult);
        Assert.Equal((1, 2, 3, 4), (rescanned.Added, rescanned.Updated, rescanned.Removed, rescanned.IndexedNoteCount));
        Assert.Equal(rescan.Errors, rescanned.Errors);

        var cleanup = new AdminImageCleanupResult(2, 0, 5, 1234, 1, DateTimeOffset.UtcNow);
        Assert.Equal(cleanup, RoundTrip(cleanup, JNotesJsonContext.Default.AdminImageCleanupResult));
    }
}
