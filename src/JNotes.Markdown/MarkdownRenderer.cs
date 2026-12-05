using System.Text;
using JNotes.Contracts.Images;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace JNotes.Markdown;

/// <inheritdoc cref="IMarkdownRenderer"/>
public sealed class MarkdownRenderer : IMarkdownRenderer
{
    // Raw HTML embedded in a note is disabled (encoded as text) rather than passed through and
    // rendered — a pragmatic default for a single-user app, without pulling in a separate HTML
    // sanitizer. Pipe tables (GFM-style `| a | b |`) are enabled so the editor toolbar's "insert
    // table" snippet actually renders as a table. Extend with further extensions here as needed.
    private static readonly MarkdownPipeline Pipeline = CreateBaseBuilder()
        // Uploaded images' note-relative links (images/<file>) become the served /images/<file> route.
        .Use<ImageLinkMarkdownExtension>()
        // Heading ids for the outline.
        .Use<HeadingIdMarkdownExtension>()
        .Build();

    /// <summary>
    /// The shared base pipeline: tables, task lists, <c>DisableHtml()</c> and the mermaid fence renderer. Public only so
    /// Core's <c>PdfMarkdownRenderer</c> can start from this same base and the two can't drift.
    /// </summary>
    public static MarkdownPipelineBuilder CreateBaseBuilder() => new MarkdownPipelineBuilder()
        .UsePipeTables()
        // `- [ ]` / `- [x]` become <input disabled type="checkbox"> list items. Display-only by design: nothing
        // toggles them (edit the markdown), and checked items never reorder.
        .UseTaskLists()
        .DisableHtml()
        // ```mermaid fences become <pre class="mermaid"> for the browser-side renderer to pick up;
        // the source is HTML-escaped, so this is not a hole in DisableHtml().
        .Use<MermaidMarkdownExtension>();

    // The same, but with no ImageLinkMarkdownExtension: RenderToHtml(markdown, noteId) rewrites image URLs itself.
    private static readonly MarkdownPipeline UiBasePipeline = CreateBaseBuilder().Use<HeadingIdMarkdownExtension>().Build();

    public string RenderToHtml(string markdown) => Markdig.Markdown.ToHtml(markdown, Pipeline);

    public string RenderToHtml(string markdown, Guid noteScopedImagesFor)
    {
        var document = Markdig.Markdown.Parse(markdown, UiBasePipeline);

        foreach (var link in document.Descendants<LinkInline>())
        {
            if (link.IsImage && ImageLinks.ToNoteScopedServedUrl(link.Url ?? "", noteScopedImagesFor) is { } url)
            {
                link.Url = url;
            }
        }

        return document.ToHtml(UiBasePipeline);
    }

    public IReadOnlyList<MarkdownHeading> ExtractHeadings(string markdown) =>
        Markdig.Markdown.Parse(markdown, UiBasePipeline)
            .Descendants<HeadingBlock>()
            .Select((heading, index) => new MarkdownHeading(
                heading.Level, PlainText(heading.Inline), HeadingIdMarkdownExtension.IdFor(index), heading.Line))
            .ToList();

    private static string PlainText(ContainerInline? container)
    {
        var text = new StringBuilder();
        Append(container);
        return text.ToString().Trim();

        void Append(Inline? inline)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    text.Append(literal.Content.AsSpan());
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case HtmlEntityInline entity:
                    text.Append(entity.Transcoded.AsSpan());
                    break;
                case AutolinkInline link:
                    text.Append(link.Url);
                    break;
                case LineBreakInline:
                    text.Append(' ');
                    break;
                case ContainerInline children:
                    foreach (var child in children)
                    {
                        Append(child);
                    }

                    break;
            }
        }
    }
}
