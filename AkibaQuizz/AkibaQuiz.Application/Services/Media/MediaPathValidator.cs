using System;
using System.Linq;

namespace AkibaQuiz.Application.Services.Media;

public static class MediaPathValidator
{
    public const int MaxPathLength = 512;

    public static bool TryNormalize(
        string? path,
        out string normalizedPath)
    {
        normalizedPath =
            path?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalizedPath))
            return false;

        if (normalizedPath.Length > MaxPathLength)
            return false;

        if (normalizedPath.StartsWith('/') ||
            normalizedPath.Contains('\\') ||
            normalizedPath.Contains(':') ||
            normalizedPath.Contains('?') ||
            normalizedPath.Contains('#') ||
            normalizedPath.Contains('%'))
        {
            return false;
        }

        if (normalizedPath.Any(char.IsControl))
            return false;

        var segments = normalizedPath.Split('/');

        if (segments.Any(segment =>
            string.IsNullOrWhiteSpace(segment) ||
            segment is "." or ".." ||
            segment != segment.Trim()))
        {
            return false;
        }

        return true;
    }
}