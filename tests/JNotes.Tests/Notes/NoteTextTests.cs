namespace JNotes.Tests.Notes;

public class NoteTextTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData(" \n\t ", 0)]
    [InlineData("one", 1)]
    [InlineData("  one two\nthree\r\n\tfour  ", 4)]
    [InlineData("## Heading - [x] done", 5)]
    [InlineData("a\u00a0b\u2003c", 3)]
    public void CountWords_counts_whitespace_separated_tokens(string? text, int expected) =>
        Assert.Equal(expected, NoteText.CountWords(text));
}
