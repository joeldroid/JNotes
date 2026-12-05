namespace JNotes.Client.Layout;

/// <summary>
/// Lets a page ask <c>MainLayout</c> to reload the sidebar's tag tree after it changed a note. Handed down as a cascading
/// value rather than registered as a service, so the layout's dual-mode dependencies stay as they are.
/// </summary>
public sealed class NoteTreeRefresher
{
    /// <summary>Set by the layout.</summary>
    public Func<Task>? Refresh { get; set; }

    /// <summary>Reloads the tree. The layout handles its own errors, so the task needn't be observed.</summary>
    public Task RequestAsync() => Refresh?.Invoke() ?? Task.CompletedTask;
}
