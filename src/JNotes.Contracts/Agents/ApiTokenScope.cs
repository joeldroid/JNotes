namespace JNotes.Contracts.Agents;

/// <summary>What an access token may do. Stored as the enum's name, never its ordinal.</summary>
public enum ApiTokenScope
{
    /// <summary>Search and read the owner's notes.</summary>
    Read,

    /// <summary>Everything <see cref="Read"/> may, plus the (narrow) write operations the MCP endpoint offers.</summary>
    ReadWrite,
}
