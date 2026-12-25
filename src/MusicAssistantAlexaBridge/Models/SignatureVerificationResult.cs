using System.Diagnostics.CodeAnalysis;

namespace MusicAssistantAlexaBridge.Models;

public sealed record SignatureVerificationResult
{
    public static SignatureVerificationResult Success { get; } = new(true, null);

    private SignatureVerificationResult(bool isValid, string? errorMessage)
    {
        IsValid = isValid;
        ErrorMessage = errorMessage;
    }

    [MemberNotNullWhen(false, nameof(ErrorMessage))]
    public bool IsValid { get; }

    public string? ErrorMessage { get; }

    public static SignatureVerificationResult Failure(string errorMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);
        return new(false, errorMessage);
    }
}
