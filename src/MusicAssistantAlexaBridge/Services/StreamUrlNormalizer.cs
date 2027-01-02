using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;

namespace MusicAssistantAlexaBridge.Services;

public sealed class StreamUrlNormalizer(IOptions<BridgeOptions> cfg) : IStreamUrlNormalizer
{
    private const int MaxArtworkPathLength = 4096;
    private const string FlacExtension = ".flac";
    private const string Mp3Extension = ".mp3";

    private static readonly string[] MusicAssistantStreamPrefixes =
    [
        "/flow/",
        "/single/",
        "/source/",
        "/pluginsource/",
        "/announcement/"
    ];

    public string? RewriteStreamUrl(string? url)
    {
        if (!UriValidation.TryCreateHttpUri(url, out var uri, allowQuery: true))
            return null;

        var normalizedPath = NormalizeMusicAssistantStreamPath(uri.AbsolutePath);

        if (string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.StreamHostname))
        {
            if (!UriValidation.IsDefaultHttps(uri))
                return null;

            return string.Equals(normalizedPath, uri.AbsolutePath, StringComparison.Ordinal)
                ? uri.AbsoluteUri
                : new UriBuilder(uri) { Path = normalizedPath }.Uri.AbsoluteUri;
        }

        var rewritten = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Host = cfg.Value.MusicAssistant.StreamHostname,
            Port = -1,
            Path = normalizedPath
        };
        return rewritten.Uri.AbsoluteUri;
    }

    public static string? ClassifyStreamPath(string? url)
    {
        if (!UriValidation.TryCreateHttpUri(url, out var uri, allowQuery: true))
            return null;

        var path = uri.AbsolutePath;
        foreach (var prefix in MusicAssistantStreamPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return prefix.Trim('/');
        }

        return "external";
    }

    public bool IsValidImageUrl(string? url) =>
        string.IsNullOrWhiteSpace(url) ||
        (UriValidation.TryCreateHttpUri(url, out var uri, allowQuery: true) &&
         UriValidation.IsDefaultHttps(uri));

    public string? ExtractMusicAssistantArtworkPath(string? url)
    {
        if (!TryGetMusicAssistantBaseUri(out var maBaseUri) ||
            string.IsNullOrWhiteSpace(url) ||
            url.Length > MaxArtworkPathLength)
            return null;

        var trimmed = url.Trim();
        if (trimmed.StartsWith('/'))
            return TryValidateRelativeArtworkPath(trimmed, maBaseUri, out var resolved)
                ? resolved.PathAndQuery
                : null;

        if (!UriValidation.TryCreateHttpUri(trimmed, out var uri, allowQuery: true))
            return null;

        var isSameOrigin = HasSameOrigin(uri, maBaseUri);
        var isImageProxyPath = string.Equals(uri.AbsolutePath, "/imageproxy", StringComparison.OrdinalIgnoreCase) ||
            uri.AbsolutePath.StartsWith("/imageproxy/", StringComparison.OrdinalIgnoreCase);
        if (!isSameOrigin && !isImageProxyPath)
            return null;

        return TryValidateRelativeArtworkPath(uri.PathAndQuery, maBaseUri, out var targetUri)
            ? targetUri.PathAndQuery
            : null;
    }

    public string? ResolveUiImageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;

        var artworkPath = ExtractMusicAssistantArtworkPath(url);
        if (artworkPath is not null)
            return $"api/artwork?path={Uri.EscapeDataString(artworkPath)}";

        var trimmed = url.Trim();
        return UriValidation.TryCreateHttpUri(trimmed, out var uri, allowQuery: true) &&
               UriValidation.IsDefaultHttps(uri)
            ? trimmed
            : null;
    }

    public bool TryResolveMusicAssistantArtworkUri(
        string? relativePath,
        [NotNullWhen(true)] out Uri? artworkUri)
    {
        artworkUri = null;
        return TryGetMusicAssistantBaseUri(out var maBaseUri) &&
               TryValidateRelativeArtworkPath(relativePath, maBaseUri, out artworkUri);
    }

    private static string NormalizeMusicAssistantStreamPath(string path)
    {
        if (!path.EndsWith(FlacExtension, StringComparison.OrdinalIgnoreCase))
            return path;

        foreach (var prefix in MusicAssistantStreamPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return string.Concat(path.AsSpan(0, path.Length - FlacExtension.Length), Mp3Extension);
        }

        return path;
    }

    private bool TryGetMusicAssistantBaseUri([NotNullWhen(true)] out Uri? maBaseUri) =>
        UriValidation.TryCreateHttpUri(cfg.Value.MusicAssistant.ApiUrl, out maBaseUri, allowQuery: false);

    private static bool TryValidateRelativeArtworkPath(
        string? candidate,
        Uri maBaseUri,
        [NotNullWhen(true)] out Uri? resolvedUri)
    {
        resolvedUri = null;
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > MaxArtworkPathLength)
            return false;

        var trimmed = candidate.Trim();
        if (!trimmed.StartsWith('/') ||
            trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains('#', StringComparison.Ordinal) ||
            HasControlCharacters(trimmed))
            return false;

        var queryIndex = trimmed.IndexOf('?', StringComparison.Ordinal);
        var pathPart = queryIndex >= 0 ? trimmed[..queryIndex] : trimmed;
        if (pathPart.Contains("..", StringComparison.Ordinal) ||
            pathPart.Contains("%2e", StringComparison.OrdinalIgnoreCase) ||
            pathPart.Contains('@', StringComparison.Ordinal))
            return false;

        if (!Uri.TryCreate(maBaseUri, trimmed, out var parsed) ||
            !parsed.IsAbsoluteUri ||
            !HasSameOrigin(parsed, maBaseUri) ||
            !string.IsNullOrEmpty(parsed.UserInfo))
            return false;

        resolvedUri = parsed;
        return true;
    }

    private static bool HasSameOrigin(Uri left, Uri right) =>
        string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase) &&
        left.Port == right.Port;

    private static bool HasControlCharacters(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsControl(ch))
                return true;
        }

        return false;
    }
}
