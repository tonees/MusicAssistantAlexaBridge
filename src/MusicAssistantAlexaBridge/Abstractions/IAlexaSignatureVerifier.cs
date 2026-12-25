using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Abstractions;

public interface IAlexaSignatureVerifier
{
    Task<SignatureVerificationResult> VerifyAsync(
        HttpRequest req,
        byte[] rawBody,
        string? timestampText,
        CancellationToken cancellationToken = default);
}
