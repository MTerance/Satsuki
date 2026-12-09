using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Application.Services.Media;
using AkibaQuiz.Contracts.Models.Media;

using Microsoft.Extensions.Logging;

namespace AkibaQuiz.Infrastructure.Media.Processing;

public sealed class MediaTemporaryFileService
    : IMediaTemporaryFileService
{
    private static readonly SemaphoreSlim WorkspaceGate =
        new(2, 2);

    private readonly string _tempRoot;

    private readonly long _maxSourceBytes;

    private readonly ILogger<MediaTemporaryFileService>
        _logger;


    public MediaTemporaryFileService(
        MediaProcessingOptions options,
        ILogger<MediaTemporaryFileService> logger)
    {
        MediaProcessingOptionsValidator.Validate(options);

        ArgumentNullException.ThrowIfNull(logger);

        if (string.IsNullOrWhiteSpace(options.TempPath) ||
            !Path.IsPathFullyQualified(options.TempPath))
        {
            throw new ArgumentException(
                "Le répertoire temporaire doit être absolu.");
        }

        _tempRoot = Path.GetFullPath(options.TempPath);

        _maxSourceBytes = options.MaxSourceBytes;

        _logger = logger;
    }

    public async Task<IMediaTemporaryWorkspace> CreateAsync(
    string orchardPath,
    CancellationToken ct = default)
    {
        if (!MediaPathValidator.TryNormalize(
                orchardPath,
                out var normalizedPath) ||

            QuizMediaRules.GetMediaType(normalizedPath) is null)
        {
            throw new ArgumentException(
                "Chemin multimédia invalide.",
                nameof(orchardPath));
        }

        var extension =
            Path.GetExtension(normalizedPath)
                .ToLowerInvariant();

        await WorkspaceGate.WaitAsync(ct);

        string? workspacePath = null;

        try
        {
            ct.ThrowIfCancellationRequested();

            EnsurePrivateDirectory(_tempRoot);

            workspacePath = Path.Combine(
                _tempRoot,
                "job-" + Guid.NewGuid().ToString("N"));

            if (Directory.Exists(workspacePath) ||
                File.Exists(workspacePath))
            {
                workspacePath = null;

                throw new IOException(
                    "Impossible de réserver un espace temporaire.");
            }

            if (OperatingSystem.IsLinux())
            {
                Directory.CreateDirectory(
                    workspacePath,
                    UnixFileMode.UserRead |
                    UnixFileMode.UserWrite |
                    UnixFileMode.UserExecute);
            }
            else
            {
                Directory.CreateDirectory(workspacePath);
            }

            ct.ThrowIfCancellationRequested();

            return new TemporaryWorkspace(
                workspacePath,
                extension,
                _maxSourceBytes,
                _logger);
        }
        catch
        {
            try
            {
                if (workspacePath is not null)
                {
                    DeleteWorkspace(
                        workspacePath,
                        _logger);
                }
            }
            finally
            {
                WorkspaceGate.Release();
            }

            throw;
        }
    }


    #region helpers

    private static void DeleteWorkspace(
    string path,
    ILogger logger)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(
                    path,
                    recursive: true);
            }
        }
        catch (Exception ex)
            when (ex is IOException or
                  UnauthorizedAccessException)
        {
            logger.LogWarning(
                ex,
                "MEDIA TEMP CLEANUP FAILED");
        }
    }

    private static void EnsurePrivateDirectory(
    string path)
    {
        Directory.CreateDirectory(path);

        var attributes = File.GetAttributes(path);

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException(
                "Les liens symboliques ne sont pas autorisés.");
        }

        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        }
    }

    private sealed class TemporaryWorkspace
    : IMediaTemporaryWorkspace
    {
        private readonly string _directory;

        private readonly long _maxSourceBytes;

        private readonly ILogger _logger;

        private int _disposed;


        public string SourcePath { get; }

        public string ThumbnailPath { get; }


        public TemporaryWorkspace(
            string directory,
            string extension,
            long maxSourceBytes,
            ILogger logger)
        {
            _directory = directory;

            _maxSourceBytes = maxSourceBytes;

            _logger = logger;

            SourcePath = Path.Combine(
                directory,
                "source" + extension);

            ThumbnailPath = Path.Combine(
                directory,
                "thumbnail.webp");
        }


        public async Task<bool> CopySourceAsync(
            Stream source,
            long expectedSizeBytes,
            CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(
                Volatile.Read(ref _disposed) != 0,
                this);

            ArgumentNullException.ThrowIfNull(source);

            ct.ThrowIfCancellationRequested();

            if (!source.CanRead)
            {
                throw new ArgumentException(
                    "Le flux source doit être lisible.");
            }

            if (expectedSizeBytes <= 0 ||
                expectedSizeBytes > _maxSourceBytes)
            {
                return false;
            }

            await using var destination = new FileStream(
                SourcePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                options:
                    FileOptions.Asynchronous |
                    FileOptions.SequentialScan);

            var buffer = new byte[81920];

            long copiedBytes = 0;

            while (true)
            {
                var count = await source.ReadAsync(
                    buffer.AsMemory(),
                    ct);

                if (count == 0)
                {
                    break;
                }

                // Contrôler les octets réellement lus.

                if (count > expectedSizeBytes - copiedBytes)
                {
                    return false;
                }

                await destination.WriteAsync(
                    buffer.AsMemory(0, count),
                    ct);

                copiedBytes += count;
            }

            if (copiedBytes != expectedSizeBytes)
            {
                return false;
            }

            await destination.FlushAsync(ct);

            return true;
        }


        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(
                    ref _disposed,
                    1) != 0)
            {
                return ValueTask.CompletedTask;
            }

            try
            {
                DeleteWorkspace(
                    _directory,
                    _logger);
            }
            finally
            {
                WorkspaceGate.Release();
            }

            return ValueTask.CompletedTask;
        }

        public Stream OpenThumbnailRead()
        {
            ObjectDisposedException.ThrowIf(
                Volatile.Read(ref _disposed) != 0,
                this);

            return new FileStream(
                ThumbnailPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 8192,
                options:
                    FileOptions.Asynchronous |
                    FileOptions.SequentialScan);
        }
    }

    #endregion
}