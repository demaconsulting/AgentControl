// Copyright (c) DEMA Consulting
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.RepoSync;

/// <summary>
///     Implements the blind-delete-and-replace upgrade sequence for a repo's four managed agent
///     folders, from the content of any package (zip file or unpacked folder) presented through an
///     <see cref="IPackageContentReader"/>.
/// </summary>
/// <remarks>
///     <para>
///     Per architecture.md's "Upgrade sequence and failure handling" decision, this performs:
///     (1) read/validate the package; (2) delete the four known folders if present; (3) copy only
///     those same four folders from the package into the repo (root-level files such as
///     <c>release-notes.md</c> and the optional <c>AGENTS.md</c> template are never copied to disk
///     - see <see cref="IsInsideManagedFolder"/>, whose managed-folder-prefix check excludes any
///     root-level entry regardless of name). Rewriting the <c>.agentcontrol.json</c> pin is the
///     caller's responsibility (see the <c>RepoConfig</c> subsystem). There is intentionally no
///     rollback on failure - a failed upgrade is surfaced to the caller and the developer is
///     expected to resolve it manually.
///     </para>
///     <para>
///     The same sequence, managed-folder list and containment rules apply to every package
///     format; only how files are listed and read differs between readers. Every destination path
///     is validated with <see cref="PathHelpers.SafePathCombine"/> before anything is deleted, so
///     a path-traversing entry can never cause a partial upgrade. Containment is also checked
///     against the repo's actual layout: before anything is deleted or written, every existing
///     folder at or below the repo root on the way to each managed folder and destination is
///     checked, and the extraction is refused if any is a symbolic link or junction (which
///     would redirect the delete and copy outside the repository) or is not a folder at all (a
///     file where a managed folder belongs would fail the copy after the other managed folders
///     were already deleted). The destination file of each copy is checked again just before it
///     is written, so a link planted there is never written through. The repo root itself and
///     the components above it may be links and are not inspected. The package itself is only
///     ever read: nothing is written to a zip or to a NuGet package cache. Stateless and
///     thread-safe: every member is a pure function of its parameters plus the filesystem.
///     </para>
/// </remarks>
internal static class PackageContentExtractor
{
    /// <summary>
    ///     Fully qualified logger category name used for this static class's diagnostics.
    /// </summary>
    /// <remarks>
    ///     A string category is used (rather than the generic <c>ILogger&lt;PackageContentExtractor&gt;</c>
    ///     form) because a static class cannot be used as a generic type argument.
    /// </remarks>
    private const string LoggerCategoryName = "DemaConsulting.AgentControl.RepoSync.PackageContentExtractor";

    /// <summary>
    ///     Name of the root <c>.github</c> folder under which every managed agent folder lives.
    /// </summary>
    private const string GitHubFolderName = ".github";

    /// <summary>
    ///     Name of the root-level release notes file within a package; never copied to disk, only
    ///     readable via <see cref="ReadReleaseNotes"/>.
    /// </summary>
    private const string ReleaseNotesEntryName = "release-notes.md";

    /// <summary>
    ///     Name of the optional root-level AGENTS.md template within a package; never copied to
    ///     disk by <see cref="Extract"/>, only readable via <see cref="ReadAgentsMdTemplate"/>.
    /// </summary>
    private const string AgentsMdEntryName = "AGENTS.md";

    /// <summary>
    ///     The four agent folders (relative to a repo root) that are blind-deleted and replaced
    ///     on every sync/upgrade, per architecture.md.
    /// </summary>
    private static readonly string[] ManagedFolders =
    [
        Path.Combine(GitHubFolderName, "agents"),
        Path.Combine(GitHubFolderName, "standards"),
        Path.Combine(GitHubFolderName, "templates"),
        Path.Combine(GitHubFolderName, "skills")
    ];

    /// <summary>
    ///     Gets the managed agent folders as package-relative paths with <c>/</c> separators
    ///     (<c>.github/agents</c>, <c>.github/standards</c>, <c>.github/templates</c>,
    ///     <c>.github/skills</c>): the single source of truth for what a package layout contains
    ///     besides its root files.
    /// </summary>
    internal static IReadOnlyList<string> LayoutFolders { get; } =
        [.. ManagedFolders.Select(folder => folder.Replace(Path.DirectorySeparatorChar, '/'))];

    /// <summary>
    ///     Gets the files read from the root of a package: the release notes and the optional
    ///     <c>AGENTS.md</c> template.
    /// </summary>
    internal static IReadOnlyList<string> LayoutRootFiles { get; } = [ReleaseNotesEntryName, AgentsMdEntryName];

    /// <summary>
    ///     Gets every path that makes up a package layout: <see cref="LayoutFolders"/> followed by
    ///     <see cref="LayoutRootFiles"/>. A source that has to fetch a package out of a larger
    ///     tree (a Git repository) takes exactly these paths and nothing else.
    /// </summary>
    internal static IReadOnlyList<string> LayoutPaths { get; } = [.. LayoutFolders, .. LayoutRootFiles];

    /// <summary>
    ///     A fixed, purely lexical stand-in for a repo root, used to apply the extraction's own
    ///     containment and managed-folder rules to a package path without any real repo (see
    ///     <see cref="GetManagedPackagePath"/>). Nothing is ever read from or written to it.
    /// </summary>
    private static readonly string ProbeRoot =
        Path.GetFullPath(Path.DirectorySeparatorChar + "agentcontrol-package-root");

    /// <summary>
    ///     Applies the extraction's membership rule to one package path: says whether
    ///     <see cref="Extract"/> would write the file into one of the four managed folders and, if
    ///     so, under what canonical package-relative path.
    /// </summary>
    /// <param name="relativePath">A path as listed by <see cref="IPackageContentReader.ListFiles"/>
    ///     (<c>/</c> separators, relative to the package content root).</param>
    /// <returns>The canonical path - <c>..</c> and <c>.</c> segments resolved, <c>/</c> separators -
    ///     of a file that falls within a managed folder; <see langword="null"/> for a file that is
    ///     not extracted (the root-level <c>release-notes.md</c> and <c>AGENTS.md</c>, anything
    ///     outside the four folders).</returns>
    /// <remarks>
    ///     Exists so that the content identity (see <c>PackageContentIdentity</c>) covers exactly the
    ///     files <see cref="Extract"/> writes, by running the very same check rather than a copy of
    ///     it: a rule that existed twice could drift, and an identity over a different set of files
    ///     than the one delivered would vouch for the wrong thing. Performs no I/O.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the path is invalid, including a
    ///     path that resolves outside the package root - the same files <see cref="Extract"/>
    ///     rejects.</exception>
    internal static string? GetManagedPackagePath(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        var destination = ResolveManagedDestination(relativePath, ProbeRoot);
        return destination is null ? null : ToPackagePath(ProbeRoot, destination);
    }

    /// <summary>
    ///     Refuses a package that holds two files at the same canonical path, or at canonical paths
    ///     that differ only in letter case.
    /// </summary>
    /// <param name="packageDescription">The package's description, for the message.</param>
    /// <param name="canonicalPaths">The canonical paths of the files that would be written into the
    ///     managed folders (see <see cref="GetManagedPackagePath"/>).</param>
    /// <remarks>
    ///     The one rule both <see cref="Extract"/> and the content identity apply. Two entries for
    ///     the same path (a zip may hold duplicate entry names), or for paths that are one file on a
    ///     case-insensitive file system (Windows, macOS), would leave what ends up in the repo
    ///     depending on the order of the entries, so such a package has no reliable identity and is
    ///     refused on every platform, as the Git source already refuses a case-colliding layout.
    ///     Only the whole path matters - two folders that differ in case but hold differently named
    ///     files do not collide.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when two paths are equal or differ only in
    ///     letter case.</exception>
    internal static void RejectCaseCollisions(string packageDescription, IEnumerable<string> canonicalPaths)
    {
        var collision = canonicalPaths
            .GroupBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Take(2).ToList())
            .FirstOrDefault(entries => entries.Count > 1);
        if (collision is null)
        {
            return;
        }

        if (string.Equals(collision[0], collision[1], StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Package '{packageDescription}' contains more than one file at '{collision[0]}', so which one is " +
                "applied would depend on their order; the package is not accepted.");
        }

        throw new InvalidOperationException(
            $"Package '{packageDescription}' contains files whose names differ only in letter case: " +
            $"'{collision[0]}' and '{collision[1]}'. They would overwrite each other on a case-insensitive file " +
            "system, so the package is not accepted.");
    }

    /// <summary>
    ///     Expresses a resolved destination as a package-relative path with <c>/</c> separators.
    /// </summary>
    /// <param name="root">The root the destination was resolved against.</param>
    /// <param name="destination">The resolved destination path.</param>
    /// <returns>The canonical package-relative path.</returns>
    private static string ToPackagePath(string root, string destination) =>
        Path.GetRelativePath(root, destination).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    ///     Validates every file path in the package, deletes the four managed folders under
    ///     <paramref name="repoRoot"/> if present, and copies the same four folders from the
    ///     package into the repo.
    /// </summary>
    /// <param name="reader">The package content to copy from. Not disposed by this method.</param>
    /// <param name="repoRoot">Absolute path to the repository root to sync.</param>
    /// <param name="logger">
    ///     Logger for extraction diagnostics, or <see langword="null"/> to fall back to
    ///     <see cref="AppLogging.Factory"/>. Resolved fresh per call rather than cached in a static
    ///     field, so tests that configure logging after this class is first touched are never stuck
    ///     with a stale no-op logger for the rest of the process.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> or
    ///     <paramref name="repoRoot"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when the package cannot be read, when a file's destination path is invalid
    ///     (including resolving outside <paramref name="repoRoot"/>), when the repo's
    ///     <c>.github</c> folder, a managed folder or a folder on a destination path is a symbolic
    ///     link or junction, when a managed folder cannot
    ///     be deleted, or when copying fails partway through. An invalid path or a linked folder is
    ///     rejected before
    ///     any managed folder is deleted, so those failure modes never leave the repo partially
    ///     upgraded (or touch anything outside it); a delete or copy failure can still do so, and
    ///     per the class remarks there is no rollback for that case.
    /// </exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread a test
    ///     has guarded (see <see cref="BlockingCallGuard"/>); nothing is read or written.</exception>
    public static void Extract(IPackageContentReader reader, string repoRoot, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(repoRoot);
        BlockingCallGuard.ThrowIfGuarded("package extract");

        var effectiveLogger = logger ?? AppLogging.Factory.CreateLogger(LoggerCategoryName);

        if (effectiveLogger.IsEnabled(LogLevel.Debug))
        {
            effectiveLogger.LogDebug(
                "Extracting package '{Package}' into repo '{RepoRoot}'", reader.Description, repoRoot);
        }

        // Step 1: list and validate the package. If it lists without error, its contents are
        // assumed good per architecture.md - integrity/authenticity checks belong to the source.
        // Step 2: resolve and validate every file's destination path up front, before anything
        // is deleted. A malformed or path-traversing entry (one that fails SafePathCombine's
        // containment check) must reject the whole upgrade before any managed folder is touched -
        // otherwise a malicious/corrupt package could blind-delete the existing managed folders
        // and then fail partway through, leaving the repo unsynced while still reporting only an
        // "ordinary" failure to callers such as RepoCardViewModel's never-block-launch sync path.
        var managedFiles = new List<(string RelativePath, string DestinationPath)>();
        foreach (var relativePath in reader.ListFiles())
        {
            var destinationPath = ResolveManagedDestination(relativePath, repoRoot);
            if (destinationPath is not null)
            {
                managedFiles.Add((relativePath, destinationPath));
            }
        }

        // Two files whose names differ only in letter case would be one file on some file systems,
        // so what the repo ends up with would depend on the entry order: refuse before deleting
        RejectCaseCollisions(
            reader.Description, managedFiles.Select(file => ToPackagePath(repoRoot, file.DestinationPath)));

        // Step 3: refuse to touch a repo whose managed-folder chain is redirected. Destination
        // containment above is purely lexical: if <repo>/.github (or a managed folder, or a
        // folder on a file's destination path) is a symbolic link or junction, the delete and
        // copy below would follow it and delete/write outside the repository. Every existing
        // component at or below the repo root is checked here, before anything is deleted, so a
        // refused extraction leaves the repo (and the link target) untouched. The repo root
        // itself may legitimately live under a linked path (for example a redirected user
        // profile) and so is never inspected, nor are components above it.
        var directoriesToCheck = ManagedFolders
            .Select(folder => PathHelpers.SafePathCombine(repoRoot, folder))
            .Concat(managedFiles.Select(file => Path.GetDirectoryName(file.DestinationPath)!))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var linked = directoriesToCheck
            .Select(directory => FindUnsafeComponent(repoRoot, directory))
            .FirstOrDefault(found => found is not null);
        if (linked is not null)
        {
            throw new InvalidOperationException(
                $"Refusing to extract package '{reader.Description}' into '{repoRoot}': '{linked}' is a " +
                "symbolic link or junction, or is not a folder (or its type could not be determined), so deleting or " +
                "writing through it could affect files outside the repository. Nothing was changed.");
        }

        // Step 4: blind-delete the four known folders (if present). Links at or below the repo
        // root were refused in step 3, so these deletes can only affect the repo's own folders.
        foreach (var folder in ManagedFolders)
        {
            DeleteManagedFolder(repoRoot, folder, effectiveLogger);
        }

        // Step 5: copy the already-validated managed files, skipping any non-managed/root-level
        // files such as release-notes.md (those were never added to managedFiles above). A
        // failure here is reported to the caller (e.g. RepoCardViewModel, which already logs it
        // with repo/package context) rather than re-logged here, to avoid double-logging.
        try
        {
            foreach (var (relativePath, destinationPath) in managedFiles)
            {
                CopyFile(reader, relativePath, destinationPath, repoRoot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(
                $"Failed to extract package '{reader.Description}' into '{repoRoot}': {ex.Message}", ex);
        }

        if (effectiveLogger.IsEnabled(LogLevel.Information))
        {
            effectiveLogger.LogInformation(
                "Extracted {EntryCount} managed file(s) from package '{Package}' into repo '{RepoRoot}'",
                managedFiles.Count, reader.Description, repoRoot);
        }
    }

    /// <summary>
    ///     Determines whether all four managed agent folders currently exist under a repo root as
    ///     ordinary (non-linked) folders.
    /// </summary>
    /// <param name="repoRoot">Absolute path to the repository root to check.</param>
    /// <returns><see langword="true"/> if every managed folder exists under
    ///     <paramref name="repoRoot"/> and neither it nor any folder between the repo root and it
    ///     is a symbolic link or junction; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     Built on the same <see cref="ManagedFolders"/> array <see cref="Extract"/> itself uses,
    ///     so the managed-folder list has a single source of truth - callers never need to
    ///     duplicate it. Does not inspect folder contents; a managed folder that exists but is
    ///     empty still counts as "existing" here. A linked folder is deliberately not "valid", so
    ///     a caller that skips syncing when the folders exist falls through to
    ///     <see cref="Extract"/>, which refuses the link with a clear error. The repo root itself
    ///     is not inspected (it may legitimately live under a linked path). Folder existence is
    ///     no longer the launch-time "in sync" test (a repo with the folders present but half of
    ///     its files missing looked synced); it is kept only as the weaker check for a pin that
    ///     records no content identity, where there is nothing to compare the files with - see
    ///     <see cref="HasInstalledFiles"/> and
    ///     <see cref="AgentPackageManagement.PackageContentIdentity.ComputeInstalledFilesIdentity"/> for the real check.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repoRoot"/> is
    ///     <see langword="null"/>.</exception>
    public static bool AllManagedFoldersExist(string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);

        return ManagedFolders.All(folder =>
        {
            var folderPath = PathHelpers.SafePathCombine(repoRoot, folder);
            return Directory.Exists(folderPath) && FindUnsafeComponent(repoRoot, folderPath) is null;
        });
    }

    /// <summary>
    ///     Determines whether at least one agent file is physically installed in a repo's four
    ///     managed folders.
    /// </summary>
    /// <param name="repoRoot">Absolute path to the repository root to check.</param>
    /// <returns><see langword="true"/> if any file exists below a managed folder, or if a managed
    ///     folder cannot be inspected safely (for example it is a link); <see langword="false"/>
    ///     when no managed folder holds a file (the folders are absent, empty or contain only empty
    ///     sub-folders) or the repo folder itself does not exist.</returns>
    /// <remarks>
    ///     This is the launch-time "nothing is installed" test: only then may the pinned package
    ///     be installed silently, because there is nothing a developer could lose. Content that
    ///     cannot be inspected (a link, an unreadable folder) is reported as installed so it is
    ///     never mistaken for an empty repo and silently overwritten - the caller's verification
    ///     then treats it as "cannot be verified" and asks. A repo folder that does not exist
    ///     reports <see langword="false"/> rather than throwing, because the launcher disables a
    ///     missing repo's card before this is reached. Read-only; stateless and thread-safe.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repoRoot"/> is
    ///     <see langword="null"/>.</exception>
    public static bool HasInstalledFiles(string repoRoot)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);

        // A missing repo has no files; the reader would otherwise refuse it
        if (!Directory.Exists(repoRoot))
        {
            return false;
        }

        using var reader = DirectoryPackageContentReader.OpenManagedFolders(repoRoot);
        try
        {
            return reader.ListFiles().Count > 0;
        }
        catch (InvalidOperationException)
        {
            // A link or unreadable folder: something is there that we cannot vouch for, so it
            // must not be treated as "nothing installed"
            return true;
        }
    }

    /// <summary>
    ///     Reads the package's root-level <c>release-notes.md</c> without copying it to disk.
    /// </summary>
    /// <param name="reader">The package content to read from. Not disposed by this method.</param>
    /// <returns>The release notes text, or <see langword="null"/> if the package has none.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the release notes cannot be
    ///     read.</exception>
    public static string? ReadReleaseNotes(IPackageContentReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.ReadText(ReleaseNotesEntryName);
    }

    /// <summary>
    ///     Reads the package's optional root-level <c>AGENTS.md</c> template without copying it to
    ///     disk.
    /// </summary>
    /// <param name="reader">The package content to read from. Not disposed by this method.</param>
    /// <returns>The template's text, or <see langword="null"/> if the package has none.</returns>
    /// <remarks>
    ///     Mirrors <see cref="ReadReleaseNotes"/>: the <c>AGENTS.md</c> file is a second optional
    ///     root-level file that <see cref="Extract"/> never copies. Callers decide whether to offer
    ///     writing this content to a repo's root, based on whether the repo already has an
    ///     <c>AGENTS.md</c> and whether the user previously declined the offer.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the template cannot be read.</exception>
    public static string? ReadAgentsMdTemplate(IPackageContentReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.ReadText(AgentsMdEntryName);
    }

    /// <summary>
    ///     Walks every existing folder from just below the repo root down to a target folder and
    ///     returns the first one that is a symbolic link, junction or other reparse point, or that
    ///     is not a folder.
    /// </summary>
    /// <param name="repoRoot">Absolute path to the repository root; it and everything above it
    ///     are deliberately not inspected, because the root may legitimately live under a linked
    ///     path (such as a redirected user profile).</param>
    /// <param name="directoryPath">The absolute folder path, inside <paramref name="repoRoot"/>,
    ///     to walk down to.</param>
    /// <returns>The path of the first unsafe component (linked or not a folder), or
    ///     <see langword="null"/> when every
    ///     existing component is an ordinary folder (or does not exist yet). A component whose
    ///     type cannot be determined (an I/O or permission failure) is reported as linked, so an
    ///     unverifiable chain is refused rather than trusted.</returns>
    private static string? FindUnsafeComponent(string repoRoot, string directoryPath)
    {
        var fullRoot = Path.GetFullPath(repoRoot);
        var relative = Path.GetRelativePath(fullRoot, Path.GetFullPath(directoryPath));

        var current = fullRoot;
        var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
        foreach (var part in relative.Split(separators, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);

            try
            {
                // File.GetAttributes does not follow a final link, so the link itself is seen;
                // a missing component means nothing deeper exists to be redirected either
                var attributes = File.GetAttributes(current);
                if (attributes.HasFlag(FileAttributes.ReparsePoint) || new DirectoryInfo(current).LinkTarget is not null)
                {
                    return current;
                }

                // An existing component that is not a folder (a file where a managed folder
                // belongs) can never be deleted or created through, so it is refused up front
                // rather than after other managed folders have been deleted
                if (!attributes.HasFlag(FileAttributes.Directory))
                {
                    return current;
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    ///     Blind-deletes a single managed folder under a repo root, if it currently exists.
    /// </summary>
    /// <param name="repoRoot">Absolute path to the repository root.</param>
    /// <param name="relativeFolder">The managed folder's path relative to the repo root.</param>
    /// <param name="logger">Logger for delete diagnostics, already resolved by the caller.</param>
    /// <exception cref="InvalidOperationException">Thrown when the folder exists but cannot be
    ///     deleted.</exception>
    private static void DeleteManagedFolder(string repoRoot, string relativeFolder, ILogger logger)
    {
        var folderPath = PathHelpers.SafePathCombine(repoRoot, relativeFolder);

        if (!Directory.Exists(folderPath))
        {
            return;
        }

        try
        {
            Directory.Delete(folderPath, recursive: true);

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Deleted managed folder '{FolderPath}'", folderPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not re-logged here at Error level: the caller (Extract) wraps and rethrows this as
            // an InvalidOperationException, and its own caller (e.g. RepoCardViewModel) already
            // logs that failure with richer repo/package context.
            throw new InvalidOperationException($"Failed to delete folder '{folderPath}': {ex.Message}", ex);
        }
    }

    /// <summary>
    ///     Resolves a single package file's destination path if it falls within one of the four
    ///     managed folders, validating that path but not yet writing anything to disk.
    /// </summary>
    /// <param name="relativePath">The file's package-relative path using <c>/</c> separators.</param>
    /// <param name="repoRoot">Absolute path to the repository root.</param>
    /// <returns>
    ///     The file's absolute destination path if it falls within a managed folder; otherwise
    ///     <see langword="null"/> (a file that does not resolve inside any managed folder,
    ///     including root-level files like <c>release-notes.md</c>).
    /// </returns>
    /// <exception cref="InvalidOperationException">Thrown when the path is invalid, including
    ///     resolving outside <paramref name="repoRoot"/>.</exception>
    private static string? ResolveManagedDestination(string relativePath, string repoRoot)
    {
        // Package paths always use '/' regardless of platform; normalize before combining.
        var nativeRelativePath = relativePath.Replace('/', Path.DirectorySeparatorChar);

        // PathHelpers.SafePathCombine is the single source of truth for containment validation
        // (see its own doc remarks); it throws ArgumentException/NotSupportedException both when
        // the path would resolve outside repoRoot and for other malformed-path failures, so the
        // original message is preserved here rather than assuming every failure is a traversal.
        string destinationPath;
        try
        {
            destinationPath = PathHelpers.SafePathCombine(repoRoot, nativeRelativePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException(
                $"Package entry '{relativePath}' has an invalid destination path: {ex.Message}", ex);
        }

        // The managed-folder membership check must run against the *canonical* (".."-resolved)
        // relative path, not the raw package-supplied one: a crafted entry such as
        // ".github/agents/../../outside.txt" textually starts with a managed-folder prefix but
        // resolves elsewhere. Deriving the relative path from the already-validated
        // destinationPath closes that gap.
        var canonicalRelativePath = Path.GetRelativePath(Path.GetFullPath(repoRoot), destinationPath);
        return IsInsideManagedFolder(canonicalRelativePath) ? destinationPath : null;
    }

    /// <summary>
    ///     Copies a single package file to an already-validated destination path, creating any
    ///     missing parent directories first.
    /// </summary>
    /// <param name="reader">The package content to read from.</param>
    /// <param name="relativePath">The file's package-relative path.</param>
    /// <param name="destinationPath">The destination path, as previously resolved and validated by
    ///     <see cref="ResolveManagedDestination"/>.</param>
    /// <param name="repoRoot">Absolute path to the repository root.</param>
    /// <exception cref="InvalidOperationException">Thrown when the destination is not inside
    ///     <paramref name="repoRoot"/> (defense in depth; already validated by
    ///     <see cref="ResolveManagedDestination"/>) or the package file cannot be read.</exception>
    private static void CopyFile(IPackageContentReader reader, string relativePath, string destinationPath, string repoRoot)
    {
        var fullRoot = Path.GetFullPath(repoRoot);
        var rootWithSeparator = Path.EndsInDirectorySeparator(fullRoot)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        var fullDestination = Path.GetFullPath(destinationPath);
        if (!fullDestination.StartsWith(rootWithSeparator, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Package entry '{relativePath}' resolves outside the repository root.");
        }

        var destinationDirectory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(destinationDirectory))
        {
            // Defense in depth: re-verify the chain just before creating directories and writing,
            // in case a link appeared after the up-front check in Extract
            var linked = FindUnsafeComponent(fullRoot, destinationDirectory);
            if (linked is not null)
            {
                throw new InvalidOperationException(
                    $"Package entry '{relativePath}' would be written through '{linked}', which is a " +
                    "symbolic link or junction, or is not a folder (or its type could not be determined).");
            }

            Directory.CreateDirectory(destinationDirectory);
        }

        using var source = reader.OpenRead(relativePath);

        // FileMode.Create follows a link at the destination, so a link there (planted after the
        // folders were checked) would redirect the write outside the repository; checked
        // immediately before the file is opened to keep the window as small as it can be
        var destinationInfo = new FileInfo(fullDestination);
        if (destinationInfo.LinkTarget is not null ||
            (destinationInfo.Exists && destinationInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new InvalidOperationException(
                $"Package entry '{relativePath}' would be written through '{fullDestination}', which is a " +
                "symbolic link or other reparse point.");
        }

        using var target = new FileStream(fullDestination, FileMode.Create, FileAccess.Write);
        source.CopyTo(target);
    }

    /// <summary>
    ///     Determines whether a package-relative path falls within one of the four managed folders.
    /// </summary>
    /// <param name="relativePath">A path relative to the repo root, using OS directory
    ///     separators.</param>
    /// <returns><see langword="true"/> if the path is inside a managed folder; otherwise
    ///     <see langword="false"/>.</returns>
    private static bool IsInsideManagedFolder(string relativePath) =>
        ManagedFolders.Any(folder =>
            relativePath.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal));
}
