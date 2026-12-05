// The outline in Reading mode (NotePage.razor). The ids are assigned by HeadingIdMarkdownExtension.
export function scrollToHeading(id) {
    const reduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    document.getElementById(id)?.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'start' });
}
