using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;

namespace MusicAssistantAlexaBridge.Services;

public sealed class StreamUrlNormalizer(IOptions<BridgeOptions> cfg) : IStreamUrlNormalizer
{
    public string? RewriteStreamUrl(string? url)
    {
        if (!UriValidation.TryCreateHttpUri(url, out var uri, allowQuery: true))
            return null;

        if (string.IsNullOrWhiteSpace(cfg.Value.MusicAssistant.StreamHostname))
            return UriValidation.IsDefaultHttps(uri) ? uri.ToString() : null;

        var rewritten = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Host = cfg.Value.MusicAssistant.StreamHostname,
            Port = -1
        };
        return rewritten.Uri.ToString();
    }

    public bool IsValidImageUrl(string? url) =>
        string.IsNullOrWhiteSpace(url) ||
        (UriValidation.TryCreateHttpUri(url, out var uri, allowQuery: true) &&
         UriValidation.IsDefaultHttps(uri));
}
