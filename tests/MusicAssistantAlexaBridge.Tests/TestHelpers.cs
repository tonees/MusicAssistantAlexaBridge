using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Services;

namespace MusicAssistantAlexaBridge.Tests;

internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}

internal sealed class ManualTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = initialUtcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        : this((req, _) => Task.FromResult(handler(req)))
    {
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        handler(request, cancellationToken);
}

internal sealed record InvocationResponse(int StatusCode, JsonDocument? Response) : IDisposable
{
    public void Dispose() => Response?.Dispose();
}

internal sealed class AlexaHandlerHarness : IDisposable
{
    public const string DefaultSkillId = "amzn1.ask.skill.test";

    private readonly HttpClient _httpClient;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 32 });
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging()
        .AddProblemDetails()
        .Configure<JsonOptions>(_ => { })
        .BuildServiceProvider();

    private AlexaHandlerHarness(
        string skillId,
        string maApiUrl,
        HttpMessageHandler? maHandler,
        TimeProvider? timeProvider)
    {
        var clock = timeProvider ?? TimeProvider.System;
        _httpClient = maHandler is null ? new HttpClient() : new HttpClient(maHandler);
        if (!string.IsNullOrWhiteSpace(maApiUrl))
            _httpClient.BaseAddress = new Uri($"{maApiUrl}/");

        var config = new BridgeOptions
        {
            Alexa = new()
            {
                SkillId = skillId,
                VerifySignature = false
            },
            Authentication = new()
            {
                Username = "test",
                Password = "temporary-test-password"
            },
            MusicAssistant = new()
            {
                ApiUrl = maApiUrl
            }
        };
        var options = Options.Create(config);
        DeviceStore = new InMemoryDeviceStore(clock);
        PlaybackStore = new InMemoryPlaybackStateStore(clock);
        LogStore = new InMemoryInvocationLogStore(clock);
        PlaybackStore.LatestStream = new StreamPayloadDto(
            "https://media.example.test/track.mp3",
            Title: "Test track",
            Artist: "Test artist",
            ImageUrl: "https://media.example.test/art.jpg",
            Token: "stream-token");
        var maClient = new MusicAssistantClient(
            _httpClient,
            options,
            NullLogger<MusicAssistantClient>.Instance);
        var autoPairer = new DeviceAutoPairer(
            DeviceStore,
            PlaybackStore,
            LogStore,
            maClient,
            clock);
        Handler = new AlexaHandler(
            options,
            DeviceStore,
            PlaybackStore,
            LogStore,
            maClient,
            autoPairer,
            new AlexaSignatureVerifier(
                new AlexaCertificateClient(_httpClient, _cache, clock),
                clock,
                NullLogger<AlexaSignatureVerifier>.Instance),
            new AlexaSpeechLocalizer(),
            clock);
    }

    public static Task<AlexaHandlerHarness> CreateAsync(
        string skillId = DefaultSkillId,
        string maApiUrl = "",
        HttpMessageHandler? maHandler = null,
        TimeProvider? timeProvider = null) =>
        Task.FromResult(new AlexaHandlerHarness(skillId, maApiUrl, maHandler, timeProvider));

    public InMemoryDeviceStore DeviceStore { get; }
    public InMemoryPlaybackStateStore PlaybackStore { get; }
    public InMemoryInvocationLogStore LogStore { get; }
    public AlexaHandler Handler { get; }

    public DefaultHttpContext CreateContext() => new() { RequestServices = _services };

    public async Task<InvocationResponse> InvokeAsync(string body)
    {
        var context = CreateContext();
        var requestBytes = Encoding.UTF8.GetBytes(body);
        context.Request.Body = new MemoryStream(requestBytes);
        context.Request.ContentLength = requestBytes.Length;
        context.Response.Body = new MemoryStream();

        var result = await Handler.HandleAsync(context.Request);
        await result.ExecuteAsync(context);

        if (context.Response.Body.Length == 0)
            return new InvocationResponse(context.Response.StatusCode, null);

        context.Response.Body.Position = 0;
        return new InvocationResponse(context.Response.StatusCode, await JsonDocument.ParseAsync(context.Response.Body));
    }

    public static string Request(
        string type,
        string? skillId = null,
        string? intentName = null,
        string? token = null,
        long? offsetInMilliseconds = null,
        string? deviceId = null,
        string? locale = null,
        IReadOnlyDictionary<string, object>? supportedInterfaces = null,
        object? error = null)
    {
        var request = new Dictionary<string, object?> { ["type"] = type };
        if (intentName is not null) request["intent"] = new { name = intentName };
        if (token is not null) request["token"] = token;
        if (offsetInMilliseconds is not null) request["offsetInMilliseconds"] = offsetInMilliseconds;
        if (locale is not null) request["locale"] = locale;
        if (error is not null) request["error"] = error;

        object? device = deviceId is null && supportedInterfaces is null
            ? null
            : new { deviceId, supportedInterfaces };

        return JsonSerializer.Serialize(new
        {
            context = new
            {
                System = new
                {
                    application = new { applicationId = skillId ?? DefaultSkillId },
                    device
                }
            },
            request
        });
    }

    public void Dispose()
    {
        _cache.Dispose();
        _httpClient.Dispose();
        _services.Dispose();
    }
}
