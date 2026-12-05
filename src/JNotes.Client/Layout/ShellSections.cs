namespace JNotes.Client.Layout;

/// <summary>
/// The <c>SectionOutlet</c>s of <c>MainLayout</c>, which a page fills with <c>SectionContent</c>. The content stays the
/// page's: its handlers run on the page, and it goes when the page does.
/// </summary>
public static class ShellSections
{
    /// <summary>The breadcrumb in the view header.</summary>
    public const string Crumb = "jn-crumb";

    /// <summary>The page's buttons in the view header.</summary>
    public const string ViewActions = "jn-view-actions";

    /// <summary>
    /// The right sidebar. The content must be wrapped in <c>div.jn-right-panels</c>: its presence is what gives the
    /// shell a right column and shows the toggles (shell.css).
    /// </summary>
    public const string RightSidebar = "jn-right";

    /// <summary>The status bar.</summary>
    public const string Status = "jn-status";
}
