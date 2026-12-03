using Nook.Core.Models;

namespace Nook.Core.Services;

/// <summary>
/// Section selected in the left workspace navigation rail. Existing note data is unchanged.
/// </summary>
public enum VaultNavigationKind
{
    All,
    Favorites,
    Folder,
    Trash
}

public readonly struct VaultNavigation : IEquatable<VaultNavigation>
{
    public VaultNavigationKind Kind { get; }
    public string? FolderName { get; }

    public VaultNavigation(VaultNavigationKind kind, string? folderName = null)
    {
        Kind = kind;
        FolderName = kind == VaultNavigationKind.Folder ? folderName?.Trim() : null;
    }

    public static VaultNavigation All => new(VaultNavigationKind.All);
    public static VaultNavigation Favorites => new(VaultNavigationKind.Favorites);
    public static VaultNavigation Trash => new(VaultNavigationKind.Trash);
    public static VaultNavigation ForFolder(string folderName) => new(VaultNavigationKind.Folder, folderName);

    public string DisplayTitle => Kind switch
    {
        VaultNavigationKind.All => "All items",
        VaultNavigationKind.Favorites => "Favorites",
        VaultNavigationKind.Folder => string.IsNullOrWhiteSpace(FolderName) ? "Folder" : FolderName,
        VaultNavigationKind.Trash => "Trash",
        _ => "All items"
    };

    public bool Includes(NoteItem note) => Kind switch
    {
        VaultNavigationKind.All => !note.IsTrashed,
        VaultNavigationKind.Favorites => note.IsPinned && !note.IsTrashed,
        VaultNavigationKind.Folder => !note.IsTrashed &&
            !string.IsNullOrWhiteSpace(FolderName) &&
            string.Equals(note.NormalizedFolder, FolderName, StringComparison.OrdinalIgnoreCase),
        VaultNavigationKind.Trash => note.IsTrashed,
        _ => !note.IsTrashed
    };

    public bool Equals(VaultNavigation other) =>
        Kind == other.Kind &&
        string.Equals(FolderName, other.FolderName, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is VaultNavigation other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(
        Kind,
        FolderName is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(FolderName));

    public static bool operator ==(VaultNavigation left, VaultNavigation right) => left.Equals(right);
    public static bool operator !=(VaultNavigation left, VaultNavigation right) => !left.Equals(right);
}

public enum NoteListSortOrder
{
    UpdatedDescending,
    TitleAscending,
    Category
}

public static class NoteListSortOrderExtensions
{
    public static string DisplayName(this NoteListSortOrder order) => order switch
    {
        NoteListSortOrder.UpdatedDescending => "Updated",
        NoteListSortOrder.TitleAscending => "Title A–Z",
        NoteListSortOrder.Category => "Category",
        _ => "Updated"
    };
}

public enum NoteListFilter
{
    All,
    Has2FA,
    Expiring,
    Reused
}

public static class NoteListFilterExtensions
{
    public static string DisplayName(this NoteListFilter filter) => filter switch
    {
        NoteListFilter.All => "All",
        NoteListFilter.Has2FA => "2FA",
        NoteListFilter.Expiring => "Expiring",
        NoteListFilter.Reused => "Reused",
        _ => "All"
    };

    public static bool Matches(
        this NoteListFilter filter,
        NoteItem note,
        HashSet<Guid> reusedSecretIds,
        DateTimeOffset? now = null) => filter switch
    {
        NoteListFilter.All => true,
        NoteListFilter.Has2FA => note.Secrets.Any(s => TotpGenerator.ConfigurationFor(s) is not null),
        NoteListFilter.Expiring => note.UrgentExpiryState(now) is not null,
        NoteListFilter.Reused => note.Secrets.Any(s => reusedSecretIds.Contains(s.Id)),
        _ => true
    };
}

public enum WorkspaceColumnLayout
{
    ThreeColumn,
    ListAndDetail,
    SinglePane
}

public static class WorkspaceColumnLayoutHelper
{
    public static WorkspaceColumnLayout ForWidth(double width)
    {
        if (width >= 960) return WorkspaceColumnLayout.ThreeColumn;
        if (width >= 760) return WorkspaceColumnLayout.ListAndDetail;
        return WorkspaceColumnLayout.SinglePane;
    }
}

public enum VaultSavePhaseKind
{
    Saved,
    Saving,
    Unsaved,
    Paused,
    Failed
}

/// <summary>
/// Authoritative save-state model matching macOS footer semantics. A failed or conflict-paused write is never reported as saved.
/// </summary>
public sealed record VaultSavePhase(VaultSavePhaseKind Kind, string? Detail = null)
{
    public static VaultSavePhase Saved => new(VaultSavePhaseKind.Saved);
    public static VaultSavePhase Saving => new(VaultSavePhaseKind.Saving);
    public static VaultSavePhase Unsaved => new(VaultSavePhaseKind.Unsaved);
    public static VaultSavePhase Paused(string message) => new(VaultSavePhaseKind.Paused, message);
    public static VaultSavePhase Failed(string message) => new(VaultSavePhaseKind.Failed, message);

    public string Label => Kind switch
    {
        VaultSavePhaseKind.Saved => "Saved",
        VaultSavePhaseKind.Saving => "Saving…",
        VaultSavePhaseKind.Unsaved => "Unsaved changes",
        VaultSavePhaseKind.Paused => "Saving paused",
        VaultSavePhaseKind.Failed => "Couldn't save",
        _ => "Saved"
    };

    public bool IsErrorOrPaused => Kind is VaultSavePhaseKind.Paused or VaultSavePhaseKind.Failed;
    public bool IsConflictPaused => Kind == VaultSavePhaseKind.Paused;

    public static VaultSavePhase Resolve(bool isSaving, bool hasUnsavedEdits, string? lastError)
    {
        if (!string.IsNullOrWhiteSpace(lastError))
        {
            var lowered = lastError.ToLowerInvariant();
            if (lowered.Contains("conflict") ||
                lowered.Contains("paused") ||
                lowered.Contains("preserve") ||
                lowered.Contains("resolve"))
            {
                return Paused(lastError);
            }
            return Failed(lastError);
        }
        if (isSaving) return Saving;
        if (hasUnsavedEdits) return Unsaved;
        return Saved;
    }
}

public static class VaultNoteListQuery
{
    public static List<NoteItem> FilterAndSort(
        IEnumerable<NoteItem> notes,
        VaultNavigation navigation,
        string searchQuery,
        NoteListFilter filter,
        NoteListSortOrder sortOrder,
        HashSet<Guid> reusedSecretIds,
        DateTimeOffset? now = null)
    {
        var isTrash = navigation.Kind == VaultNavigationKind.Trash;
        var filtered = notes
            .Where(navigation.Includes)
            .Where(n => n.Matches(searchQuery))
            .Where(n => isTrash || filter.Matches(n, reusedSecretIds, now));

        if (isTrash)
        {
            return filtered
                .OrderByDescending(n => n.DeletedAt ?? DateTimeOffset.MinValue)
                .ThenBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return sortOrder switch
        {
            NoteListSortOrder.TitleAscending => filtered
                .OrderByDescending(n => n.IsPinned)
                .ThenBy(n => string.IsNullOrWhiteSpace(n.Title) ? "Untitled Note" : n.Title, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(n => n.UpdatedAt)
                .ToList(),
            NoteListSortOrder.Category => filtered
                .OrderByDescending(n => n.IsPinned)
                .ThenBy(n => n.Category.DisplayName(), StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => string.IsNullOrWhiteSpace(n.Title) ? "Untitled Note" : n.Title, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => filtered
                .OrderByDescending(n => n.IsPinned)
                .ThenByDescending(n => n.UpdatedAt)
                .ToList()
        };
    }
}
