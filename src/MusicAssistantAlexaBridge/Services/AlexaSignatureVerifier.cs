using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Xml;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Models;

namespace MusicAssistantAlexaBridge.Services;

public sealed partial class AlexaSignatureVerifier(
    IAlexaCertificateClient certificateClient,
    TimeProvider timeProvider,
    ILogger<AlexaSignatureVerifier> logger) : IAlexaSignatureVerifier
{
    private const int MaxTimestampDriftSeconds = 150;
    private const int MaxCertUrlLength = 2048;
    private const int MaxSignatureLength = 16_384;

    public async Task<SignatureVerificationResult> VerifyAsync(
        HttpRequest req,
        byte[] rawBody,
        string? timestampText,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        if (!TryValidateTimestamp(timestampText, nowUtc, out var timestampError))
            return Fail(timestampError);

        if (!TryParseCertificateUri(req.Headers["SignatureCertChainUrl"].ToString(), out var certUri))
            return Fail("SignatureCertChainUrl is invalid");

        if (!TryReadSignatureHeader(req.Headers, out var sigHeader, out var hashAlg, out var sigError))
            return Fail(sigError);

        try
        {
            using var cert = await certificateClient.GetCertificateAsync(certUri, cancellationToken);
            if (cert is null)
                return Fail("Unable to load the Amazon certificate");

            return VerifyRsaSignature(cert, rawBody, sigHeader, hashAlg, nowUtc, out var rsaError)
                ? SignatureVerificationResult.Success
                : Fail(rsaError);
        }
        catch (Exception ex) when (
            (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested) ||
            ex is HttpRequestException or CryptographicException or FormatException or IOException or XmlException)
        {
            LogVerificationFailed(logger, ex);
            return SignatureVerificationResult.Failure("Unable to verify the Alexa certificate or signature");
        }
    }

    private static bool TryValidateTimestamp(
        string? timestampText,
        DateTime nowUtc,
        [NotNullWhen(false)] out string? error)
    {
        if (string.IsNullOrWhiteSpace(timestampText) ||
            !DateTime.TryParse(
                timestampText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var timestamp))
        {
            error = "Timestamp is missing or invalid";
            return false;
        }

        if (Math.Abs((nowUtc - timestamp).TotalSeconds) > MaxTimestampDriftSeconds)
        {
            error = "Timestamp is outside the allowed window (±150 seconds)";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryParseCertificateUri(
        string certUrl,
        [NotNullWhen(true)] out Uri? certUri)
    {
        certUri = null;
        if (!UriValidation.TryCreateHttpUri(certUrl, out var parsed, allowQuery: false, maxLength: MaxCertUrlLength))
            return false;

        if (!UriValidation.IsDefaultHttps(parsed))
            return false;

        if (!string.Equals(parsed.Host, "s3.amazonaws.com", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!AlexaCertPathRegex().IsMatch(parsed.AbsolutePath))
            return false;

        certUri = parsed;
        return true;
    }

    private static bool TryReadSignatureHeader(
        IHeaderDictionary headers,
        out string signature,
        out HashAlgorithmName hashAlgorithm,
        [NotNullWhen(false)] out string? error)
    {
        var sig256 = headers["Signature-256"].ToString();
        if (!string.IsNullOrEmpty(sig256))
        {
            signature = sig256;
            hashAlgorithm = HashAlgorithmName.SHA256;
        }
        else
        {
            signature = headers["Signature"].ToString();
            hashAlgorithm = HashAlgorithmName.SHA1;
        }

        if (string.IsNullOrEmpty(signature))
        {
            error = "Signature header is missing";
            return false;
        }

        if (signature.Length > MaxSignatureLength)
        {
            error = "Signature header is too long";
            return false;
        }

        error = null;
        return true;
    }

    private static bool VerifyRsaSignature(
        X509Certificate2 cert,
        byte[] rawBody,
        string signatureHeader,
        HashAlgorithmName hashAlgorithm,
        DateTime nowUtc,
        [NotNullWhen(false)] out string? error)
    {
        if (nowUtc < cert.NotBefore.ToUniversalTime() || nowUtc > cert.NotAfter.ToUniversalTime())
        {
            error = "The certificate is outside its validity period";
            return false;
        }

        using var rsa = cert.GetRSAPublicKey();
        if (rsa is null)
        {
            error = "RSA public key not found";
            return false;
        }

        var sigBytes = Convert.FromBase64String(signatureHeader);
        if (!rsa.VerifyData(rawBody, sigBytes, hashAlgorithm, RSASignaturePadding.Pkcs1))
        {
            error = "Cryptographic signature is invalid";
            return false;
        }

        error = null;
        return true;
    }

    private SignatureVerificationResult Fail(string reason)
    {
        LogAlexaRequestRejected(logger, reason);
        return SignatureVerificationResult.Failure(reason);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to verify the Alexa certificate or signature.")]
    private static partial void LogVerificationFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected Alexa request: {Reason}")]
    private static partial void LogAlexaRequestRejected(ILogger logger, string reason);

    [GeneratedRegex(@"^/echo\.api/[A-Za-z0-9._-]{1,124}\.pem$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AlexaCertPathRegex();
}
