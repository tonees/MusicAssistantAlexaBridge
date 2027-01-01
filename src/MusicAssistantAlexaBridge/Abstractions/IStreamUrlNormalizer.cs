using System.Diagnostics.CodeAnalysis;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IStreamUrlNormalizer
{
    string? RewriteStreamUrl(string? url);
    bool IsValidImageUrl(string? url);
    string? ExtractMusicAssistantArtworkPath(string? url);
    string? ResolveUiImageUrl(string? url);
    bool TryResolveMusicAssistantArtworkUri(string? relativePath, [NotNullWhen(true)] out Uri? artworkUri);
}
