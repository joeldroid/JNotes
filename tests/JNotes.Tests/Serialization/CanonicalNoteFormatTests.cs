using JNotes.Core.Serialization;

namespace JNotes.Tests.Serialization;

public class CanonicalNoteFormatTests
{
    private readonly NoteMarkdownSerializer _serializer = new();

    private string Canonical(string body = "body", params string[] tags) => _serializer.Serialize(new Note
    {
        Id = Guid.NewGuid(),
        Title = "A title: with \"quotes\"",
        Tags = tags,
        CreatedAt = new DateTimeOffset(2026, 9, 12, 10, 15, 0, TimeSpan.Zero),
        UpdatedAt = new DateTimeOffset(2026, 9, 12, 11, 2, 3, TimeSpan.Zero).AddTicks(1234567),
        Body = body,
    });

    [Theory]
    [InlineData("")]
    [InlineData("one line")]
    [InlineData("# Heading\n\ntext\n\n- [ ] task\n")]
    public void A_file_the_serializer_wrote_is_canonical(string body)
    {
        Assert.True(CanonicalNoteFormat.IsCanonical(Canonical(body, "a", "b/c")));
        Assert.True(CanonicalNoteFormat.IsCanonical(Canonical(body), _serializer));
    }

    [Fact]
    public void TryRead_returns_the_parsed_note_only_for_a_canonical_file()
    {
        var raw = Canonical("text", "t");

        Assert.True(CanonicalNoteFormat.TryRead(raw, _serializer, out var note));
        Assert.Equal("text", note.Body);
        Assert.False(CanonicalNoteFormat.TryRead(raw.Replace("\n", "\r\n", StringComparison.Ordinal), _serializer, out _));
    }

    [Fact]
    public void An_extra_front_matter_key_makes_a_note_non_canonical()
    {
        var raw = Canonical().Replace("---\n", "---\naliases: [x]\n", StringComparison.Ordinal);

        Assert.False(CanonicalNoteFormat.IsCanonical(raw));
    }

    [Fact]
    public void CRLF_line_endings_make_a_note_non_canonical()
    {
        Assert.False(CanonicalNoteFormat.IsCanonical(Canonical("a\nb").Replace("\n", "\r\n", StringComparison.Ordinal)));
    }

    [Fact]
    public void Blank_lines_before_the_body_make_a_note_non_canonical()
    {
        var raw = Canonical("body");
        var withBlank = raw[..^"body".Length] + "\nbody";

        Assert.NotEqual(raw, withBlank);
        Assert.False(CanonicalNoteFormat.IsCanonical(withBlank));
    }

    [Fact]
    public void A_different_key_order_or_quoting_is_non_canonical()
    {
        var raw = Canonical("body", "t");
        var reordered = raw.Replace("type: text\n", "", StringComparison.Ordinal);

        Assert.False(CanonicalNoteFormat.IsCanonical(reordered));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no front matter")]
    [InlineData("---\nnot: closed\n")]
    [InlineData("---\nid: not-a-guid\n---\nbody")]
    [InlineData("---\n---\nbody")]
    public void A_file_that_does_not_parse_is_not_canonical_and_never_throws(string raw)
    {
        Assert.False(CanonicalNoteFormat.IsCanonical(raw));
    }
}
