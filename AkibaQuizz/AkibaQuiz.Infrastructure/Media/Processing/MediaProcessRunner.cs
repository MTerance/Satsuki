using System.ComponentModel;
using System.Diagnostics;
using System.Text;

using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Infrastructure.Media.Processing;

public sealed class MediaProcessRunner
{
    // ========================================
    // LIMITE DE CONCURRENCE COMMUNE
    // ========================================

    private static readonly object GateLock = new();

    private static SemaphoreSlim? SharedGate;

    private static int SharedLimit;


    // ========================================
    // CONFIGURATION
    // ========================================

    private readonly SemaphoreSlim _processGate;

    private readonly string _ffmpegPath;

    private readonly string _ffprobePath;

    private readonly int _metadataTimeout;

    private readonly int _thumbnailTimeout;

    private readonly int _maxOutputBytes;


    // ========================================
    // CONSTRUCTEUR
    // ========================================

    public MediaProcessRunner(
        MediaProcessingOptions options)
    {
        MediaProcessingOptionsValidator.Validate(
            options);

        _ffmpegPath =
            options.FFmpegPath;

        _ffprobePath =
            options.FFprobePath;

        _metadataTimeout =
            options.MetadataTimeoutSeconds;

        _thumbnailTimeout =
            options.ThumbnailTimeoutSeconds;

        _maxOutputBytes =
            options.MaxProcessOutputBytes;

        _processGate = GetSharedGate(
            options.MaxConcurrentProcesses);
    }

    public async Task<MediaProcessResult> RunAsync(
    MediaProcessTool tool,
    IReadOnlyList<string> arguments,
    CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. SELECTION DE L'EXECUTABLE
        // ========================================

        var (executable, timeoutSeconds) = tool switch
        {
            MediaProcessTool.FFmpeg =>
                (_ffmpegPath, _thumbnailTimeout),

            MediaProcessTool.FFprobe =>
                (_ffprobePath, _metadataTimeout),

            _ => throw new ArgumentOutOfRangeException(
                nameof(tool))
        };


        // ========================================
        // 2. ATTENTE D'UNE PLACE DISPONIBLE
        // ========================================

        await _processGate.WaitAsync(ct);

        var releaseSlot = true;

        try
        {
            ct.ThrowIfCancellationRequested();

            var stopwatch = Stopwatch.StartNew();


            // ====================================
            // 3. CONFIGURATION DU TIMEOUT
            // ====================================

            using var timeout =
                new CancellationTokenSource(
                    TimeSpan.FromSeconds(timeoutSeconds));

            using var linked =
                CancellationTokenSource
                    .CreateLinkedTokenSource(
                        ct,
                        timeout.Token);


            // ====================================
            // 4. CREATION DU PROCESSUS
            // ====================================

            using var process = new Process
            {
                StartInfo = CreateStartInfo(
                    tool,
                    executable,
                    arguments)
            };

            var started = false;

            Stream? outputStream = null;

            Stream? errorStream = null;

            Task? completion = null;

            var outputLimit =
                new TaskCompletionSource<bool>(
                    TaskCreationOptions
                        .RunContinuationsAsynchronously);

            try
            {
                linked.Token.ThrowIfCancellationRequested();


                // =================================
                // 5. DEMARRAGE
                // =================================

                try
                {
                    started = process.Start();
                }
                catch (Win32Exception)
                {
                    return new MediaProcessResult
                    {
                        ErrorCode =
                            "ProcessorUnavailable",

                        Elapsed =
                            stopwatch.Elapsed
                    };
                }

                if (!started)
                {
                    return new MediaProcessResult
                    {
                        ErrorCode =
                            "ProcessorUnavailable",

                        Elapsed =
                            stopwatch.Elapsed
                    };
                }

                // Ne restituer la place qu'après
                // confirmation de l'arrêt du processus.

                releaseSlot = false;

                process.StandardInput.Close();


                // =================================
                // 6. LECTURE DES DEUX FLUX
                // =================================

                outputStream =
                    process.StandardOutput.BaseStream;

                errorStream =
                    process.StandardError.BaseStream;

                var stdoutTask = ReadBoundedAsync(
                    outputStream,
                    _maxOutputBytes,
                    outputLimit,
                    linked.Token);

                var stderrTask = ReadBoundedAsync(
                    errorStream,
                    _maxOutputBytes,
                    outputLimit,
                    linked.Token);

                var exitTask =
                    process.WaitForExitAsync(
                        linked.Token);

                completion = Task.WhenAll(
                    exitTask,
                    stdoutTask,
                    stderrTask);


                // =================================
                // 7. ATTENTE DE LA TERMINAISON
                // =================================

                await Task.WhenAny(
                        completion,
                        outputLimit.Task)
                    .WaitAsync(linked.Token);

                ct.ThrowIfCancellationRequested();


                // =================================
                // 8. LIMITE DES SORTIES
                // =================================

                if (outputLimit.Task.IsCompleted)
                {
                    return new MediaProcessResult
                    {
                        ErrorCode =
                            "ProcessOutputLimitExceeded",

                        Elapsed =
                            stopwatch.Elapsed
                    };
                }

                await completion;

                ct.ThrowIfCancellationRequested();


                // =================================
                // 9. CONSTRUCTION DU RESULTAT
                // =================================

                var exitCode = process.ExitCode;

                return new MediaProcessResult
                {
                    ExitCode = exitCode,

                    StandardOutput =
                        await stdoutTask,

                    StandardError =
                        await stderrTask,

                    Elapsed =
                        stopwatch.Elapsed,

                    ErrorCode =
                        exitCode == 0
                            ? null
                            : "ProcessFailed"
                };
            }


            // ====================================
            // 10. ANNULATION DE L'APPELANT
            // ====================================

            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                ct.ThrowIfCancellationRequested();

                throw;
            }


            // ====================================
            // 11. TIMEOUT
            // ====================================

            catch (OperationCanceledException)
                when (timeout.IsCancellationRequested)
            {
                return new MediaProcessResult
                {
                    ErrorCode =
                        "ProcessingTimeout",

                    Elapsed =
                        stopwatch.Elapsed
                };
            }


            // ====================================
            // 12. LIBERATION DES RESSOURCES
            // ====================================

            finally
            {
                linked.Cancel();

                try
                {
                    if (started)
                    {
                        await StopProcessAsync(process);

                        releaseSlot = true;
                    }
                }
                finally
                {
                    outputStream?.Dispose();

                    errorStream?.Dispose();

                    if (completion is not null)
                    {
                        await ObserveCompletionAsync(
                            completion);
                    }
                }
            }
        }


        // ========================================
        // 13. RESTITUTION DE LA PLACE
        // ========================================

        finally
        {
            if (releaseSlot)
            {
                _processGate.Release();
            }
        }
    }


    private static SemaphoreSlim GetSharedGate(
        int limit)
    {
        lock (GateLock)
        {
            if (SharedGate is null)
            {
                SharedGate = new SemaphoreSlim(
                    limit,
                    limit);

                SharedLimit = limit;
            }
            else if (SharedLimit != limit)
            {
                throw new InvalidOperationException(
                    "La limite de concurrence multimédia " +
                    "doit être identique pour tous les tenants.");
            }

            return SharedGate;
        }
    }

    private static ProcessStartInfo CreateStartInfo(
    MediaProcessTool tool,
    string executable,
    IReadOnlyList<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,

            UseShellExecute = false,

            CreateNoWindow = true,

            RedirectStandardInput = true,

            RedirectStandardOutput = true,

            RedirectStandardError = true,

            StandardOutputEncoding = Encoding.UTF8,

            StandardErrorEncoding = Encoding.UTF8
        };


        // FFmpeg ne doit pas attendre
        // une intervention interactive.

        if (tool == MediaProcessTool.FFmpeg)
        {
            startInfo.ArgumentList.Add("-nostdin");
        }


        // Chaque argument est transmis séparément.

        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument);

            if (argument.Contains('\0'))
            {
                throw new ArgumentException(
                    "Argument de processus invalide.");
            }

            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static async Task<string> ReadBoundedAsync(
    Stream stream,
    int maxBytes,
    TaskCompletionSource<bool> outputLimit,
    CancellationToken ct)
    {
        var buffer = new byte[8192];

        using var content = new MemoryStream(
            Math.Min(maxBytes, 8192));

        while (true)
        {
            var count = await stream.ReadAsync(
                buffer.AsMemory(),
                ct);

            if (count == 0)
            {
                break;
            }


            // Empêche une consommation mémoire
            // supérieure à la limite configurée.

            if (content.Length + count > maxBytes)
            {
                outputLimit.TrySetResult(true);

                return string.Empty;
            }

            content.Write(
                buffer,
                0,
                count);
        }

        return Encoding.UTF8.GetString(
            content.ToArray());
    }

    private static async Task StopProcessAsync(
    Process process)
    {
        if (!process.HasExited)
        {
            try
            {
                process.Kill(
                    entireProcessTree: true);
            }
            catch (InvalidOperationException)
                when (process.HasExited)
            {
                // Le processus s'est terminé
                // entre la vérification et Kill().
            }
        }

        await process
            .WaitForExitAsync()
            .WaitAsync(
                TimeSpan.FromSeconds(5));
    }

    private static async Task ObserveCompletionAsync(
    Task completion)
    {
        try
        {
            await completion.WaitAsync(
                TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Les erreurs rencontrées pendant
            // le nettoyage ne constituent pas
            // un nouveau résultat métier.

            // Observer également une éventuelle
            // exception tardive.

            _ = completion.ContinueWith(
                task =>
                {
                    _ = task.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted |
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}