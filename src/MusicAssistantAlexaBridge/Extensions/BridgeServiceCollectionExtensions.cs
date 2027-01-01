using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using MusicAssistantAlexaBridge.Abstractions;
using MusicAssistantAlexaBridge.Clients;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.Serialization;
using MusicAssistantAlexaBridge.Services;
using MusicAssistantAlexaBridge.Storage.Json;

namespace MusicAssistantAlexaBridge.Extensions;

public static class BridgeServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddBridgeServices(
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            services.AddProblemDetails();
            services.AddValidation();
            services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, BridgeJsonContext.Default));
            services.AddMemoryCache(options => options.SizeLimit = 32);
            services.AddSingleton(TimeProvider.System);
            services.AddHealthChecks().AddCheck<BridgeHealthCheck>("storage");

            services.AddBridgeAuthentication();
            services.AddBridgeOptions(configuration, environment);
            services.AddBridgeCoreServices();
            services.AddBridgeHttpClients();
            services.AddBridgeOpenApi();

            return services;
        }
    }

    private static void AddBridgeAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(BasicAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, BasicAuthenticationHandler>(
                BasicAuthenticationHandler.SchemeName,
                _ => { });
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build());
    }

    private static void AddBridgeOptions(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        services.AddSingleton<IValidateOptions<BridgeOptions>, BridgeOptionsValidator>();
        services.AddOptions<BridgeOptions>()
            .BindConfiguration("Bridge")
            .PostConfigure(options => NormalizeOptions(options, environment))
            .ValidateOnStart();

        services.AddOptions<ListenerAccessOptions>()
            .Configure(options =>
            {
                options.PublicPort = ReadEndpointPort(configuration, "AlexaPublic");
                options.PrivatePort = ReadEndpointPort(configuration, "PrivateApi");
            })
            .Validate(
                options => options.PublicPort != options.PrivatePort,
                "The AlexaPublic and PrivateApi Kestrel endpoints must use different ports.")
            .ValidateOnStart();
    }

    private static void AddBridgeCoreServices(this IServiceCollection services)
    {
        services.AddSingleton<ListenerAccessMiddleware>();
        services.AddJsonDeviceStore();
        services.AddSingleton<IPlaybackStateStore, InMemoryPlaybackStateStore>();
        services.AddSingleton<IInvocationLogStore, InMemoryInvocationLogStore>();
        services.AddSingleton<IInteractionModelCatalog, FileInteractionModelCatalog>();
        services.AddSingleton<IAlexaSpeechLocalizer, AlexaSpeechLocalizer>();
        services.AddSingleton<IStreamUrlNormalizer, StreamUrlNormalizer>();
        services.AddSingleton<IDeviceAutoPairer, DeviceAutoPairer>();
        services.AddHostedService<StateStoreInitializer>();
        services.AddTransient<IAlexaSignatureVerifier, AlexaSignatureVerifier>();
        services.AddTransient<IAlexaHandler, AlexaHandler>();
    }

    private static void AddBridgeHttpClients(this IServiceCollection services)
    {
        services.AddHttpClient<IAlexaCertificateClient, AlexaCertificateClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            });

        services.AddHttpClient(CachedMusicAssistantClient.HttpClientName, (serviceProvider, client) =>
            {
                var cfg = serviceProvider.GetRequiredService<IOptions<BridgeOptions>>().Value;
                client.Timeout = TimeSpan.FromSeconds(10);
                if (!string.IsNullOrWhiteSpace(cfg.MusicAssistant.ApiUrl))
                    client.BaseAddress = new Uri($"{cfg.MusicAssistant.ApiUrl}/");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            });
        services.AddSingleton<IMusicAssistantClient, CachedMusicAssistantClient>();

        services.AddHttpClient<IHomeAssistantClient, HomeAssistantClient>((serviceProvider, client) =>
        {
            var cfg = serviceProvider.GetRequiredService<IOptions<BridgeOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(10);
            if (!string.IsNullOrWhiteSpace(cfg.HomeAssistant.ApiUrl))
                client.BaseAddress = new Uri($"{cfg.HomeAssistant.ApiUrl}/");
        });
    }

    private static void AddBridgeOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo
                {
                    Title = "Music Assistant Alexa Bridge API",
                    Version = "v1",
                    Description = "Bridge between Music Assistant and an Amazon Alexa AudioPlayer skill."
                };
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["Basic"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "basic",
                    Description = "HTTP Basic authentication."
                };
                return Task.CompletedTask;
            });
            options.AddOperationTransformer((operation, context, _) =>
            {
                var allowAnonymous = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<IAllowAnonymous>()
                    .Any();
                if (!allowAnonymous)
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Basic", context.Document)] = []
                    });
                }

                return Task.CompletedTask;
            });
        });
    }

    private static void NormalizeOptions(BridgeOptions options, IWebHostEnvironment environment)
    {
        options.Alexa ??= new();
        options.Authentication ??= new();
        options.Storage ??= new();
        options.HomeAssistant ??= new();
        options.MusicAssistant ??= new();
        options.SkillHostname = NormalizeWithoutTrailingSlash(options.SkillHostname);
        options.Alexa.SkillId = Normalize(options.Alexa.SkillId);
        options.Authentication.Username = Normalize(options.Authentication.Username);
        options.HomeAssistant.ApiUrl = NormalizeWithoutTrailingSlash(options.HomeAssistant.ApiUrl);
        options.HomeAssistant.Token = Normalize(options.HomeAssistant.Token);
        options.MusicAssistant.ApiUrl = NormalizeWithoutTrailingSlash(options.MusicAssistant.ApiUrl);
        options.MusicAssistant.StreamHostname =
            NormalizeWithoutTrailingSlash(options.MusicAssistant.StreamHostname);
        options.MusicAssistant.Token = Normalize(options.MusicAssistant.Token);
        options.Storage.DataDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(options.Storage.DataDirectory)
                ? "./data"
                : options.Storage.DataDirectory,
            environment.ContentRootPath);
    }

    public static int ReadEndpointPort(IConfiguration configuration, string endpointName)
    {
        var key = $"Kestrel:Endpoints:{endpointName}:Url";
        var value = configuration[key];
        var normalized = NormalizeWildcardBindUrl(value);
        if (UriValidation.TryCreateHttpUri(normalized, out var endpoint) &&
            !string.IsNullOrEmpty(endpoint.Host) &&
            endpoint.Port is >= 1 and <= 65535 &&
            endpoint.AbsolutePath == "/")
            return endpoint.Port;

        throw new InvalidOperationException(
            $"{key} must be an absolute HTTP(S) URL with a host and no path, query, or fragment.");
    }

    private static string? NormalizeWildcardBindUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;

        var trimmed = value.Trim();
        if (trimmed.StartsWith("http://+:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("http://*:", StringComparison.OrdinalIgnoreCase))
            return string.Concat("http://0.0.0.0:", trimmed.AsSpan("http://+:".Length));

        if (trimmed.StartsWith("https://+:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://*:", StringComparison.OrdinalIgnoreCase))
            return string.Concat("https://0.0.0.0:", trimmed.AsSpan("https://+:".Length));

        return trimmed;
    }

    private static string Normalize(string? value) => (value ?? "").Trim();

    private static string NormalizeWithoutTrailingSlash(string? value) => Normalize(value).TrimEnd('/');
}
