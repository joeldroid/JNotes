using JNotes.Core.Indexing;
using JNotes.Core.Notes;
using JNotes.Core.Serialization;
using JNotes.Core.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Tests.Integration;

/// <summary>
/// The agent (MCP) writes against a real notes folder and real PostgreSQL index: each operation, the owner-only rule, the
/// canonical-format refusal, the compare-and-swap retries and the timestamp precision. User A is the acting user unless a test switches.
/// </summary>
public class AgentNoteServiceTests : IAsyncLifetime
{
    private CoreServicesFixture _fixture = null!;

    public async Task InitializeAsync() => _fixture = await CoreServicesFixture.CreateAsync();

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private IAgentNoteService Agent => _fixture.AgentNotes;

    private INoteService Notes => _fixture.NoteService;

    private string PathOf(Guid ownerId, Guid noteId) => Path.Combine(_fixture.NotesFolder, ownerId.ToString(), $"{noteId}.md");

    private async Task<Note> CreateNoteAsync(string title = "Original", string body = "original body", params string[] tags) =>
        await Notes.CreateAsync(title, tags, body);

    private async Task<IReadOnlyList<NoteSummary>> SearchAsync(string? text = null, string? tag = null) =>
        await Notes.ListAsync(new NoteSearchQuery(text, tag));

    private async Task<NoteSummary> IndexRowAsync(Guid id) => Assert.Single(await Notes.ListAsync(new NoteSearchQuery()), n => n.Id == id);

    // ---- create ----

    [Fact]
    public async Task Create_writes_a_canonical_file_and_an_index_row_with_tags_normalised_like_the_editors()
    {
        var result = await Agent.CreateAsync("  Spaced title  ", ["Work, home", "work", "  ", " Home/Garden "], "line one\r\nline two\r\n");

        var note = result.Note;
        Assert.True(result.Changed);
        Assert.Equal("Spaced title", note.Title);
        Assert.Equal(["Work", "home", "Home/Garden"], note.Tags); // split on commas, trimmed, "work" is a case-insensitive duplicate
        Assert.Equal("line one\nline two\n", note.Body);
        var raw = await File.ReadAllTextAsync(PathOf(_fixture.UserAId, note.Id));
        Assert.True(CanonicalNoteFormat.IsCanonical(raw));
        var row = await IndexRowAsync(note.Id);
        Assert.Equal("Spaced title", row.Title);
        Assert.Equal(note.Tags, row.Tags);
    }

    [Fact]
    public async Task Create_drops_leading_newlines_so_the_file_stays_canonical_and_allows_an_empty_body()
    {
        var withLead = await Agent.CreateAsync("Lead", [], "\n\nbody");
        var empty = await Agent.CreateAsync("Empty", [], "");

        Assert.Equal("body", withLead.Note.Body);
        Assert.True(CanonicalNoteFormat.IsCanonical(await File.ReadAllTextAsync(PathOf(_fixture.UserAId, withLead.Note.Id))));
        Assert.True(CanonicalNoteFormat.IsCanonical(await File.ReadAllTextAsync(PathOf(_fixture.UserAId, empty.Note.Id))));
    }

    [Fact]
    public async Task Create_is_in_the_acting_users_own_folder()
    {
        _fixture.ActAsUserB();

        var note = (await Agent.CreateAsync("Bob's", [], "x")).Note;

        Assert.True(File.Exists(PathOf(_fixture.UserBId, note.Id)));
        Assert.False(File.Exists(PathOf(_fixture.UserAId, note.Id)));
    }

    // ---- add_tags / remove_tags ----

    [Fact]
    public async Task AddTags_changes_only_the_tags_moves_UpdatedAt_and_search_sees_them_at_once()
    {
        var note = await CreateNoteAsync("Keep my title", "keep my body", "existing");
        await Task.Delay(5);

        var result = await Agent.AddTagsAsync(note.Id, ["new-tag, other", "EXISTING", "Existing"]);

        Assert.True(result.Changed);
        Assert.Equal(["existing", "new-tag", "other"], result.Note.Tags); // case-insensitive duplicates skipped, spelling kept
        Assert.True(result.Note.UpdatedAt > note.UpdatedAt);
        var stored = await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id);
        Assert.Equal("Keep my title", stored.Title);
        Assert.Equal("keep my body", stored.Body);
        Assert.Equal(note.CreatedAt, stored.CreatedAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(result.Note.Tags, stored.Tags);
        var byTag = Assert.Single(await SearchAsync(tag: "new-tag"));
        Assert.Equal(note.Id, byTag.Id);
        Assert.Contains(note.Id, (await SearchAsync(text: "other")).Select(n => n.Id));
        Assert.Contains("new-tag", await Notes.GetDistinctTagsAsync());
    }

    [Fact]
    public async Task AddTags_is_idempotent_and_does_not_rewrite_the_file()
    {
        var note = await CreateNoteAsync(tags: ["a", "b"]);
        var path = PathOf(_fixture.UserAId, note.Id);
        var before = await File.ReadAllBytesAsync(path);
        var mtime = File.GetLastWriteTimeUtc(path);

        var again = await Agent.AddTagsAsync(note.Id, ["A", "b, a"]);

        Assert.False(again.Changed);
        Assert.Equal(["a", "b"], again.Note.Tags);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(mtime, File.GetLastWriteTimeUtc(path));
        var first = await Agent.AddTagsAsync(note.Id, ["c"]);
        var second = await Agent.AddTagsAsync(note.Id, ["c"]);
        Assert.True(first.Changed);
        Assert.False(second.Changed);
        Assert.Equal(first.Note.UpdatedAt, second.Note.UpdatedAt);
    }

    [Fact]
    public async Task RemoveTags_removes_by_exact_spelling_and_is_idempotent()
    {
        var note = await CreateNoteAsync(tags: ["Work", "work", "home"]);

        var removed = await Agent.RemoveTagsAsync(note.Id, ["work"]);
        var again = await Agent.RemoveTagsAsync(note.Id, ["work", "absent"]);

        Assert.True(removed.Changed);
        Assert.Equal(["Work", "home"], removed.Note.Tags); // "Work" is a different tag from "work"
        Assert.False(again.Changed);
        Assert.Equal(["Work", "home"], again.Note.Tags);
        Assert.Equal(["Work", "home"], (await IndexRowAsync(note.Id)).Tags);
        Assert.Empty(await SearchAsync(tag: "work"));
    }

    [Fact]
    public async Task RemoveTags_can_remove_the_last_tag_and_the_note_becomes_untagged()
    {
        var note = await CreateNoteAsync(tags: ["only"]);

        var result = await Agent.RemoveTagsAsync(note.Id, ["only"]);

        Assert.Empty(result.Note.Tags);
        Assert.Contains(note.Id, TagTree.UntaggedNotes(await Notes.ListAsync(new NoteSearchQuery())).Select(n => n.Id));
    }

    // ---- set_title ----

    [Fact]
    public async Task SetTitle_changes_the_title_in_the_file_and_the_index_and_nothing_else()
    {
        var note = await CreateNoteAsync("Old title", "the body", "t");

        var result = await Agent.SetTitleAsync(note.Id, "  New title ");
        var same = await Agent.SetTitleAsync(note.Id, "New title");

        Assert.True(result.Changed);
        Assert.False(same.Changed);
        var stored = await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id);
        Assert.Equal("New title", stored.Title);
        Assert.Equal("the body", stored.Body);
        Assert.Equal(["t"], stored.Tags);
        Assert.Equal("New title", (await IndexRowAsync(note.Id)).Title);
        Assert.Single(await SearchAsync(text: "New title"));
        Assert.Empty(await SearchAsync(text: "Old title"));
    }

    // ---- append_to_note ----

    [Theory]
    [InlineData("", "added", "added\n")]
    [InlineData("first", "added", "first\n\nadded\n")]
    [InlineData("first\n", "added", "first\n\nadded\n")]
    [InlineData("first\n\n", "added\n\n", "first\n\nadded\n")]
    public async Task Append_adds_a_paragraph_and_keeps_the_existing_text_untouched(string existing, string text, string expected)
    {
        var note = await CreateNoteAsync("T", existing, "tag");
        await Task.Delay(5);

        var result = await Agent.AppendAsync(note.Id, text);

        Assert.True(result.Changed);
        Assert.Equal(expected, result.Note.Body);
        Assert.True(result.Note.UpdatedAt > note.UpdatedAt);
        var stored = await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id);
        Assert.Equal(expected, stored.Body);
        Assert.Equal("T", stored.Title);
        Assert.Equal(["tag"], stored.Tags);
        Assert.True(CanonicalNoteFormat.IsCanonical(await File.ReadAllTextAsync(PathOf(_fixture.UserAId, note.Id))));
    }

    [Fact]
    public async Task Append_reaches_search_and_list_order_at_once_and_twice_appends_twice()
    {
        var older = await CreateNoteAsync("Older", "x", "t");
        await Task.Delay(10);
        var newer = await CreateNoteAsync("Newer", "y", "t");
        await Task.Delay(10);

        await Agent.AppendAsync(older.Id, "needle-one");
        await Agent.AppendAsync(older.Id, "needle-two");

        Assert.Equal(older.Id, Assert.Single(await SearchAsync(text: "needle-one")).Id);
        var listed = (await Notes.ListAsync(new NoteSearchQuery())).Select(n => n.Id).ToList();
        Assert.Equal([older.Id, newer.Id], listed); // the edited note rose
        Assert.Equal("x\n\nneedle-one\n\nneedle-two\n", (await _fixture.FileStore.ReadAsync(_fixture.UserAId, older.Id)).Body);
        Assert.Equal((await _fixture.FileStore.ReadAsync(_fixture.UserAId, older.Id)).UpdatedAt, (await IndexRowAsync(older.Id)).UpdatedAt);
    }

    [Fact]
    public async Task Append_normalises_line_endings_so_the_file_stays_canonical()
    {
        var note = await CreateNoteAsync("T", "x");

        await Agent.AppendAsync(note.Id, "a\r\nb\rc");

        var raw = await File.ReadAllTextAsync(PathOf(_fixture.UserAId, note.Id));
        Assert.DoesNotContain('\r', raw);
        Assert.True(CanonicalNoteFormat.IsCanonical(raw));
        await Agent.AppendAsync(note.Id, "second append still allowed"); // would be refused had the file become non-canonical
    }

    // ---- replace_note_body ----

    [Fact]
    public async Task ReplaceBody_with_the_current_UpdatedAt_replaces_the_body_and_moves_UpdatedAt()
    {
        var note = await CreateNoteAsync("T", "old body", "t");
        await Task.Delay(5);

        var result = await Agent.ReplaceBodyAsync(note.Id, "new body", note.UpdatedAt);

        Assert.True(result.Changed);
        Assert.Equal("new body", (await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id)).Body);
        Assert.True(result.Note.UpdatedAt > note.UpdatedAt);
        Assert.Single(await SearchAsync(text: "new body"));
        Assert.Empty(await SearchAsync(text: "old body"));
        // The new UpdatedAt is what the next replace needs; the old one is stale now.
        await Agent.ReplaceBodyAsync(note.Id, "third body", result.Note.UpdatedAt);
        await Assert.ThrowsAsync<AgentNoteConflictException>(() => Agent.ReplaceBodyAsync(note.Id, "fourth", note.UpdatedAt));
    }

    [Fact]
    public async Task ReplaceBody_with_a_stale_UpdatedAt_conflicts_and_leaves_the_file_byte_identical()
    {
        var note = await CreateNoteAsync("T", "body");
        await Task.Delay(5);
        var edited = await Agent.AddTagsAsync(note.Id, ["changed-meanwhile"]); // someone changed the note after the agent read it
        var path = PathOf(_fixture.UserAId, note.Id);
        var before = await File.ReadAllBytesAsync(path);

        var conflict = await Assert.ThrowsAsync<AgentNoteConflictException>(() => Agent.ReplaceBodyAsync(note.Id, "overwrite", note.UpdatedAt));

        Assert.Equal("The note changed since you read it; read it again.", conflict.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(edited.Note.UpdatedAt, (await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id)).UpdatedAt);
    }

    [Fact]
    public async Task ReplaceBody_refuses_a_note_too_long_to_have_been_read_whole()
    {
        var longest = await CreateNoteAsync("At the cap", new string('a', AgentNoteLimits.MaxBodyLength));
        var tooLong = await CreateNoteAsync("Over the cap", new string('a', AgentNoteLimits.MaxBodyLength + 1));
        var before = await File.ReadAllTextAsync(PathOf(_fixture.UserAId, tooLong.Id));

        await Assert.ThrowsAsync<AgentNoteValidationException>(() => Agent.ReplaceBodyAsync(tooLong.Id, "short", tooLong.UpdatedAt));

        Assert.Equal(before, await File.ReadAllTextAsync(PathOf(_fixture.UserAId, tooLong.Id)));
        Assert.True((await Agent.ReplaceBodyAsync(longest.Id, "short", longest.UpdatedAt)).Changed);
        Assert.True((await Agent.AppendAsync(tooLong.Id, "appending is still fine")).Changed);
    }

    [Fact]
    public async Task ReplaceBody_refuses_an_empty_body_and_a_replacement_equal_to_the_current_body_is_a_no_op()
    {
        var note = await CreateNoteAsync("T", "same");

        await Assert.ThrowsAsync<AgentNoteValidationException>(() => Agent.ReplaceBodyAsync(note.Id, "  \n ", note.UpdatedAt));
        var noOp = await Agent.ReplaceBodyAsync(note.Id, "same", note.UpdatedAt);

        Assert.False(noOp.Changed);
        Assert.Equal(note.UpdatedAt, (await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id)).UpdatedAt, TimeSpan.FromMilliseconds(1));
    }

    // ---- timestamp precision ----

    [Fact]
    public async Task A_modification_stamps_UpdatedAt_at_the_indexs_resolution_even_on_a_clock_with_sub_microsecond_ticks()
    {
        // Linux clocks tick in 100 ns; PostgreSQL timestamptz keeps microseconds. Pin a clock with 7 extra ticks so this fails on
        // every OS: without rounding, the file and the index would disagree and an expectedUpdatedAt read from one could never match the other.
        var at = new DateTimeOffset(2030, 12, 7, 9, 49, 5, TimeSpan.Zero).AddTicks(1234567);
        Assert.NotEqual(0, at.Ticks % 10);
        var note = await CreateNoteAsync("T", "body");
        _fixture.Clock.Freeze(at);

        var result = await Agent.AddTagsAsync(note.Id, ["x"]);

        Assert.Equal(0, result.Note.UpdatedAt.Ticks % 10);
        Assert.Equal(result.Note.UpdatedAt, (await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id)).UpdatedAt);
        Assert.Equal(result.Note.UpdatedAt, (await IndexRowAsync(note.Id)).UpdatedAt);
        // ...and the value read from the index is accepted by a replace.
        var viaIndex = (await IndexRowAsync(note.Id)).UpdatedAt;
        Assert.True((await Agent.ReplaceBodyAsync(note.Id, "replaced", viaIndex)).Changed);
    }

    [Fact]
    public async Task ReplaceBody_compares_at_the_index_resolution_on_both_sides()
    {
        // A file written with a full 100 ns tick count (as the editor does) and an expected value cut to microseconds (as the index
        // returns it), and the other way round, must both match.
        var exact = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(7654321);
        Assert.NotEqual(0, exact.Ticks % 10);
        var rounded = IndexTimestamp.ToIndexResolution(exact);
        var note = new Note { Id = Guid.NewGuid(), Title = "Precise", Tags = [], CreatedAt = exact, UpdatedAt = exact, Body = "b" };
        await _fixture.FileStore.WriteAsync(_fixture.UserAId, note);
        var rawBefore = await File.ReadAllTextAsync(PathOf(_fixture.UserAId, note.Id));
        Assert.Equal(exact.Ticks, _fixture.Serializer.Deserialize(rawBefore).UpdatedAt.Ticks); // the file really holds the 100 ns value

        var byIndexValue = await Agent.ReplaceBodyAsync(note.Id, "first", rounded);
        var current = byIndexValue.Note.UpdatedAt;
        var byExactValue = await Agent.ReplaceBodyAsync(note.Id, "second", current.AddTicks(7)); // sub-microsecond noise on the expected side

        Assert.True(byIndexValue.Changed);
        Assert.True(byExactValue.Changed);
        await Assert.ThrowsAsync<AgentNoteConflictException>(() => Agent.ReplaceBodyAsync(note.Id, "third", current)); // the real value moved on
    }

    [Fact]
    public async Task ReplaceBody_accepts_the_updatedAt_the_index_returns_for_a_file_stamped_with_100_ns_ticks()
    {
        // The agent learns updatedAt from the index (PostgreSQL keeps microseconds) while the file may hold 100 ns ticks (a Linux clock).
        // Writing such a file and indexing it makes this run the same on macOS, whose clock is microsecond-aligned.
        var exact = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(7654329);
        Assert.NotEqual(0, exact.Ticks % 10);
        var note = new Note { Id = Guid.NewGuid(), Title = "Via the index", Tags = [], CreatedAt = exact, UpdatedAt = exact, Body = "b" };
        await _fixture.FileStore.WriteAsync(_fixture.UserAId, note);
        await _fixture.Reconciler.RescanAsync(_fixture.UserAId);
        var fromIndex = (await IndexRowAsync(note.Id)).UpdatedAt;

        var result = await Agent.ReplaceBodyAsync(note.Id, "replaced", fromIndex);

        Assert.True(result.Changed);
        Assert.Equal("replaced", (await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id)).Body);
    }

    [Fact]
    public async Task UpdatedAt_always_moves_forward_even_when_the_clock_stands_still()
    {
        var note = await CreateNoteAsync("T", "body");
        _fixture.Clock.Freeze(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero)); // earlier than the note's own stamp

        var first = await Agent.AddTagsAsync(note.Id, ["a"]);
        var second = await Agent.AddTagsAsync(note.Id, ["b"]);

        Assert.True(first.Note.UpdatedAt > note.UpdatedAt);
        Assert.True(second.Note.UpdatedAt > first.Note.UpdatedAt);
        await Assert.ThrowsAsync<AgentNoteConflictException>(() => Agent.ReplaceBodyAsync(note.Id, "x", first.Note.UpdatedAt));
    }

    // ---- who may write ----

    [Fact]
    public async Task A_trashed_foreign_shared_or_unknown_note_is_not_found_for_every_operation()
    {
        var trashed = await CreateNoteAsync("Trashed", "body");
        await Notes.TrashAsync(trashed.Id);
        _fixture.ActAsUserB();
        var bobs = await CreateNoteAsync("Bob's", "bob body", "t");
        var bobsPath = PathOf(_fixture.UserBId, bobs.Id);
        var bobsBefore = await File.ReadAllBytesAsync(bobsPath);
        _fixture.ActAsUserA();
        var shared = await CreateNoteAsync("Shared with edit", "shared body", "t");
        await _fixture.NoteSharing.ShareAsync(shared.Id, _fixture.UserBId, NoteSharePermission.Edit);
        var sharedPath = PathOf(_fixture.UserAId, shared.Id);
        var sharedBefore = await File.ReadAllBytesAsync(sharedPath);

        // A foreign id (B's note, acting as A) and a trashed and an unknown one:
        foreach (var id in new[] { trashed.Id, bobs.Id, Guid.NewGuid() })
        {
            await AssertAllOperationsNotFoundAsync(id);
        }

        // B holds Edit permission on A's note: still not writable through the agent service.
        _fixture.ActAsUserB();
        await AssertAllOperationsNotFoundAsync(shared.Id);
        // ...while B can still edit it the ordinary way.
        Assert.Equal("shared body", (await Notes.GetAsync(shared.Id)).Body);

        Assert.Equal(sharedBefore, await File.ReadAllBytesAsync(sharedPath));
        Assert.Equal(bobsBefore, await File.ReadAllBytesAsync(bobsPath));
        Assert.False(File.Exists(PathOf(_fixture.UserAId, trashed.Id)));
        Assert.False(File.Exists(PathOf(_fixture.UserBId, shared.Id)));
    }

    private async Task AssertAllOperationsNotFoundAsync(Guid id)
    {
        var when = DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<NoteNotFoundException>(() => Agent.AddTagsAsync(id, ["x"]));
        await Assert.ThrowsAsync<NoteNotFoundException>(() => Agent.RemoveTagsAsync(id, ["x"]));
        await Assert.ThrowsAsync<NoteNotFoundException>(() => Agent.SetTitleAsync(id, "x"));
        await Assert.ThrowsAsync<NoteNotFoundException>(() => Agent.AppendAsync(id, "x"));
        await Assert.ThrowsAsync<NoteNotFoundException>(() => Agent.ReplaceBodyAsync(id, "x", when));
    }

    // ---- canonical format ----

    private static string CrLf(string raw) => raw.Replace("\n", "\r\n", StringComparison.Ordinal);

    private static string ExtraKey(string raw) => raw.Replace("---\n", "---\naliases: [x]\n", StringComparison.Ordinal);

    private static string LeadingBlank(string raw)
    {
        var closing = raw.IndexOf("\n---\n", 4, StringComparison.Ordinal) + "\n---\n".Length;
        return raw[..closing] + "\n" + raw[closing..];
    }

    [Theory]
    [InlineData("crlf")]
    [InlineData("extra-key")]
    [InlineData("leading-blank")]
    public async Task A_note_that_is_not_in_the_canonical_format_is_refused_by_every_modification_and_stays_byte_identical(string variant)
    {
        var note = await CreateNoteAsync("Hand edited", "body text", "t");
        var path = PathOf(_fixture.UserAId, note.Id);
        var raw = await File.ReadAllTextAsync(path);
        var edited = variant switch
        {
            "crlf" => CrLf(raw),
            "extra-key" => ExtraKey(raw),
            _ => LeadingBlank(raw),
        };
        Assert.NotEqual(raw, edited);
        await File.WriteAllTextAsync(path, edited);
        var before = await File.ReadAllBytesAsync(path);

        var refusals = new Func<Task>[]
        {
            () => Agent.AddTagsAsync(note.Id, ["new"]),
            () => Agent.RemoveTagsAsync(note.Id, ["t"]),
            () => Agent.SetTitleAsync(note.Id, "Renamed"),
            () => Agent.AppendAsync(note.Id, "more"),
            () => Agent.ReplaceBodyAsync(note.Id, "replaced", note.UpdatedAt),
        };
        foreach (var refused in refusals)
        {
            var ex = await Assert.ThrowsAsync<NonCanonicalNoteException>(refused);
            Assert.Equal("This note has non-standard formatting; edit it in the app.", ex.Message);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task A_damaged_file_is_refused_like_a_non_canonical_one()
    {
        var note = await CreateNoteAsync();
        var path = PathOf(_fixture.UserAId, note.Id);
        await File.WriteAllTextAsync(path, "no front matter at all");

        await Assert.ThrowsAsync<NonCanonicalNoteException>(() => Agent.AddTagsAsync(note.Id, ["x"]));

        Assert.Equal("no front matter at all", await File.ReadAllTextAsync(path));
    }

    // ---- compare-and-swap ----

    [Fact]
    public async Task A_write_that_races_an_editor_save_retries_on_the_new_file_and_keeps_the_editors_change()
    {
        var note = await CreateNoteAsync("Before", "body", "t");
        var racing = new RacingFileStore(_fixture.FileStore, raceTimes: 1, editedTitle: "Editor's title");

        var result = await AgentOn(racing).AddTagsAsync(note.Id, ["agent-tag"]);

        Assert.True(result.Changed);
        Assert.Equal(2, racing.ReplaceCalls); // the first lost the swap, the second won
        var stored = await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id);
        Assert.Equal("Editor's title", stored.Title); // not rolled back
        Assert.Equal(["t", "agent-tag"], stored.Tags);
        Assert.Equal("Editor's title", (await IndexRowAsync(note.Id)).Title);
        Assert.Equal(["t", "agent-tag"], (await IndexRowAsync(note.Id)).Tags);
    }

    [Fact]
    public async Task A_write_that_keeps_losing_the_race_gives_up_after_three_tries_without_overwriting_anything()
    {
        var note = await CreateNoteAsync("Before", "body", "t");
        var racing = new RacingFileStore(_fixture.FileStore, raceTimes: int.MaxValue, editedTitle: "Busy editor");

        await Assert.ThrowsAsync<IOException>(() => AgentOn(racing).AddTagsAsync(note.Id, ["agent-tag"]));

        Assert.Equal(3, racing.ReplaceCalls);
        var stored = await _fixture.FileStore.ReadAsync(_fixture.UserAId, note.Id);
        Assert.DoesNotContain("agent-tag", stored.Tags);
        Assert.StartsWith("Busy editor", stored.Title);
    }

    [Fact]
    public async Task A_locked_file_fails_without_writing()
    {
        var note = await CreateNoteAsync("T", "body");
        var path = PathOf(_fixture.UserAId, note.Id);
        var before = await File.ReadAllTextAsync(path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => Agent.AppendAsync(note.Id, "more"));
        }

        Assert.Equal(before, await File.ReadAllTextAsync(path));
    }

    private AgentNoteService AgentOn(INoteFileStore store) => new(
        _fixture.NoteService,
        store,
        _fixture.IndexRepository,
        _fixture.Scope.ServiceProvider.GetRequiredService<JNotes.Core.Users.ICurrentUserContext>(),
        _fixture.Serializer,
        _fixture.Clock);

    // ---- caps and input rules ----

    [Fact]
    public async Task Inputs_over_a_cap_or_malformed_are_refused_and_nothing_is_written()
    {
        var note = await CreateNoteAsync("T", "body", "t");
        var path = PathOf(_fixture.UserAId, note.Id);
        var before = await File.ReadAllBytesAsync(path);
        var filesBefore = Directory.GetFiles(Path.GetDirectoryName(path)!);

        Func<Task>[] refusals =
        [
            () => Agent.CreateAsync(new string('t', AgentNoteLimits.MaxTitleLength + 1), [], ""),
            () => Agent.CreateAsync("  ", [], ""),
            () => Agent.CreateAsync("two\nlines", [], ""),
            () => Agent.CreateAsync("T", [new string('a', AgentNoteLimits.MaxTagLength + 1)], ""),
            () => Agent.CreateAsync("T", [.. Enumerable.Range(0, AgentNoteLimits.MaxTagsPerCall + 1).Select(i => $"tag{i}")], ""),
            () => Agent.CreateAsync("T", ["/ ,  / "], ""),
            () => Agent.CreateAsync("T", [], new string('b', AgentNoteLimits.MaxBodyLength + 1)),
            () => Agent.AddTagsAsync(note.Id, []),
            () => Agent.AddTagsAsync(note.Id, ["  ", ","]),
            () => Agent.AddTagsAsync(note.Id, ["bad\ttag"]),
            () => Agent.AddTagsAsync(note.Id, [new string('a', AgentNoteLimits.MaxTagLength + 1)]),
            () => Agent.RemoveTagsAsync(note.Id, []),
            () => Agent.SetTitleAsync(note.Id, ""),
            () => Agent.SetTitleAsync(note.Id, new string('t', AgentNoteLimits.MaxTitleLength + 1)),
            () => Agent.AppendAsync(note.Id, "   "),
            () => Agent.AppendAsync(note.Id, new string('b', AgentNoteLimits.MaxBodyLength + 1)),
            () => Agent.ReplaceBodyAsync(note.Id, new string('b', AgentNoteLimits.MaxBodyLength + 1), note.UpdatedAt),
        ];
        foreach (var refusal in refusals)
        {
            var ex = await Assert.ThrowsAsync<AgentNoteValidationException>(refusal);
            Assert.NotEmpty(ex.Message);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(filesBefore.Order(), Directory.GetFiles(Path.GetDirectoryName(path)!).Order());
    }

    [Fact]
    public async Task Inputs_exactly_at_a_cap_are_accepted()
    {
        var created = await Agent.CreateAsync(
            new string('t', AgentNoteLimits.MaxTitleLength),
            [new string('a', AgentNoteLimits.MaxTagLength), .. Enumerable.Range(0, AgentNoteLimits.MaxTagsPerCall - 1).Select(i => $"tag{i}")],
            new string('b', AgentNoteLimits.MaxBodyLength));

        Assert.Equal(AgentNoteLimits.MaxTagsPerCall, created.Note.Tags.Count);
        Assert.True(CanonicalNoteFormat.IsCanonical(await File.ReadAllTextAsync(PathOf(_fixture.UserAId, created.Note.Id))));
    }

    [Fact]
    public async Task A_note_cannot_carry_more_tags_than_the_cap_or_grow_past_the_body_cap_through_repeated_calls()
    {
        var tagged = await Agent.CreateAsync("Many tags", [.. Enumerable.Range(0, AgentNoteLimits.MaxTagsPerCall).Select(i => $"a{i}")], "");
        await Agent.AddTagsAsync(tagged.Note.Id, [.. Enumerable.Range(0, AgentNoteLimits.MaxTagsPerCall).Select(i => $"b{i}")]); // exactly 100
        await Assert.ThrowsAsync<AgentNoteValidationException>(() => Agent.AddTagsAsync(tagged.Note.Id, ["one-too-many"]));
        Assert.Equal(AgentNoteLimits.MaxTagsPerNote, (await _fixture.FileStore.ReadAsync(_fixture.UserAId, tagged.Note.Id)).Tags.Count);

        var big = await Notes.CreateAsync("Big", [], new string('x', AgentNoteLimits.MaxNoteBodyLength - 10));
        var path = PathOf(_fixture.UserAId, big.Id);
        var before = await File.ReadAllBytesAsync(path);
        await Assert.ThrowsAsync<AgentNoteValidationException>(() => Agent.AppendAsync(big.Id, new string('y', 100)));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    // ---- the index follows the file ----

    [Fact]
    public async Task A_rescan_after_agent_writes_finds_nothing_to_repair()
    {
        var note = await CreateNoteAsync("T", "body", "t");
        await Agent.AddTagsAsync(note.Id, ["x"]);
        await Agent.SetTitleAsync(note.Id, "Renamed");

        var result = await _fixture.Reconciler.RescanAsync(_fixture.UserAId);

        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Added);
        Assert.Equal(0, result.Removed);
    }

    /// <summary>
    /// Stands in for the editor: just before each of the first <c>raceTimes</c> compare-and-swaps, another writer rewrites the file
    /// (a new title, as the editor's autosave would), so the swap finds changed content and reports it.
    /// </summary>
    private sealed class RacingFileStore(INoteFileStore inner, int raceTimes, string editedTitle) : INoteFileStore
    {
        private int _raced;

        public int ReplaceCalls { get; private set; }

        public async Task<bool> ReplaceIfUnchangedAsync(Guid userId, Guid noteId, string expectedContent, Note replacement, CancellationToken cancellationToken = default)
        {
            ReplaceCalls++;
            if (_raced < raceTimes)
            {
                _raced++;
                var current = await inner.ReadAsync(userId, noteId, cancellationToken);
                current.Title = _raced == 1 ? editedTitle : editedTitle + " " + _raced;
                current.UpdatedAt = current.UpdatedAt.AddSeconds(1);
                await inner.WriteAsync(userId, current, cancellationToken);
            }

            return await inner.ReplaceIfUnchangedAsync(userId, noteId, expectedContent, replacement, cancellationToken);
        }

        public Task<Note> ReadAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.ReadAsync(userId, noteId, cancellationToken);

        public Task<bool> ExistsAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.ExistsAsync(userId, noteId, cancellationToken);

        public Task<string> ReadRawAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.ReadRawAsync(userId, noteId, cancellationToken);

        public Task<IReadOnlyList<Guid>> ListIdsAsync(Guid userId, CancellationToken cancellationToken = default) => inner.ListIdsAsync(userId, cancellationToken);

        public Task WriteAsync(Guid userId, Note note, CancellationToken cancellationToken = default) => inner.WriteAsync(userId, note, cancellationToken);

        public Task DeleteAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.DeleteAsync(userId, noteId, cancellationToken);

        public Task<DateTimeOffset> GetLastWriteTimeUtcAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.GetLastWriteTimeUtcAsync(userId, noteId, cancellationToken);

        public Task ArchiveUserFolderAsync(Guid userId, CancellationToken cancellationToken = default) => inner.ArchiveUserFolderAsync(userId, cancellationToken);

        public Task TrashAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.TrashAsync(userId, noteId, cancellationToken);

        public Task RestoreAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.RestoreAsync(userId, noteId, cancellationToken);

        public Task PurgeAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.PurgeAsync(userId, noteId, cancellationToken);

        public Task<IReadOnlyList<Guid>> ListTrashedIdsAsync(Guid userId, CancellationToken cancellationToken = default) => inner.ListTrashedIdsAsync(userId, cancellationToken);

        public Task<Note> ReadTrashedAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.ReadTrashedAsync(userId, noteId, cancellationToken);

        public Task<DateTimeOffset> GetTrashedAtUtcAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default) => inner.GetTrashedAtUtcAsync(userId, noteId, cancellationToken);

        public IAsyncEnumerable<string> EnumerateRawContentsAsync(Guid userId, CancellationToken cancellationToken = default) => inner.EnumerateRawContentsAsync(userId, cancellationToken);
    }
}
