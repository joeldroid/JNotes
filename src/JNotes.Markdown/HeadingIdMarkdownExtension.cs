using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace JNotes.Markdown;

/// <summary>
/// Gives each heading of the UI preview an <c>id</c> by position, so the outline can scroll to it. Ids never contain
/// the note's own text, so a heading can't take over one of the page's ids and nothing needs slugging. UI pipeline only:
/// not part of <see cref="MarkdownRenderer.CreateBaseBuilder"/>, so the PDF export is unaffected.
/// </summary>
public sealed class HeadingIdMarkdownExtension : IMarkdownExtension
{
    /// <summary>The id of the heading at <paramref name="index"/> (0-based, in document order).</summary>
    internal static string IdFor(int index) => $"jn-h-{index}";

    public void Setup(MarkdownPipelineBuilder pipeline) =>
        pipeline.DocumentProcessed += AssignIds;

    // NOTE: fully qualified for the same reason as in MermaidMarkdownExtension — an unqualified
    // IMarkdownRenderer would bind to JNotes's own interface.
    public void Setup(MarkdownPipeline pipeline, Markdig.Renderers.IMarkdownRenderer renderer)
    {
    }

    private static void AssignIds(MarkdownDocument document)
    {
        var index = 0;
        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            heading.GetAttributes().Id = IdFor(index++);
        }
    }
}
