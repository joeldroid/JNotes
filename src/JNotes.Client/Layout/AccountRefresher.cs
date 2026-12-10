namespace JNotes.Client.Layout;

/// <summary>
/// Lets a page ask <c>MainLayout</c> to reload the account widget (name and initials) after a profile change, without a
/// page reload. Handed down as a cascading value, like <see cref="NoteTreeRefresher"/>.
/// </summary>
public sealed class AccountRefresher
{
    /// <summary>Set by the layout.</summary>
    public Func<Task>? Refresh { get; set; }

    /// <summary>Reloads the account. The layout handles its own errors, so the task needn't be observed.</summary>
    public Task RequestAsync() => Refresh?.Invoke() ?? Task.CompletedTask;
}
