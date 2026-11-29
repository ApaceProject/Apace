using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Apace.LauncherUI.Controllers;

/// <summary>
/// File access to the server's data directories: browse, download, in-place editing of
/// text files (a small extension whitelist plus a legacy exact-path allow-list), uploads
/// into browsed directories and deletion of single files (or empty directories). Every
/// path is resolved against a fixed root with a traversal and symlink-escape guard.
/// </summary>
[ApiController]
[Authorize(Policy = Permissions.ViewFiles)]
[Route("api/files")]
internal sealed class FilesController : ControllerBase
{
    /// <summary>Maximum number of characters returned by the view endpoint (the file is truncated beyond it).</summary>
    internal const long MaxViewBytes = 512 * 1024;

    /// <summary>Matches the [RequestSizeLimit] of the save endpoint (transport ceiling; the editor itself is capped at <see cref="MaxEditBytes"/>).</summary>
    internal const int MaxSaveBytes = 2_000_000;

    /// <summary>Maximum file size the editor opens or saves (larger files stay download-only).</summary>
    internal const long MaxEditBytes = 1024 * 1024;

    /// <summary>Matches the [RequestSizeLimit] of the upload endpoint (same cap as PatcherController).</summary>
    internal const long MaxUploadBytes = 3L * 1024 * 1024 * 1024;

    private const int MaxBackupsPerFile = 3;

    // The panel's own working directory (config.json lives there). Program.cs resolves its
    // other roots (../components, ../staticdata, ../data) against this same directory, and
    // PatcherService can change the working directory mid-flight, so it is captured once
    // at startup like the rest of them.
    private static readonly string LauncherDir = Path.GetFullPath(".");

    private static readonly Dictionary<string, string> RootDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["launcher"] = LauncherDir,
        ["components"] = Program.ProgramsDir,
        ["staticdata"] = Program.StaticDataDir,
        ["data"] = Program.DataDir,
        ["persistent_fabric"] = Program.PersistentFabricDir,
    };

    // Editing is limited to exact (root, relative path) pairs. api_config.json contains
    // secrets, so only owners with files.edit ever see it editable. config.json is a
    // bind-mounted FILE in docker (no rename-into-place), so saves rewrite it in place.
    private static readonly HashSet<string> EditableFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "launcher|config.json",
        "components|api_config.json",
        "persistent_fabric|server.properties",
        "staticdata|server_template_dir/eula.txt",
    };

    // Viewing is for text configs; these extensions are always binaries here (jars,
    // databases, images, native libraries...). They stay downloadable.
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jar", ".db", ".zip", ".png", ".jpg", ".jpeg", ".gif", ".so", ".dll", ".exe", ".bin", ".ico", ".pdf", ".7z", ".gz", ".woff", ".woff2", ".ttf",
    };

    // Everything on this whitelist can be opened in the editor and saved back in place,
    // wherever it lives under a root (configs, logs, data packs' .mcmeta files, ...).
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".json", ".yml", ".yaml", ".properties", ".log", ".md", ".xml", ".csv", ".mcmeta", ".toml", ".ini", ".cfg", ".conf",
    };

    /// <summary>Legacy exact (root, path) allow-list - kept alongside the extension whitelist for compatibility.</summary>
    internal static bool IsEditable(string root, string relativePath)
        => EditableFiles.Contains($"{root}|{Normalize(relativePath)}");

    /// <summary>True when the file name's extension is on the text whitelist (editor + save use this).</summary>
    internal static bool IsTextFile(string fileName)
        => TextExtensions.Contains(Path.GetExtension(fileName));

    [HttpGet("list")]
    public IActionResult List([FromQuery] string? root, [FromQuery] string? path)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        if (!Directory.Exists(fullPath))
        {
            return System.IO.File.Exists(fullPath)
                ? BadRequest("The requested path is a file, not a directory.")
                : NotFound($"Directory does not exist: {fullPath}");
        }

        try
        {
            var entries = new List<FileEntry>();

            foreach (var fileSystemEntry in Directory.EnumerateFileSystemEntries(fullPath))
            {
                var info = new FileInfo(fileSystemEntry);
                var isDir = (info.Attributes & FileAttributes.Directory) != 0;
                entries.Add(new FileEntry(
                    Path.GetFileName(fileSystemEntry),
                    isDir,
                    isDir ? 0 : info.Length,
                    info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
            }

            entries.Sort(static (a, b) =>
            {
                var directoryCompare = b.IsDir.CompareTo(a.IsDir);
                return directoryCompare != 0 ? directoryCompare : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return Ok(entries);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Listing directory failed: {Directory}", fullPath);
            return Problem($"Could not list the directory: {ex.Message}");
        }
    }

    [HttpGet("view")]
    public IActionResult View([FromQuery] string? root, [FromQuery] string? path)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound(Directory.Exists(fullPath) ? "The requested path is a directory." : "File does not exist.");
        }

        var extension = Path.GetExtension(fullPath);
        if (BinaryExtensions.Contains(extension))
        {
            return BadRequest($"'{Path.GetFileName(fullPath)}' is a binary file ({extension}) - use download instead.");
        }

        try
        {
            // FileShare.ReadWrite: config files are written by the running services.
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            var buffer = new char[MaxViewBytes];
            var read = reader.ReadBlock(buffer, 0, buffer.Length);
            var content = new string(buffer, 0, read);
            var truncated = reader.Peek() != -1;

            if (content.Contains('\0'))
            {
                return BadRequest($"'{Path.GetFileName(fullPath)}' does not look like a text file - use download instead.");
            }

            return Ok(new ViewResultDto(content, truncated, new FileInfo(fullPath).Length, fullPath));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading file failed: {File}", fullPath);
            return Problem($"Could not read the file: {ex.Message}");
        }
    }

    /// <summary>
    /// Raw text for the editor: unlike <see cref="View"/> it refuses files that are too
    /// big to edit instead of truncating them, so a save can never silently drop content.
    /// Read as-is (UTF-8 text, line endings and BOM untouched); written back as-is.
    /// </summary>
    [HttpGet("content")]
    public IActionResult Content([FromQuery] string? root, [FromQuery] string? path)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound(Directory.Exists(fullPath) ? "The requested path is a directory." : "File does not exist.");
        }

        var fileName = Path.GetFileName(fullPath);
        if (!IsTextFile(fileName) && !IsEditable(root!, path!))
        {
            return BadRequest($"'{fileName}' is not a text file the editor can open (allowed: {string.Join(", ", TextExtensions.OrderBy(static e => e, StringComparer.OrdinalIgnoreCase))}) - use download instead.");
        }

        var length = new FileInfo(fullPath).Length;
        if (length > MaxEditBytes)
        {
            return BadRequest($"'{fileName}' is too big to edit ({FormatSize(length)}; the editor is limited to {FormatSize(MaxEditBytes)}) - use download instead.");
        }

        try
        {
            // FileShare.ReadWrite: config files are written by the running services.
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var content = reader.ReadToEnd();

            if (content.Contains('\0'))
            {
                return BadRequest($"'{fileName}' does not look like a text file - use download instead.");
            }

            return Content(content, "text/plain", Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading file content failed: {File}", fullPath);
            return Problem($"Could not read the file: {ex.Message}");
        }
    }

    [HttpGet("download")]
    public IActionResult Download([FromQuery] string? root, [FromQuery] string? path)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound(Directory.Exists(fullPath) ? "The requested path is a directory." : "File does not exist.");
        }

        // Same reasoning as PatcherController.Download: stream immediately, let the
        // browser resume on hiccups and keep reverse proxies from buffering the body.
        Response.Headers.Append("X-Accel-Buffering", "no");

        return PhysicalFile(fullPath, "application/octet-stream", fileDownloadName: Path.GetFileName(fullPath), enableRangeProcessing: true);
    }

    [HttpPost("save")]
    [Authorize(Policy = Permissions.EditFiles)]
    [RequestSizeLimit(MaxSaveBytes)]
    public async Task<IActionResult> Save([FromQuery] string? root, [FromQuery] string? path, [FromBody] SaveRequestDto? request, CancellationToken cancellationToken)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return BadRequest("A relative file path is required.");
        }

        if (!IsEditable(root!, path) && !IsTextFile(path))
        {
            return BadRequest("This file is not editable through the panel - editing is limited to text files (txt, json, yml, yaml, properties, log, md, xml, csv, mcmeta, toml, ini, cfg, conf).");
        }

        if (request is null || request.Content is null)
        {
            return BadRequest("Missing 'content' in the request body.");
        }

        if (request.Content.Length > MaxEditBytes)
        {
            return BadRequest($"The content exceeds the {FormatSize(MaxEditBytes)} edit limit - use upload for bigger files.");
        }

        try
        {
            var backupName = CreateBackup(fullPath);

            // Written in place on purpose: config.json is a bind-mounted FILE in docker,
            // so the temp-file + File.Move dance other configs can use would break it
            // (same approach as Settings.SaveAsync).
            await System.IO.File.WriteAllTextAsync(fullPath, request.Content, Encoding.UTF8, cancellationToken);

            Log.Information("File saved through the panel: {File} (backup: {Backup}, {Bytes} bytes)",
                fullPath, backupName ?? "none", request.Content.Length);

            return Ok(new SaveResultDto(backupName, new FileInfo(fullPath).Length));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Saving file failed: {File}", fullPath);
            return Problem($"Could not save the file: {ex.Message}");
        }
    }

    /// <summary>
    /// Streams an uploaded file from the browser straight into the requested directory
    /// (overwriting an existing file with the same name). Same raw-body + X-File-Name
    /// pattern as PatcherController.Upload: the browser streams the body, the panel never
    /// buffers it in memory or via the Blazor circuit.
    /// </summary>
    [HttpPost("upload")]
    [Authorize(Policy = Permissions.EditFiles)]
    [RequestSizeLimit(MaxUploadBytes)]
    public async Task<IActionResult> Upload([FromQuery] string? root, [FromQuery] string? dir, CancellationToken cancellationToken)
    {
        if (!TryResolvePath(root, dir, out var fullDir, out var error))
        {
            return BadRequest(error);
        }

        if (!Directory.Exists(fullDir))
        {
            return System.IO.File.Exists(fullDir)
                ? BadRequest("The requested path is a file, not a directory.")
                : NotFound($"Directory does not exist: {fullDir}");
        }

        // Untrusted name: strip any directory components ("../", absolute paths, drive
        // letters) and keep only the final segment, then reject the leftovers that are
        // not plain file names.
        var fileName = Path.GetFileName(WebUtility.UrlDecode(
            Request.Headers.TryGetValue("X-File-Name", out var headerValues) ? headerValues.ToString() : "").Replace('\\', '/'));

        if (fileName.Length == 0 || fileName is "." or "..")
        {
            return BadRequest("A valid file name (X-File-Name header) is required.");
        }

        if (!TryResolvePath(root, $"{Normalize(dir!)}/{fileName}", out var targetPath, out var targetError))
        {
            return BadRequest(targetError);
        }

        try
        {
            var overwritten = System.IO.File.Exists(targetPath);
            long totalBytes;

            await using (var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long total = 0;

                int bytesRead;
                while ((bytesRead = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += bytesRead;

                    if (total > MaxUploadBytes)
                    {
                        throw new InvalidOperationException($"The file exceeds the {FormatSize(MaxUploadBytes)} upload limit.");
                    }

                    await stream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                }
            }

            totalBytes = new FileInfo(targetPath).Length;
            Log.Information("File uploaded through the panel: {File} ({Bytes} bytes, overwrite: {Overwritten})", targetPath, totalBytes, overwritten);

            return Ok(new UploadResultDto(fileName, totalBytes, overwritten));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            // the client aborted mid-body (or the file was too large) - like the patcher
            // upload, the partial result stays on disk and the error goes back as text
            Log.Warning(ex, "Uploading file failed: {Directory}", fullDir);
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Uploading file failed: {Directory}", fullDir);
            return Problem($"Could not upload the file: {ex.Message}");
        }
    }

    /// <summary>
    /// Deletes a single file, or an empty directory, under a browsed root. The root
    /// itself can never be deleted; non-empty directories are refused (deletion stays
    /// limited to individual files, an empty directory may go too). No allow-list on
    /// purpose - the EditFiles permission is the gate, the path guard is the same as
    /// everywhere else in this controller.
    /// </summary>
    [HttpPost("delete")]
    [Authorize(Policy = Permissions.EditFiles)]
    public IActionResult Delete([FromQuery] string? root, [FromQuery] string? path)
    {
        if (!TryResolvePath(root, path, out var fullPath, out var error))
        {
            return BadRequest(error);
        }

        // "", "." and friends all resolve onto the root itself - the one entry that must
        // always survive.
        if (RootDirectories.TryGetValue(root!, out var rootDirectory) &&
            string.Equals(fullPath, rootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("The selected root itself cannot be deleted.");
        }

        if (!System.IO.File.Exists(fullPath) && !Directory.Exists(fullPath))
        {
            return NotFound("File does not exist.");
        }

        var isDirectory = !System.IO.File.Exists(fullPath);

        try
        {
            if (isDirectory)
            {
                if (Directory.EnumerateFileSystemEntries(fullPath).Any())
                {
                    return BadRequest("The directory is not empty - only single files (and empty directories) can be deleted through the panel.");
                }

                Directory.Delete(fullPath, recursive: false);
            }
            else
            {
                System.IO.File.Delete(fullPath);
            }

            Log.Information("File deleted through the panel: {File} (directory: {IsDirectory})", fullPath, isDirectory);

            return Ok(new DeleteResultDto(Path.GetFileName(fullPath), isDirectory));
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Deleting file failed: {File}", fullPath);
            return Problem($"Could not delete the file: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies the current file to "&lt;name&gt;.bak-yyyyMMddHHmmss" next to it and prunes
    /// older backups so only the newest <see cref="MaxBackupsPerFile"/> remain.
    /// Returns the backup file name, or null when the file does not exist yet.
    /// </summary>
    private static string? CreateBackup(string fullPath)
    {
        var file = new FileInfo(fullPath);

        if (!file.Exists)
        {
            return null;
        }

        var prefix = file.Name + ".bak-";
        var backupPath = Path.Combine(file.Directory!.FullName, prefix + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));

        file.CopyTo(backupPath, overwrite: true);

        foreach (var stale in file.Directory
                     .EnumerateFiles(prefix + "*")
                     .Where(candidate => candidate.Name.StartsWith(prefix, StringComparison.Ordinal))
                     .OrderByDescending(candidate => candidate.Name, StringComparer.Ordinal)
                     .Skip(MaxBackupsPerFile))
        {
            try
            {
                stale.Delete();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not delete stale backup: {File}", stale.FullName);
            }
        }

        return Path.GetFileName(backupPath);
    }

    /// <summary>
    /// Maps a root name plus an untrusted relative path onto a path that is guaranteed
    /// to stay inside the root: absolute inputs and '..' are rejected up front, the
    /// combination is fully re-resolved and re-checked, and every path segment is
    /// resolved through symlinks so a link cannot point outside the root.
    /// </summary>
    private static bool TryResolvePath(string? root, string? relativePath, out string fullPath, out string? error)
    {
        fullPath = "";
        error = null;

        if (string.IsNullOrWhiteSpace(root))
        {
            error = "The 'root' query parameter is required.";
            return false;
        }

        if (!RootDirectories.TryGetValue(root, out var rootDirectory))
        {
            error = $"Unknown root '{root}'. Valid roots: {string.Join(", ", RootDirectories.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase))}.";
            return false;
        }

        relativePath = Normalize(relativePath ?? "");

        if (relativePath.Contains('\0'))
        {
            error = "Path contains an invalid character.";
            return false;
        }

        if (Path.IsPathRooted(relativePath))
        {
            error = "Absolute paths are not allowed - use a path relative to the selected root.";
            return false;
        }

        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Contains(".."))
        {
            error = "'..' is not allowed - use a path relative to the selected root.";
            return false;
        }

        string combined;
        try
        {
            combined = Path.GetFullPath(Path.Combine([rootDirectory, .. segments]));
        }
        catch (Exception ex)
        {
            error = $"Invalid path: {ex.Message}";
            return false;
        }

        if (!IsInsideRoot(combined, rootDirectory))
        {
            error = "Path escapes the selected root.";
            return false;
        }

        // A symlink anywhere on the way (directory in the middle or the file itself)
        // must not be able to lead outside the root.
        try
        {
            var probe = rootDirectory;
            foreach (var segment in segments)
            {
                probe = Path.Combine(probe, segment);

                if (ResolveLinkTarget(probe) is { } linkTarget && !IsInsideRoot(linkTarget, rootDirectory))
                {
                    error = "Path escapes the selected root through a symbolic link.";
                    return false;
                }
            }
        }
        catch (Exception ex)
        {
            error = $"Could not resolve the path: {ex.Message}";
            return false;
        }

        fullPath = combined;
        return true;
    }

    private static string? ResolveLinkTarget(string path)
    {
        FileSystemInfo? info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);

        // Missing paths (a config file that does not exist yet) have no link target;
        // without this check ResolveLinkTarget would throw FileNotFoundException.
        if (!info.Exists)
        {
            return null;
        }

        try
        {
            return info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // deleted between the Exists check and the resolution
            return null;
        }
    }

    private static bool IsInsideRoot(string path, string rootDirectory)
    {
        var full = Path.GetFullPath(path);
        return string.Equals(full, rootDirectory, StringComparison.OrdinalIgnoreCase)
               || full.StartsWith(rootDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string relativePath)
        => relativePath.Replace('\\', '/');

    private static string FormatSize(long bytes)
        => bytes switch
        {
            >= 1L << 30 => $"{bytes / (double)(1L << 30):F1} GB",
            >= 1L << 20 => $"{bytes / (double)(1L << 20):F1} MB",
            >= 1L << 10 => $"{bytes / (double)(1L << 10):F1} KB",
            _ => $"{bytes} B"
        };

    internal sealed record FileEntry(string Name, bool IsDir, long Size, string Mtime);

    internal sealed record ViewResultDto(string Content, bool Truncated, long Size, string FullPath);

    internal sealed record SaveRequestDto(string? Content);

    internal sealed record SaveResultDto(string? BackupName, long Size);

    internal sealed record UploadResultDto(string FileName, long Size, bool Overwritten);

    internal sealed record DeleteResultDto(string FileName, bool WasDirectory);
}
