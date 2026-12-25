namespace MusicAssistantAlexaBridge.Abstractions;

public interface IStreamUrlNormalizer
{
    string? RewriteStreamUrl(string? url);
    bool IsValidImageUrl(string? url);
}
