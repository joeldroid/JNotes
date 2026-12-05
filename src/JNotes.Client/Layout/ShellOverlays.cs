namespace JNotes.Client.Layout;

/// <summary>
/// Lets a page ask <c>MainLayout</c> to close the sidebars' narrow-screen overlays, when something picked in one has its
/// result on the page behind. Handed down as a cascading value, like <see cref="NoteTreeRefresher"/>.
/// </summary>
public sealed class ShellOverlays
{
    /// <summary>Set by the layout.</summary>
    public Action? CloseRequested { get; set; }

    /// <summary>Closes both overlays; changes nothing on a wide screen, where the sidebars are columns.</summary>
    public void Close() => CloseRequested?.Invoke();
}
