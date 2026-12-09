using System.Text.Json;
using System.Text.Json.Serialization;

namespace JNotes.Client.Layout;

/// <summary>An open note tab as stored. No title: nothing a note says is written to the browser's storage.</summary>
public sealed record WorkspaceTab(Guid NoteId, bool Edit);

/// <summary>
/// What <c>MainLayout</c> remembers across reloads, per user, in this browser. <paramref name="LeftCollapsed"/> true means
/// the sidebar is the icon rail. <paramref name="TagsCollapsed"/> is optional in the stored JSON (absent = the Tags group is open),
/// so data written before it existed stays valid at <see cref="WorkspaceStorage.CurrentVersion"/>. So is
/// <paramref name="PageTabPath"/>: absent or null means the page tab is closed, and it is only ever an allowlisted path
/// without a query (<see cref="PageTabRoute"/>).
/// </summary>
public sealed record WorkspaceSnapshot(
    int Version,
    bool LeftCollapsed,
    bool RightCollapsed,
    IReadOnlyList<string> ExpandedFolders,
    IReadOnlyList<WorkspaceTab> Tabs,
    Guid? ActiveNoteId,
    bool TagsCollapsed = false,
    string? PageTabPath = null);

// Client-local rather than in Contracts' JNotesJsonContext: this never crosses /api. Source-generated for trim safety.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(WorkspaceSnapshot))]
internal partial class WorkspaceJsonContext : JsonSerializerContext;

/// <summary>The stored form of the workspace. What comes back from the browser's storage is never trusted.</summary>
public static class WorkspaceStorage
{
    public const int CurrentVersion = 1;

    private const int MaxFolders = 500;
    private const int MaxFolderKeyLength = 1024;

    /// <summary>The default layout: both sidebars open, every folder closed, the Tags group open, no tabs.</summary>
    public static WorkspaceSnapshot Empty { get; } = new(CurrentVersion, false, false, [], [], null);

    /// <summary>Anything unreadable gives <see cref="Empty"/>; out-of-range data is dropped or clamped.</summary>
    public static WorkspaceSnapshot Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty;
        }

        WorkspaceSnapshot? stored;
        try
        {
            stored = JsonSerializer.Deserialize(json, WorkspaceJsonContext.Default.WorkspaceSnapshot);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return Empty;
        }

        if (stored is not { Version: CurrentVersion, ExpandedFolders: not null, Tabs: not null })
        {
            return Empty;
        }

        var folders = stored.ExpandedFolders
            .Where(key => key is { Length: > 0 and <= MaxFolderKeyLength })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxFolders)
            .ToList();
        var tabs = stored.Tabs
            .Where(tab => tab is not null && tab.NoteId != Guid.Empty)
            .DistinctBy(tab => tab.NoteId)
            .Take(NoteTabs.MaxTabs)
            .ToList();
        var active = tabs.Any(tab => tab.NoteId == stored.ActiveNoteId) ? stored.ActiveNoteId : null;

        return stored with
        {
            ExpandedFolders = folders,
            Tabs = tabs,
            ActiveNoteId = active,
            PageTabPath = PageTabRoute.CanonicalStoredPath(stored.PageTabPath),
        };
    }

    public static string Serialize(WorkspaceSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, WorkspaceJsonContext.Default.WorkspaceSnapshot);
}
