namespace JNotes.Markdown;

/// <summary>A heading of a note body, for the outline.</summary>
/// <param name="Level">1 to 6.</param>
/// <param name="Text">The heading's plain text. Not HTML: render it as text.</param>
/// <param name="Id">The <c>id</c> attribute of the same heading in the rendered preview.</param>
/// <param name="Line">The 0-based line of the body the heading starts on.</param>
public sealed record MarkdownHeading(int Level, string Text, string Id, int Line);
