using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.ProjectSystem.Query;
using TSVN.Helpers;

namespace TSVN.Observers;

#pragma warning disable VSEXTPREVIEW_PROJECTQUERY_TRACKING

/// <summary>
/// Mirrors file operations done in Visual Studio (add, rename, remove) to Subversion.
/// </summary>
/// <param name="commandHelper">Helper used to run TortoiseSVN commands.</param>
/// <param name="extensibility">The extensibility object, used to read options.</param>
/// <param name="cancellationToken">A token to cancel the work started by this observer.</param>
public class FileTrackerObserver(
    CommandHelper commandHelper,
    SvnHelper svnHelper,
    VisualStudioExtensibility extensibility,
    CancellationToken cancellationToken) : IObserver<IQueryTrackUpdates<IFileSnapshot>>
{
    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void OnNext(IQueryTrackUpdates<IFileSnapshot> value)
    {
        foreach (var fileUpdate in value.Updates)
        {
            _ = SafeProcessFileUpdate(fileUpdate);
        }
    }

    /// <summary>
    /// Processes a file update and logs any exception instead of losing it in a fire-and-forget task.
    /// </summary>
    /// <param name="fileUpdate">The update to process.</param>
    private async Task SafeProcessFileUpdate(ItemUpdate<IFileSnapshot> fileUpdate)
    {
        try
        {
            await ProcessFileUpdate(fileUpdate);
        }
        catch (Exception e)
        {
            await LogHelper.LogException("SafeProcessFileUpdate", e);
        }
    }

    /// <summary>
    /// Mirrors a single file update to Subversion, according to the options.
    /// </summary>
    /// <remarks>
    /// Events for paths that this extension is changing itself are ignored.
    /// Without that, the temporary file move used for a rename raises new add and remove events,
    /// which in turn trigger confusing prompts such as TortoiseSVN's "Force removal".
    /// </remarks>
    /// <param name="fileUpdate">The update to process.</param>
    private async Task ProcessFileUpdate(ItemUpdate<IFileSnapshot> fileUpdate)
    {
        var currentPath = fileUpdate.Current?.Path;
        var previousPath = GetFileUpdatePreviousPath(fileUpdate);

        if (svnHelper.IsIgnored(currentPath, previousPath))
        {
            return;
        }

        var options = await OptionsHelper.GetOptions(extensibility, cancellationToken);

        if (options.OnItemAddedAddToSVN &&
            fileUpdate.UpdateType == UpdateType.Added &&
            !string.IsNullOrEmpty(currentPath))
        {
            // Already versioned, for example a file that is moved back by a rename
            if (await svnHelper.IsVersioned(currentPath, cancellationToken))
            {
                return;
            }

            await commandHelper.RunTortoiseSvnCommand(currentPath, "add");
        }
        else if (options.OnItemRenamedRenameInSVN &&
            fileUpdate.UpdateType == UpdateType.Updated &&
            !string.IsNullOrEmpty(currentPath))
        {
            // File was not renamed
            if (string.IsNullOrEmpty(previousPath) || currentPath == previousPath)
            {
                return;
            }

            // An unversioned file has nothing to rename in SVN
            if (!await svnHelper.IsVersioned(previousPath, cancellationToken))
            {
                return;
            }

            await RenameInSvn(previousPath, currentPath);
        }
        else if (options.OnItemRemovedRemoveFromSVN &&
            fileUpdate.UpdateType == UpdateType.Removed &&
            !string.IsNullOrEmpty(previousPath))
        {
            // Only remove versioned files, TortoiseSVN prompts for a forced removal otherwise
            if (!await svnHelper.IsVersioned(previousPath, cancellationToken))
            {
                return;
            }

            // When a whole folder was deleted, remove the folder: that also removes the files in it
            var removedFolder = await svnHelper.FindRemovedFolder(previousPath, cancellationToken);

            if (removedFolder != null)
            {
                // Every file in the folder raises its own event, only the first one removes the folder
                if (svnHelper.TryClaim(removedFolder))
                {
                    await commandHelper.RunTortoiseSvnCommand(removedFolder, "remove");
                }

                return;
            }

            await commandHelper.RunTortoiseSvnCommand(previousPath, "remove");
        }
    }

    /// <summary>
    /// Renames a file in Subversion after it has already been renamed on disk.
    /// </summary>
    /// <remarks>
    /// <c>svn mv</c> needs the file at its old location, so the file is moved back temporarily.
    /// If Subversion does not complete the move, the rename is restored on disk and the svn error is logged.
    /// </remarks>
    /// <param name="previousPath">The old path of the file.</param>
    /// <param name="currentPath">The new path of the file.</param>
    private async Task RenameInSvn(string previousPath, string currentPath)
    {
        svnHelper.Ignore(previousPath, currentPath);

        try
        {
            // Temporarily rename the new file to the old file
            File.Move(currentPath, previousPath);

            // So that we can svn rename it properly
            var (exitCode, _, error) = await commandHelper.RunSvn(cancellationToken, "mv", previousPath, currentPath);

            if (exitCode != 0)
            {
                await LogHelper.LogException("RenameInSvn", new InvalidOperationException($"svn mv failed with exit code {exitCode}: {error}"));
            }
        }
        finally
        {
            // svn did not complete the move, so give the user their rename back
            if (File.Exists(previousPath) && !File.Exists(currentPath))
            {
                File.Move(previousPath, currentPath);
            }

            // Events for the moves above arrive asynchronously, so extend the window from now
            svnHelper.Ignore(previousPath, currentPath);
        }
    }

    private static string GetFileUpdatePreviousPath(ItemUpdate<IFileSnapshot> fileUpdate)
    {
        if (fileUpdate.PreviousId == null)
        {
            return string.Empty;
        }

        fileUpdate.PreviousId.TryGetValue("SourceItemName", out var sourceItemName);
        fileUpdate.PreviousId.TryGetValue("ProjectPath", out var projectPath);

        var projectDirectory = Path.GetDirectoryName(projectPath);

        if (string.IsNullOrEmpty(sourceItemName) ||
            string.IsNullOrEmpty(projectPath) ||
            string.IsNullOrEmpty(projectDirectory))
        {
            return string.Empty;
        }

        return Path.Combine(projectDirectory, sourceItemName);
    }
}

#pragma warning restore VSEXTPREVIEW_PROJECTQUERY_TRACKING