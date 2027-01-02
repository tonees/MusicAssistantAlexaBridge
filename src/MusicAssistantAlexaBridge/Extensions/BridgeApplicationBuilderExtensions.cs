using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;
using MusicAssistantAlexaBridge.DTOs;
using MusicAssistantAlexaBridge.Endpoints;
using MusicAssistantAlexaBridge.Serialization;
using MusicAssistantAlexaBridge.Services;
using Scalar.AspNetCore;

namespace MusicAssistantAlexaBridge.Extensions;

public static partial class BridgeApplicationBuilderExtensions
{
    extension(WebApplication app)
    {
        public WebApplication UseBridgeEndpoints()
        {
            var cfg = app.Services.GetRequiredService<IOptions<BridgeOptions>>().Value;
            if (!cfg.Alexa.VerifySignature)
                LogSignatureVerificationDisabled(app.Logger);

            app.UseExceptionHandler();
            app.UseMiddleware<ListenerAccessMiddleware>();
            app.UseAuthentication();
            app.UseAuthorization();
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                    context.Response.Headers["X-Bridge-Version"] = BridgeVersion.Current;

                await next();
            });

            app.UseDefaultFiles();
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = context =>
                    context.Context.Response.Headers.CacheControl = "no-cache"
            });

            if (app.Environment.IsDevelopment() || cfg.OpenApi.Enabled)
            {
                app.MapOpenApi("/openapi/{documentName}.json");
                app.MapScalarApiReference(options =>
                {
                    options.WithTitle("Music Assistant Alexa Bridge - API Reference")
                        .WithOpenApiRoutePattern("/openapi/{documentName}.json")
                        .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);
                });
            }

            app.MapGet("/devices", (HttpResponse response, IWebHostEnvironment env) =>
                ServePage(response, env, "index.html")).ExcludeFromDescription();
            app.MapGet("/setup", (HttpResponse response, IWebHostEnvironment env) =>
                ServePage(response, env, "index.html")).ExcludeFromDescription();

            app.MapHealthChecks("/health", new HealthCheckOptions
            {
                ResponseWriter = static (context, report) =>
                    context.Response.WriteAsJsonAsync(
                        new StatusResponseDto(report.Status == HealthStatus.Healthy ? "ok" : "unhealthy"),
                        BridgeJsonContext.Default.StatusResponseDto)
            }).AllowAnonymous();

            app.MapAlexaEndpoints();
            app.MapMusicAssistantEndpoints();
            app.MapArtworkEndpoints();
            app.MapDevicesEndpoints();
            app.MapDashboardEndpoints();
            app.MapDiagnosticsEndpoints();
            app.MapSetupEndpoints();

            return app;
        }
    }

    private static IResult ServePage(
        HttpResponse response,
        IWebHostEnvironment environment,
        string fileName)
    {
        response.Headers.CacheControl = "no-cache";
        var webRoot = environment.WebRootPath ??
            Path.Combine(environment.ContentRootPath, "wwwroot");
        return Results.File(Path.Combine(webRoot, fileName), "text/html");
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Amazon Alexa signature verification is disabled. Enable Bridge:Alexa:VerifySignature when exposing /alexa publicly.")]
    private static partial void LogSignatureVerificationDisabled(ILogger logger);
}
