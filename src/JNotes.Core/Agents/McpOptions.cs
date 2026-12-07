namespace JNotes.Core.Agents;

/// <summary>
/// Populated from the flat <c>MCP_ENABLED</c> configuration key (see <see cref="ServiceCollectionExtensions.AddJNotesCore"/>).
/// Off unless it is <c>true</c> (any casing), like PDF export is off unless <c>GOTENBERG_URL</c> is set. In Core because the
/// session endpoint (to tell the browser) and <c>Program.cs</c> (to register the bearer scheme) need the same answer.
/// </summary>
public sealed class McpOptions
{
    public bool Enabled { get; set; }

    /// <summary>Whether <paramref name="value"/> is <c>true</c>, ignoring case and surrounding whitespace; anything else (including unset) is off.</summary>
    public static bool ParseEnabled(string? value) =>
        bool.TryParse(value?.Trim(), out var enabled) && enabled;
}
