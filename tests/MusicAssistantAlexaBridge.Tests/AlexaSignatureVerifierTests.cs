using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Services;
using Xunit;

namespace MusicAssistantAlexaBridge.Tests;

public sealed class AlexaSignatureVerifierTests
{
    private const string ValidCertUrl = "https://s3.amazonaws.com/echo.api/echo-api-cert-10.pem";
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-timestamp")]
    public async Task MissingOrInvalidTimestamp_IsRejected(string? timestamp)
    {
        using var harness = new VerifierHarness(FixedNow);
        var req = CreateRequest(ValidCertUrl, "c2ln");

        var result = await harness.Verifier.VerifyAsync(req, "{}"u8.ToArray(), timestamp);

        Assert.False(result.IsValid);
        Assert.Equal("Timestamp is missing or invalid", result.ErrorMessage);
    }

    [Theory]
    [InlineData(-151)]
    [InlineData(151)]
    public async Task TimestampOutsideWindow_IsRejected(int offsetSeconds)
    {
        using var harness = new VerifierHarness(FixedNow);
        var req = CreateRequest(ValidCertUrl, "c2ln");
        var ts = FixedNow.AddSeconds(offsetSeconds).ToString("O");

        var result = await harness.Verifier.VerifyAsync(req, "{}"u8.ToArray(), ts);

        Assert.False(result.IsValid);
        Assert.Contains("±150 seconds", result.ErrorMessage);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://s3.amazonaws.com/echo.api/echo-api-cert.pem")]
    [InlineData("https://evil.example.com/echo.api/echo-api-cert.pem")]
    [InlineData("https://s3.amazonaws.com:8443/echo.api/echo-api-cert.pem")]
    [InlineData("https://s3.amazonaws.com/echo.api/echo-api-cert.pem?x=1")]
    [InlineData("https://s3.amazonaws.com/echo.api/echo-api-cert.pem#frag")]
    [InlineData("https://user@s3.amazonaws.com/echo.api/echo-api-cert.pem")]
    [InlineData("https://s3.amazonaws.com/other/echo-api-cert.pem")]
    [InlineData("https://s3.amazonaws.com/echo.api/../secret.pem")]
    [InlineData("https://s3.amazonaws.com/echo.api/echo-api-cert.txt")]
    [InlineData("https://s3.amazonaws.com/echo.api/bad%20name.pem")]
    public async Task InvalidCertificateUrl_IsRejected(string certUrl)
    {
        using var harness = new VerifierHarness(FixedNow);
        var req = CreateRequest(certUrl, "c2ln");

        var result = await harness.Verifier.VerifyAsync(req, "{}"u8.ToArray(), FixedNow.ToString("O"));

        Assert.False(result.IsValid);
        Assert.Equal("SignatureCertChainUrl is invalid", result.ErrorMessage);
    }

    [Fact]
    public async Task MissingSignatureHeader_IsRejected()
    {
        using var harness = new VerifierHarness(FixedNow);
        var req = CreateRequest(ValidCertUrl, sig256: null, sig1: null);

        var result = await harness.Verifier.VerifyAsync(req, "{}"u8.ToArray(), FixedNow.ToString("O"));

        Assert.False(result.IsValid);
        Assert.Equal("Signature header is missing", result.ErrorMessage);
    }

    [Fact]
    public async Task OversizedSignatureHeader_IsRejected()
    {
        using var harness = new VerifierHarness(FixedNow);
        var req = CreateRequest(ValidCertUrl, sig256: new string('A', 16_385));

        var result = await harness.Verifier.VerifyAsync(req, "{}"u8.ToArray(), FixedNow.ToString("O"));

        Assert.False(result.IsValid);
        Assert.Equal("Signature header is too long", result.ErrorMessage);
    }

    [Fact]
    public async Task ValidSha256Signature_Succeeds()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateSelfSignedCertificate(rsa, FixedNow.AddDays(-1), FixedNow.AddDays(1), "echo-api.amazon.com");
        using var harness = new VerifierHarness(FixedNow);
        harness.SeedCachedCertificate(ValidCertUrl, cert);

        var body = Encoding.UTF8.GetBytes("{\"request\":{\"type\":\"LaunchRequest\"}}");
        var sig256 = Convert.ToBase64String(rsa.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var req = CreateRequest(ValidCertUrl, sig256: sig256);

        var result = await harness.Verifier.VerifyAsync(req, body, FixedNow.ToString("O"));

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task ValidSha1FallbackSignature_Succeeds()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateSelfSignedCertificate(rsa, FixedNow.AddDays(-1), FixedNow.AddDays(1), "echo-api.amazon.com");
        using var harness = new VerifierHarness(FixedNow);
        harness.SeedCachedCertificate(ValidCertUrl, cert);

        var body = Encoding.UTF8.GetBytes("{\"request\":{\"type\":\"LaunchRequest\"}}");
        var sig1 = Convert.ToBase64String(rsa.SignData(body, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));
        var req = CreateRequest(ValidCertUrl, sig256: null, sig1: sig1);

        var result = await harness.Verifier.VerifyAsync(req, body, FixedNow.ToString("O"));

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task TamperedBody_FailsSignatureVerification()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateSelfSignedCertificate(rsa, FixedNow.AddDays(-1), FixedNow.AddDays(1), "echo-api.amazon.com");
        using var harness = new VerifierHarness(FixedNow);
        harness.SeedCachedCertificate(ValidCertUrl, cert);

        var signedBody = Encoding.UTF8.GetBytes("{\"request\":{\"type\":\"LaunchRequest\"}}");
        var tamperedBody = Encoding.UTF8.GetBytes("{\"request\":{\"type\":\"IntentRequest\"}}");
        var sig256 = Convert.ToBase64String(rsa.SignData(signedBody, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var req = CreateRequest(ValidCertUrl, sig256: sig256);

        var result = await harness.Verifier.VerifyAsync(req, tamperedBody, FixedNow.ToString("O"));

        Assert.False(result.IsValid);
        Assert.Equal("Cryptographic signature is invalid", result.ErrorMessage);
    }

    [Fact]
    public async Task ExpiredCertificate_IsRejected()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateSelfSignedCertificate(rsa, FixedNow.AddDays(-10), FixedNow.AddMinutes(-1), "echo-api.amazon.com");
        using var harness = new VerifierHarness(FixedNow);
        harness.SeedCachedCertificate(ValidCertUrl, cert);

        var body = Encoding.UTF8.GetBytes("{}");
        var sig256 = Convert.ToBase64String(rsa.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var req = CreateRequest(ValidCertUrl, sig256: sig256);

        var result = await harness.Verifier.VerifyAsync(req, body, FixedNow.ToString("O"));

        Assert.False(result.IsValid);
        Assert.Equal("The certificate is outside its validity period", result.ErrorMessage);
    }

    [Fact]
    public async Task CertificateClient_RejectsNonSuccessStatus()
    {
        using var harness = new VerifierHarness(
            FixedNow,
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        var cert = await harness.CertificateClient.GetCertificateAsync(new Uri(ValidCertUrl));

        Assert.Null(cert);
    }

    [Fact]
    public async Task CertificateClient_RejectsOversizedResponse()
    {
        using var harness = new VerifierHarness(
            FixedNow,
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[33_000])
            }));

        var cert = await harness.CertificateClient.GetCertificateAsync(new Uri(ValidCertUrl));

        Assert.Null(cert);
    }

    [Fact]
    public async Task CertificateClient_RejectsCertificateWithoutAlexaSan()
    {
        using var rsa = RSA.Create(2048);
        using var wrongSanCert = CreateSelfSignedCertificate(rsa, FixedNow.AddDays(-1), FixedNow.AddDays(1), "other.example.com");
        var pem = wrongSanCert.ExportCertificatePem();
        using var harness = new VerifierHarness(
            FixedNow,
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(pem, Encoding.ASCII)
            }));

        var cert = await harness.CertificateClient.GetCertificateAsync(new Uri(ValidCertUrl));

        Assert.Null(cert);
    }

    private static HttpRequest CreateRequest(string? certUrl, string? sig256 = null, string? sig1 = null)
    {
        var context = new DefaultHttpContext();
        if (certUrl is not null)
            context.Request.Headers["SignatureCertChainUrl"] = certUrl;
        if (sig256 is not null)
            context.Request.Headers["Signature-256"] = sig256;
        if (sig1 is not null)
            context.Request.Headers["Signature"] = sig1;
        return context.Request;
    }

    private static X509Certificate2 CreateSelfSignedCertificate(
        RSA rsa,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter,
        string sanDnsName)
    {
        var request = new CertificateRequest(
            "CN=echo-api.amazon.com",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName(sanDnsName);
        request.CertificateExtensions.Add(sanBuilder.Build());
        return request.CreateSelfSigned(notBefore, notAfter);
    }

    private sealed class VerifierHarness : IDisposable
    {
        private readonly HttpClient _httpClient;
        private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32 });

        public VerifierHarness(DateTimeOffset utcNow, HttpMessageHandler? handler = null)
        {
            var timeProvider = new FixedTimeProvider(utcNow);
            _httpClient = handler is null ? new HttpClient() : new HttpClient(handler);
            CertificateClient = new AlexaCertificateClient(_httpClient, _cache, timeProvider);
            Verifier = new AlexaSignatureVerifier(
                CertificateClient,
                timeProvider,
                NullLogger<AlexaSignatureVerifier>.Instance);
        }

        public AlexaCertificateClient CertificateClient { get; }
        public AlexaSignatureVerifier Verifier { get; }

        public void SeedCachedCertificate(string certUrl, X509Certificate2 cert)
        {
            _cache.Set($"alexa-cert:{certUrl}", cert.RawData, new MemoryCacheEntryOptions { Size = 1 });
        }

        public void Dispose()
        {
            _cache.Dispose();
            _httpClient.Dispose();
        }
    }
}
