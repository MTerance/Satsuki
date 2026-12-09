using System.Globalization;
using System.Text.Json;

using AkibaQuiz.Contracts.Models.Media;

namespace AkibaQuiz.Infrastructure.Media.Processing;

public static class FFprobeMetadataParser
{
    public static MediaMetadataResult Parse(
        string json,
        string mediaType,
        long sourceSizeBytes)
    {
        if (!QuizMediaRules.IsSupportedMediaType(mediaType))
        {
            return Failure(
                mediaType,
                "InvalidMediaType");
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return Failure(
                mediaType,
                "InvalidProcessorOutput");
        }

        try
        {
            using var document =
                JsonDocument.Parse(json);

            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return Failure(
                    mediaType,
                    "InvalidProcessorOutput");
            }

            var format = GetProperty(
                root,
                "format");

            var streams = GetProperty(
                root,
                "streams");

            if (streams.ValueKind != JsonValueKind.Array)
            {
                return Failure(
                    mediaType,
                    "InvalidProcessorOutput");
            }

            return BuildMetadata(
                format,
                streams,
                mediaType,
                sourceSizeBytes);
        }
        catch (JsonException)
        {
            return Failure(
                mediaType,
                "InvalidProcessorOutput");
        }
    }


    private static MediaMetadataResult Failure(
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

    private static JsonElement GetProperty(
    JsonElement element,
    string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(
                propertyName,
                out var property))
        {
            return property;
        }

        return default;
    }


    private static string? ReadString(
        JsonElement element,
        string propertyName)
    {
        var value = GetProperty(
            element,
            propertyName);

        var text = value.ValueKind switch
        {
            JsonValueKind.String =>
                value.GetString(),

            JsonValueKind.Number =>
                value.GetRawText(),

            _ => null
        };

        if (string.IsNullOrWhiteSpace(text) ||
            string.Equals(
                text,
                "N/A",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return text;
    }


    private static long? ReadLong(
        JsonElement element,
        string propertyName)
    {
        var text = ReadString(
            element,
            propertyName);

        if (long.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value) &&
            value >= 0)
        {
            return value;
        }

        return null;
    }


    private static int? ReadInt(
        JsonElement element,
        string propertyName)
    {
        var value = ReadLong(
            element,
            propertyName);

        return value is >= 0 and <= int.MaxValue

            ? (int)value.Value

            : null;
    }


    private static double? ReadDouble(
        JsonElement element,
        string propertyName)
    {
        var text = ReadString(
            element,
            propertyName);

        if (double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var value) &&
            double.IsFinite(value) &&
            value >= 0)
        {
            return value;
        }

        return null;
    }

    private static double? ParseFrameRate(
    string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Split('/');

        if (parts.Length != 2)
        {
            return null;
        }

        if (!double.TryParse(
                parts[0],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var numerator) ||

            !double.TryParse(
                parts[1],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var denominator))
        {
            return null;
        }

        if (!double.IsFinite(numerator) ||
            !double.IsFinite(denominator) ||
            numerator <= 0 ||
            denominator <= 0)
        {
            return null;
        }

        var result = numerator / denominator;

        return double.IsFinite(result) &&
               result > 0

            ? result

            : null;
    }


    private static double? ReadFrameRate(
        JsonElement stream)
    {
        return ParseFrameRate(
                   ReadString(
                       stream,
                       "avg_frame_rate"))

               ?? ParseFrameRate(
                   ReadString(
                       stream,
                       "r_frame_rate"));
    }

    private static JsonElement FindStream(
    JsonElement streams,
    string codecType)
    {
        JsonElement firstMatch = default;

        foreach (var stream in streams.EnumerateArray())
        {
            if (ReadString(stream, "codec_type")
                != codecType)
            {
                continue;
            }

            var disposition = GetProperty(
                stream,
                "disposition");

            // Ne pas confondre une pochette audio
            // avec une véritable piste vidéo.

            if (codecType == "video" &&
                ReadInt(disposition, "attached_pic") == 1)
            {
                continue;
            }

            if (firstMatch.ValueKind ==
                JsonValueKind.Undefined)
            {
                firstMatch = stream;
            }

            // Privilégier la piste déclarée par défaut.

            if (ReadInt(disposition, "default") == 1)
            {
                return stream;
            }
        }

        return firstMatch;
    }

    private static MediaMetadataResult BuildMetadata(
    JsonElement format,
    JsonElement streams,
    string mediaType,
    long sourceSizeBytes)
    {
        var isImage =
            mediaType == QuizMediaRules.Image;

        var isVideo =
            mediaType == QuizMediaRules.Video;

        var isAudio =
            mediaType == QuizMediaRules.Audio;

        var video = FindStream(
            streams,
            "video");

        var audio = FindStream(
            streams,
            "audio");

        var hasVideo =
            video.ValueKind == JsonValueKind.Object;

        var hasAudio =
            audio.ValueKind == JsonValueKind.Object;


        // ========================================
        // VALIDATION DU TYPE DE MEDIA
        // ========================================

        if (((isImage || isVideo) && !hasVideo) ||
            (isAudio && !hasAudio))
        {
            return Failure(
                mediaType,
                "InvalidMedia");
        }


        // ========================================
        // DIMENSIONS
        // ========================================

        int? width = isImage || isVideo
            ? ReadInt(video, "width")
            : null;

        int? height = isImage || isVideo
            ? ReadInt(video, "height")
            : null;

        if ((isImage || isVideo) &&
            (width is null or <= 0 ||
             height is null or <= 0))
        {
            return Failure(
                mediaType,
                "InvalidMedia");
        }


        // ========================================
        // DUREE
        // ========================================

        double? duration = null;

        if (!isImage)
        {
            duration =
                ReadDouble(format, "duration")

                ?? ReadDouble(
                    isVideo ? video : audio,
                    "duration");
        }


        // ========================================
        // RESULTAT
        // ========================================

        return new MediaMetadataResult
        {
            Success = true,

            ErrorCode = null,

            TypeMediaName = mediaType,

            FormatName =
                ReadString(format, "format_name"),

            SizeBytes = sourceSizeBytes,

            Width = width,

            Height = height,

            VideoCodec = isImage || isVideo
                ? ReadString(video, "codec_name")
                : null,

            FrameRate = isVideo
                ? ReadFrameRate(video)
                : null,

            DurationSeconds = duration,

            BitRate = ReadLong(format, "bit_rate"),

            AudioCodec = !isImage && hasAudio
                ? ReadString(audio, "codec_name")
                : null,

            AudioChannels = !isImage && hasAudio
                ? ReadInt(audio, "channels")
                : null,

            AudioSampleRate = !isImage && hasAudio
                ? ReadInt(audio, "sample_rate")
                : null,
            VideoStreamIndex = isImage || isVideo
                ? ReadInt(video, "index")
                : null,
        };
    }
}