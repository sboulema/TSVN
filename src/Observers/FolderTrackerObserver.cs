using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.ProjectSystem.Query;
using TSVN.Helpers;

namespace TSVN.Observers;

#pragma warning disable VSEXTPREVIEW_PROJECTQUERY_TRACKING

/// <summary>
/// Mirrors folder removals done in Visual Studio to Subversion.
/// </summary>
/// <remarks>
/// Deleting a folder only raises file events for the files in it, so an empty folder would be left behind
/// as a missing item. This observer handles the folder itself.
/// </remarks>
/// <param name="commandHelper">Helper used to run TortoiseSVN commands.</param>
/// <param name="extensibility">The extensibility object, used to read options.</param>
/// <param name="projectDirectory">The directory of the project whose folders are tracked. Folder paths are relative to it.</param>
/// <param name="cancellationToken">A token to cancel the work started by this observer.</param>
public class FolderTrackerObserver(
    CommandHelper commandHelper,
    SvnHelper svnHelper,
    VisualStudioExtensibility extensibility,
    string projectDirectory,
    CancellationToken cancellationToken) : IObserver<IQueryTrackUpdates<IFolderSnapshot>>
{
    /// <summary>
    /// The keys that might identify a folder in the previous identity of an update.
    /// The first one that has a value is used.
    /// </summary>
    private static readonly string[] PreviousIdKeys =
        ["SourceItemName", "RelativePath", "SharedPath", "ItemName", "Path"];

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void OnNext(IQueryTrackUpdates<IFolderSnapshot> value)
    {
        foreach (var folderUpdate in value.Updates)
        {
            _ = SafeProcessFolderUpdate(folderUpdate);
        }
    }

    /// <summary>
    /// Processes a folder update and logs any exception instead of losing it in a fire-and-forget task.
    /// </summary>
    /// <param name="folderUpdate">The update to process.</param>
    private async Task SafeProcessFolderUpdate(ItemUpdate<IFolderSnapshot> folderUpdate)
    {
        try
        {
            await ProcessFolderUpdate(folderUpdate);
        }
        catch (Exception e)
        {
            await LogHelper.LogException("SafeProcessFolderUpdate", e);
        }
    }

    /// <summary>
    /// Removes a deleted folder from Subversion, according to the options.
    /// </summary>
    /// <remarks>
    /// The folder is skipped when it still exists on disk (only excluded from the project),
    /// when it is not versioned, or when another event already took care of it.
    /// </remarks>
    /// <param name="folderUpdate">The update to process.</param>
    private async Task ProcessFolderUpdate(ItemUpdate<IFolderSnapshot> folderUpdate)
    {
        if (folderUpdate.UpdateType != UpdateType.Removed)
        {
            return;
        }

        var options = await OptionsHelper.GetOptions(extensibility, cancellationToken);

        if (!options.OnItemRemovedRemoveFromSVN)
        {
            return;
        }

        var folderPath = await GetFolderPath(folderUpdate);

        if (string.IsNullOrEmpty(folderPath) ||
            svnHelper.IsIgnored(folderPath) ||
            Directory.Exists(folderPath) ||
            !await svnHelper.IsVersioned(folderPath, cancellationToken))
        {
            return;
        }

        if (svnHelper.TryClaim(folderPath))
        {
            await commandHelper.RunTortoiseSvnCommand(folderPath, "remove");
        }
    }

    /// <summary>
    /// Gets the full path of the folder, from the current snapshot or else from the previous identity.
    /// </summary>
    /// <remarks>
    /// The keys of the previous identity are not documented for folders, so a list of likely keys is tried.
    /// When no path can be determined, the value of each key is logged so that the list can be adjusted.
    /// </remarks>
    /// <param name="folderUpdate">The folder update.</param>
    /// <returns>The full folder path, or an empty string when it cannot be determined.</returns>
    private async Task<string> GetFolderPath(ItemUpdate<IFolderSnapshot> folderUpdate)
    {
        string? Lookup(string key)
            => folderUpdate.PreviousId != null && folderUpdate.PreviousId.TryGetValue(key, out var value)
                ? value
                : null;

        var relativePath = folderUpdate.Current?.RelativePath;

        if (string.IsNullOrEmpty(relativePath))
        {
            relativePath = PreviousIdKeys
                .Select(Lookup)
                .FirstOrDefault(value => !string.IsNullOrEmpty(value));
        }

        if (string.IsNullOrEmpty(relativePath))
        {
            var values = string.Join(", ", PreviousIdKeys.Select(key => $"{key}={Lookup(key)}"));
            var idType = folderUpdate.PreviousId?.GetType().FullName;

            await LogHelper.LogException("GetFolderPath", new InvalidOperationException(
                $"Unable to determine the path of a removed folder. PreviousId ({idType}): {values}"));

            return string.Empty;
        }

        return Path.IsPathRooted(relativePath)
            ? relativePath
            : Path.Combine(projectDirectory, relativePath);
    }
}

#pragma warning restore VSEXTPREVIEW_PROJECTQUERY_TRACKING