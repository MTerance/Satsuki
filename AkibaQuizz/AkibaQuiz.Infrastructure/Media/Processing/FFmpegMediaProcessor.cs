using AkibaQuiz.Application.Interfaces.Media;
using AkibaQuiz.Contracts.Models.Media;
using System.Globalization;

namespace AkibaQuiz.Infrastructure.Media.Processing;

public sealed class FFmpegMediaProcessor
    : IMediaProcessor
{
    private readonly MediaProcessRunner
        _runner;

    private readonly string
        _tempRoot;

    private readonly long
        _maxSourceBytes;

    private readonly long
        _maxImagePixels;

    private readonly int
        _maxThreads;

    private readonly int _thumbnailMaxWidth;

    private readonly int _thumbnailMaxHeight;

    private readonly int _thumbnailQuality;

    private readonly long _maxThumbnailBytes;

    private readonly double _videoPosterPositionRatio;

    private readonly double _videoPosterMaxPositionSeconds;

    public FFmpegMediaProcessor(
        MediaProcessRunner runner,
        MediaProcessingOptions options)
    {
        ArgumentNullException.ThrowIfNull(runner);

        MediaProcessingOptionsValidator.Validate(
            options);

        if (string.IsNullOrWhiteSpace(options.TempPath) ||
            !Path.IsPathFullyQualified(options.TempPath))
        {
            throw new ArgumentException(
                "Le répertoire temporaire doit être absolu.");
        }

        _runner = runner;

        _tempRoot =
            Path.GetFullPath(options.TempPath);

        _maxSourceBytes =
            options.MaxSourceBytes;

        _maxImagePixels =
            options.MaxImagePixels;

        _maxThreads =
            options.MaxThreadsPerProcess;

        _thumbnailMaxWidth =
    options.ThumbnailMaxWidth;

        _thumbnailMaxHeight =
            options.ThumbnailMaxHeight;

        _thumbnailQuality =
            options.ThumbnailQuality;

        _maxThumbnailBytes =
            options.MaxThumbnailBytes;

        _videoPosterPositionRatio =
    options.VideoPosterPositionRatio;

        _videoPosterMaxPositionSeconds =
            options.VideoPosterMaxPositionSeconds;
    }

    public async Task<MediaMetadataResult> ReadMetadataAsync(
    string localInputPath,
    string mediaType,
    CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. VALIDATION DU TYPE
        // ========================================

        if (!QuizMediaRules.IsSupportedMediaType(mediaType))
        {
            return MetadataFailure(
                mediaType,
                "InvalidMediaType");
        }


        // ========================================
        // 2. VALIDATION DU CHEMIN
        // ========================================

        if (!IsLocalInputAllowed(localInputPath))
        {
            return MetadataFailure(
                mediaType,
                "InvalidPath");
        }

        var inputPath =
            Path.GetFullPath(localInputPath);

        var file = new FileInfo(inputPath);

        if (!file.Exists)
        {
            return MetadataFailure(
                mediaType,
                "FileNotFound");
        }


        // ========================================
        // 3. VALIDATION DE LA TAILLE
        // ========================================

        var sourceSize = file.Length;

        if (sourceSize <= 0)
        {
            return MetadataFailure(
                mediaType,
                "InvalidMedia");
        }

        if (sourceSize > _maxSourceBytes)
        {
            return MetadataFailure(
                mediaType,
                "SourceTooLarge");
        }


        // ========================================
        // 4. VALIDATION DU FORMAT
        // ========================================

        if (QuizMediaRules.GetMediaType(inputPath)
            != mediaType)
        {
            return MetadataFailure(
                mediaType,
                "InvalidMediaType");
        }

        var demuxer = ResolveDemuxer(inputPath);

        if (demuxer is null)
        {
            return MetadataFailure(
                mediaType,
                "UnsupportedFormat");
        }


        // ========================================
        // 5. CONSTRUCTION DES ARGUMENTS
        // ========================================

        List<string> arguments =
        [
            "-hide_banner",

        "-v", "error",

        "-protocol_whitelist", "file",

        "-f", demuxer,

        "-threads",
        _maxThreads.ToString(
            System.Globalization.CultureInfo.InvariantCulture),

        "-show_entries",

        "format=format_name,duration,size,bit_rate" +
        ":stream=index,codec_type,codec_name," +
        "width,height,avg_frame_rate,r_frame_rate," +
        "duration,bit_rate,channels,sample_rate" +
        ":stream_disposition=attached_pic,default",

        "-of", "json",

        "-i", inputPath
        ];

        AddDemuxerRestrictions(arguments, demuxer);

        // ========================================
        // 6. EXECUTION DE FFPROBE
        // ========================================

        var processResult =
            await _runner.RunAsync(
                MediaProcessTool.FFprobe,
                arguments,
                ct);

        ct.ThrowIfCancellationRequested();

        if (!processResult.Success)
        {
            var errorCode =
                processResult.ErrorCode switch
                {
                    null or "ProcessFailed" =>
                        "MetadataExtractionFailed",

                    _ => processResult.ErrorCode
                };

            return MetadataFailure(
                mediaType,
                errorCode);
        }


        // ========================================
        // 7. INTERPRETATION DU JSON
        // ========================================

        var metadata =
            FFprobeMetadataParser.Parse(
                processResult.StandardOutput,
                mediaType,
                sourceSize);


        // ========================================
        // 8. VALIDATION DES DIMENSIONS
        // ========================================

        if (metadata.Success &&
            mediaType == QuizMediaRules.Image &&
            metadata.Width.HasValue &&
            metadata.Height.HasValue)
        {
            var pixels =
                (long)metadata.Width.Value *
                metadata.Height.Value;

            if (pixels > _maxImagePixels)
            {
                return MetadataFailure(
                    mediaType,
                    "ImageTooLarge");
            }
        }

        return metadata;
    }
    private static string? ResolveDemuxer(
    string path)
    {
        return Path.GetExtension(path)
            .ToLowerInvariant() switch
        {
            ".png" => "png_pipe",

            ".jpg" => "jpeg_pipe",

            ".jpeg" => "jpeg_pipe",

            ".gif" => "gif",

            ".webp" => "webp_pipe",

            ".mp3" => "mp3",

            ".ogg" => "ogg",

            ".wav" => "wav",

            ".m4a" => "mov",

            ".mp4" => "mov",

            ".mov" => "mov",

            ".webm" => "matroska",

            _ => null
        };
    }

    private bool IsLocalInputAllowed(
    string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        var fullPath = Path.GetFullPath(path);

        var relativePath = Path.GetRelativePath(
            _tempRoot,
            fullPath);

        return

            relativePath != "." &&

            relativePath != ".." &&

            !relativePath.StartsWith(
                ".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal) &&

            !Path.IsPathRooted(relativePath);
    }

    private static MediaMetadataResult MetadataFailure(
    string mediaType,
    string errorCode)
    {
        return new MediaMetadataResult
        {
            Success = false,

            TypeMediaName = mediaType,

            ErrorCode = errorCode
        };
    }

    private bool IsThumbnailOutputAllowed(
    string inputPath,
    string outputPath)
    {
        if (!IsLocalInputAllowed(outputPath))
        {
            return false;
        }

        var source = Path.GetFullPath(inputPath);

        var destination = Path.GetFullPath(outputPath);

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;


        // ========================================
        // PROTECTION DU FICHIER ORIGINAL
        // ========================================

        if (string.Equals(
                source,
                destination,
                comparison))
        {
            return false;
        }


        // ========================================
        // FORMAT DE SORTIE OBLIGATOIRE
        // ========================================

        if (!string.Equals(
                Path.GetExtension(destination),
                ".webp",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }


        // ========================================
        // MEME ESPACE DE TRAVAIL TEMPORAIRE
        // ========================================

        var sourceDirectory =
            Path.GetDirectoryName(source);

        var destinationDirectory =
            Path.GetDirectoryName(destination);

        if (!string.Equals(
                sourceDirectory,
                destinationDirectory,
                comparison))
        {
            return false;
        }

        if (!Directory.Exists(destinationDirectory))
        {
            return false;
        }


        // ========================================
        // INTERDICTION D'ECRASEMENT
        // ========================================

        if (File.Exists(destination) ||
            Directory.Exists(destination))
        {
            return false;
        }

        return true;
    }

    private string BuildThumbnailScaleFilter()
    {
        var maxWidth =
            _thumbnailMaxWidth.ToString(
                CultureInfo.InvariantCulture);

        var maxHeight =
            _thumbnailMaxHeight.ToString(
                CultureInfo.InvariantCulture);

        var ratio =
            $"min(1,min({maxWidth}/iw,{maxHeight}/ih))";

        return
            "format=rgba," +

            $"scale=w='max(1,floor(iw*{ratio}+0.5))':" +

            $"h='max(1,floor(ih*{ratio}+0.5))':" +

            "flags=lanczos," +

            "setsar=1";
    }

    private IReadOnlyList<string> BuildImageThumbnailArguments(
    string inputPath,
    string outputPath,
    string demuxer)
    {
        var threads =
            _maxThreads.ToString(
                CultureInfo.InvariantCulture);

        var quality =
            _thumbnailQuality.ToString(
                CultureInfo.InvariantCulture);

        var maxPixels =
            Math.Min(
                _maxImagePixels,
                int.MaxValue)
            .ToString(CultureInfo.InvariantCulture);

        return
        [
            "-hide_banner",

        "-v", "error",

        "-xerror",

        "-n",

        "-filter_threads", threads,


        // ====================================
        // SOURCE
        // ====================================

        "-protocol_whitelist", "file",

        "-f", demuxer,

        "-threads", threads,

        "-max_pixels", maxPixels,

        "-i", inputPath,


        // ====================================
        // SELECTION DU FLUX
        // ====================================

        "-map", "0:v:0",

        "-an",

        "-sn",

        "-dn",

        "-frames:v", "1",


        // ====================================
        // REDIMENSIONNEMENT
        // ====================================

        "-vf", BuildThumbnailScaleFilter(),


        // ====================================
        // ENCODAGE WEBP
        // ====================================

        "-c:v", "libwebp",

        "-pix_fmt", "yuva420p",

        "-lossless", "0",

        "-quality", quality,

        "-compression_level", "4",

        "-threads", threads,


        // ====================================
        // SUPPRESSION DES METADONNEES
        // ====================================

        "-map_metadata", "-1",

        "-map_chapters", "-1",


        // ====================================
        // DESTINATION
        // ====================================

        "-f", "webp",

        outputPath
        ];
    }

    private static MediaThumbnailResult ThumbnailFailure(
    string errorCode)
    {
        return new MediaThumbnailResult
        {
            Success = false,

            ErrorCode = errorCode
        };
    }

    private double ResolveVideoPosterPosition(
    MediaMetadataResult metadata,
    double? requestedPosition)
    {
        if (metadata.DurationSeconds is not double duration ||
            !double.IsFinite(duration) ||
            duration <= 0)
        {
            return 0;
        }

        var position = requestedPosition
            ?? Math.Min(
                duration * _videoPosterPositionRatio,
                _videoPosterMaxPositionSeconds);

        // Eviter une extraction exactement à la fin
        // de la vidéo.

        var lastAllowedPosition = duration * 0.99;

        return Math.Clamp(
            position,
            0,
            lastAllowedPosition);
    }

    private string BuildVideoThumbnailScaleFilter()
    {
        var maxWidth =
            _thumbnailMaxWidth.ToString(
                CultureInfo.InvariantCulture);

        var maxHeight =
            _thumbnailMaxHeight.ToString(
                CultureInfo.InvariantCulture);

        // SAR inconnu ou nul : pixels carrés par défaut.

        const string displayRatio =
            "(iw/ih*if(gt(sar,0),sar,1))";

        var widthLimit =
            $"min(iw,{maxWidth})";

        var heightLimit =
            $"min(ih,{maxHeight})";

        return
            "format=rgba," +

            $"scale=w='max(1,floor(" +
            $"min({widthLimit},{heightLimit}*{displayRatio})" +
            "+0.5))':" +

            $"h='max(1,floor(" +
            $"min({heightLimit},{widthLimit}/{displayRatio})" +
            "+0.5))':" +

            "flags=lanczos,setsar=1";
    }

    private static void AddDemuxerRestrictions(
    List<string> arguments,
    string demuxer)
    {
        if (demuxer != "mov")
        {
            return;
        }

        var inputIndex = arguments.IndexOf("-i");

        if (inputIndex < 0)
        {
            throw new InvalidOperationException(
                "Argument d'entrée FFmpeg introuvable.");
        }

        arguments.InsertRange(
            inputIndex,
            [
                "-enable_drefs", "0",
            "-use_absolute_path", "0"
            ]);
    }

    private IReadOnlyList<string> BuildVideoThumbnailArguments(
    string inputPath,
    string outputPath,
    string demuxer,
    int streamIndex,
    double positionSeconds)
    {
        var arguments =
            BuildImageThumbnailArguments(
                inputPath,
                outputPath,
                demuxer)
            .ToList();


        // ========================================
        // 1. SELECTION DE LA PISTE VIDEO
        // ========================================

        var mapIndex = arguments.IndexOf("-map");

        arguments[mapIndex + 1] =
            $"0:{streamIndex.ToString(CultureInfo.InvariantCulture)}";


        // ========================================
        // 2. REDIMENSIONNEMENT VIDEO
        // ========================================

        var filterIndex = arguments.IndexOf("-vf");

        arguments[filterIndex + 1] =
            BuildVideoThumbnailScaleFilter();


        // ========================================
        // 3. RESTRICTIONS DU DEMUXER
        // ========================================

        AddDemuxerRestrictions(
            arguments,
            demuxer);


        // ========================================
        // 4. POSITION D'EXTRACTION
        // ========================================

        if (positionSeconds > 0)
        {
            var inputIndex = arguments.IndexOf("-i");

            arguments.InsertRange(
                inputIndex,
                [
                    "-ss",
                positionSeconds.ToString(
                    "0.#########",
                    CultureInfo.InvariantCulture)
                ]);
        }

        return arguments;
    }

    private async Task<MediaThumbnailResult>
    ExecuteThumbnailAttemptAsync(
        IReadOnlyList<string> arguments,
        string outputPath,
        double? positionSeconds,
        CancellationToken ct)
    {
        var keepOutput = false;

        try
        {
            // ====================================
            // 1. EXECUTION DE FFMPEG
            // ====================================

            var processResult =
                await _runner.RunAsync(
                    MediaProcessTool.FFmpeg,
                    arguments,
                    ct);

            ct.ThrowIfCancellationRequested();

            if (!processResult.Success)
            {
                return ThumbnailFailure(
                    processResult.ErrorCode switch
                    {
                        null or "ProcessFailed" =>
                            "ThumbnailGenerationFailed",

                        _ => processResult.ErrorCode
                    });
            }


            // ====================================
            // 2. VALIDATION DU FICHIER
            // ====================================

            var thumbnail =
                new FileInfo(outputPath);

            if (!thumbnail.Exists ||
                thumbnail.Length <= 0)
            {
                return ThumbnailFailure(
                    "InvalidProcessorOutput");
            }

            if (thumbnail.Length > _maxThumbnailBytes)
            {
                return ThumbnailFailure(
                    "ThumbnailTooLarge");
            }


            // ====================================
            // 3. VALIDATION DU FORMAT
            // ====================================

            var metadata =
                await ReadMetadataAsync(
                    outputPath,
                    QuizMediaRules.Image,
                    ct);

            if (!metadata.Success)
            {
                return ThumbnailFailure(
                    metadata.ErrorCode
                    ?? "InvalidProcessorOutput");
            }

            if (metadata.VideoCodec != "webp" ||

                metadata.Width is null or <= 0 ||

                metadata.Height is null or <= 0 ||

                metadata.Width > _thumbnailMaxWidth ||

                metadata.Height > _thumbnailMaxHeight)
            {
                return ThumbnailFailure(
                    "InvalidProcessorOutput");
            }


            // ====================================
            // 4. RESULTAT FINAL
            // ====================================

            ct.ThrowIfCancellationRequested();

            keepOutput = true;

            return new MediaThumbnailResult
            {
                Success = true,

                ErrorCode = null,

                Format = "webp",

                MimeType = "image/webp",

                Width = metadata.Width,

                Height = metadata.Height,

                SizeBytes = thumbnail.Length,

                PositionSeconds = positionSeconds
            };
        }
        finally
        {
            // Nettoyage d'une miniature incomplète
            // ou invalide.

            if (!keepOutput &&
                File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    private static bool CanRetryVideoThumbnail(
    MediaThumbnailResult result)
    {
        return !result.Success &&
            result.ErrorCode is
                "ThumbnailGenerationFailed" or
                "InvalidProcessorOutput";
    }

    public async Task<MediaThumbnailResult>
        GenerateThumbnailAsync(
            string localInputPath,
            string localOutputPath,
            string mediaType,
            double? positionSeconds = null,
            CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();


        // ========================================
        // 1. VALIDATION DU TYPE
        // ========================================

        var isImage =
            mediaType == QuizMediaRules.Image;

        var isVideo =
            mediaType == QuizMediaRules.Video;

        if (!isImage && !isVideo)
        {
            return ThumbnailFailure(
                "InvalidMediaType");
        }


        // ========================================
        // 2. VALIDATION DE LA POSITION
        // ========================================

        if (positionSeconds.HasValue &&
            (!double.IsFinite(positionSeconds.Value) ||
             positionSeconds.Value < 0))
        {
            return ThumbnailFailure(
                "InvalidPosterPosition");
        }


        // ========================================
        // 3. VALIDATION DES CHEMINS
        // ========================================

        if (!IsLocalInputAllowed(localInputPath) ||
            !IsThumbnailOutputAllowed(
                localInputPath,
                localOutputPath))
        {
            return ThumbnailFailure(
                "InvalidPath");
        }

        var inputPath =
            Path.GetFullPath(localInputPath);

        var outputPath =
            Path.GetFullPath(localOutputPath);


        // ========================================
        // 4. VALIDATION DU FORMAT
        // ========================================

        if (QuizMediaRules.GetMediaType(inputPath)
            != mediaType)
        {
            return ThumbnailFailure(
                "InvalidMediaType");
        }

        var demuxer = ResolveDemuxer(inputPath);

        if (demuxer is null)
        {
            return ThumbnailFailure(
                "UnsupportedFormat");
        }


        // ========================================
        // 5. ANALYSE DE LA SOURCE
        // ========================================

        var sourceMetadata =
            await ReadMetadataAsync(
                inputPath,
                mediaType,
                ct);

        if (!sourceMetadata.Success)
        {
            return ThumbnailFailure(
                sourceMetadata.ErrorCode
                ?? "InvalidMedia");
        }


        // ========================================
        // 6. CONTROLE DES DIMENSIONS
        // ========================================

        if (sourceMetadata.Width is not int width ||
            sourceMetadata.Height is not int height ||
            width <= 0 ||
            height <= 0)
        {
            return ThumbnailFailure(
                "InvalidMedia");
        }

        if ((long)width * height > _maxImagePixels)
        {
            return ThumbnailFailure(
                isImage
                    ? "ImageTooLarge"
                    : "VideoFrameTooLarge");
        }


        // ========================================
        // 7. GENERATION D'UNE MINIATURE IMAGE
        // ========================================

        if (isImage)
        {
            var arguments =
                BuildImageThumbnailArguments(
                    inputPath,
                    outputPath,
                    demuxer);

            return await ExecuteThumbnailAttemptAsync(
                arguments,
                outputPath,
                null,
                ct);
        }


        // ========================================
        // 8. SELECTION DE LA PISTE VIDEO
        // ========================================

        if (sourceMetadata.VideoStreamIndex
            is not int streamIndex ||
            streamIndex < 0)
        {
            return ThumbnailFailure(
                "InvalidProcessorOutput");
        }


        // ========================================
        // 9. CALCUL DE LA POSITION DU POSTER
        // ========================================

        var posterPosition =
            ResolveVideoPosterPosition(
                sourceMetadata,
                positionSeconds);


        // ========================================
        // 10. PREMIERE TENTATIVE
        // ========================================

        var videoArguments =
            BuildVideoThumbnailArguments(
                inputPath,
                outputPath,
                demuxer,
                streamIndex,
                posterPosition);

        var result =
            await ExecuteThumbnailAttemptAsync(
                videoArguments,
                outputPath,
                posterPosition,
                ct);

        ct.ThrowIfCancellationRequested();


        // ========================================
        // 11. VALIDATION DU PREMIER RESULTAT
        // ========================================

        if (result.Success ||
            posterPosition <= 0 ||
            !CanRetryVideoThumbnail(result))
        {
            return result;
        }


        // ========================================
        // 12. VERIFICATION DE LA DESTINATION
        // ========================================

        if (!IsThumbnailOutputAllowed(
                inputPath,
                outputPath))
        {
            return ThumbnailFailure(
                "InvalidPath");
        }


        // ========================================
        // 13. TENTATIVE DE REPLI
        // ========================================

        var fallbackArguments =
            BuildVideoThumbnailArguments(
                inputPath,
                outputPath,
                demuxer,
                streamIndex,
                0);

        return await ExecuteThumbnailAttemptAsync(
            fallbackArguments,
            outputPath,
            0,
            ct);
    }
}