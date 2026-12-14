using System.Collections.Concurrent;

namespace TSVN.Helpers;

/// <summary>
/// Shared helpers for running <c>svn.exe</c> and for coordinating the file and folder trackers.
/// </summary>
public class SvnHelper(CommandHelper commandHelper)
{
    private readonly TimeSpan IgnoreWindow = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Paths that this extension is changing itself, with the time until which events for them are ignored.
    /// Shared between all observers because there is one file and one folder observer per project.
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTime> IgnoredPaths = new(StringComparer.OrdinalIgnoreCase);

    private readonly object ClaimLock = new();

    /// <summary>
    /// Checks whether a path is under version control, also when it is missing on disk.
    /// </summary>
    /// <param name="path">The path to check.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when <c>svn info</c> knows the path.</returns>
    public async Task<bool> IsVersioned(string path, CancellationToken cancellationToken)
    {
        var (exitCode, _, _) = await commandHelper.RunSvn(cancellationToken, "info", "--show-item", "kind", path);

        return exitCode == 0;
    }

    /// <summary>
    /// Finds the top-most folder above a removed file that no longer exists on disk but is still versioned.
    /// </summary>
    /// <param name="removedFilePath">The path of the file that was removed.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The path of the top-most removed folder,
    /// or <see langword="null"/> when the folder that contained the file still exists.
    /// </returns>
    public async Task<string?> FindRemovedFolder(string removedFilePath, CancellationToken cancellationToken)
    {
        string? removedFolder = null;
        var directory = Path.GetDirectoryName(removedFilePath);

        while (!string.IsNullOrEmpty(directory) &&
            !Directory.Exists(directory) &&
            await IsVersioned(directory, cancellationToken))
        {
            removedFolder = directory;
            directory = Path.GetDirectoryName(directory);
        }

        return removedFolder;
    }

    /// <summary>
    /// Ignores events for the given paths for a short time.
    /// </summary>
    /// <param name="paths">The paths this extension is about to change.</param>
    public void Ignore(params string[] paths)
    {
        var now = DateTime.UtcNow;

        IgnoredPaths
            .Where(item => item.Value <= now)
            .ToList()
            .ForEach(item => IgnoredPaths.TryRemove(item.Key, out _));

        foreach (var path in paths)
        {
            IgnoredPaths[Normalize(path)] = now.Add(IgnoreWindow);
        }
    }

    /// <summary>
    /// Whether an event for any of the given paths should be ignored.
    /// </summary>
    /// <param name="paths">The paths of the event. Empty paths are skipped.</param>
    /// <returns><see langword="true"/> when one of the paths is currently being changed by this extension.</returns>
    public bool IsIgnored(params string?[] paths)
        => paths
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => Normalize(path!))
            .Any(path => IgnoredPaths.TryGetValue(path, out var until) && until > DateTime.UtcNow);

    /// <summary>
    /// Claims a path so that only one of several concurrent events acts on it.
    /// </summary>
    /// <param name="path">The path to claim.</param>
    /// <returns>
    /// <see langword="true"/> when the caller got the claim,
    /// <see langword="false"/> when someone else claimed the path within the ignore window.
    /// </returns>
    public bool TryClaim(string path)
    {
        lock (ClaimLock)
        {
            if (IsIgnored(path))
            {
                return false;
            }

            Ignore(path);

            return true;
        }
    }

    /// <summary>
    /// Makes paths comparable: full path without a trailing directory separator.
    /// </summary>
    private static string Normalize(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}