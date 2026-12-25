using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using MusicAssistantAlexaBridge.Abstractions;

namespace MusicAssistantAlexaBridge.Clients;

public sealed class AlexaCertificateClient(
    HttpClient httpClient,
    IMemoryCache cache,
    TimeProvider timeProvider) : IAlexaCertificateClient
{
    private const int MaxCertificateBytes = 32_768;
    private static readonly TimeSpan MaxCacheDuration = TimeSpan.FromHours(24);

    public async Task<X509Certificate2?> GetCertificateAsync(
        Uri uri,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"alexa-cert:{uri}";
        if (cache.TryGetValue(cacheKey, out byte[]? cachedRawCertificate) &&
            cachedRawCertificate is not null)
            return X509CertificateLoader.LoadCertificate(cachedRawCertificate);

        var pem = await DownloadPemAsync(uri, cancellationToken);
        if (pem is null)
            return null;

        var certificates = new X509Certificate2Collection();
        certificates.ImportFromPem(pem);
        if (certificates.Count == 0)
            return null;

        try
        {
            var leaf = certificates[0];
            if (!HasAlexaSubjectAlternativeName(leaf))
                return null;

            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            if (!VerifyCertificateChain(certificates, leaf, nowUtc))
                return null;

            var rawLeaf = leaf.RawData;
            CacheCertificate(cacheKey, leaf, rawLeaf);
            return X509CertificateLoader.LoadCertificate(rawLeaf);
        }
        finally
        {
            foreach (var certificate in certificates)
                certificate.Dispose();
        }
    }

    private async Task<string?> DownloadPemAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            uri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode ||
            response.Content.Headers.ContentLength is > MaxCertificateBytes)
            return null;

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (ms.Length + read > MaxCertificateBytes)
                return null;
            ms.Write(buffer, 0, read);
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private static bool HasAlexaSubjectAlternativeName(X509Certificate2 certificate)
    {
        var san = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        return san is not null &&
            san.EnumerateDnsNames().Any(name =>
                string.Equals(name, "echo-api.amazon.com", StringComparison.OrdinalIgnoreCase));
    }

    private static bool VerifyCertificateChain(
        X509Certificate2Collection certificates,
        X509Certificate2 leaf,
        DateTime verificationTimeUtc)
    {
        using var verificationChain = new X509Chain();
        foreach (var intermediate in certificates.Cast<X509Certificate2>().Skip(1))
            verificationChain.ChainPolicy.ExtraStore.Add(intermediate);
        verificationChain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        verificationChain.ChainPolicy.VerificationTime = verificationTimeUtc;
        return verificationChain.Build(leaf);
    }

    private void CacheCertificate(string cacheKey, X509Certificate2 leaf, byte[] rawLeaf)
    {
        var now = timeProvider.GetUtcNow();
        var notAfterUtc = new DateTimeOffset(leaf.NotAfter.ToUniversalTime(), TimeSpan.Zero);
        var maxExpiration = now.Add(MaxCacheDuration);
        var absoluteExpiration = notAfterUtc < maxExpiration ? notAfterUtc : maxExpiration;

        if (absoluteExpiration <= now)
            return;

        cache.Set(cacheKey, rawLeaf, new MemoryCacheEntryOptions
        {
            AbsoluteExpiration = absoluteExpiration,
            Size = 1
        });
    }
}
