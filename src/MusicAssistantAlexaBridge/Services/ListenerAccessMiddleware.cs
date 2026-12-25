using Microsoft.Extensions.Options;
using MusicAssistantAlexaBridge.Configurations;

namespace MusicAssistantAlexaBridge.Services;

public sealed class ListenerAccessMiddleware(
    IOptions<ListenerAccessOptions> options) : IMiddleware
{
    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var ports = options.Value;
        if (!IsAllowed(
                context.Connection.LocalPort,
                ports.PublicPort,
                ports.PrivatePort,
                context.Request.Method,
                context.Request.Path.Value,
                context.Request.QueryString.HasValue))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    }

    public static bool IsAllowed(
        int localPort,
        int publicPort,
        int privatePort,
        string method,
        string? path,
        bool hasQueryString)
    {
        var isPost = HttpMethods.IsPost(method);
        var isAlexaPath = string.Equals(path?.TrimEnd('/'), "/alexa", StringComparison.OrdinalIgnoreCase);

        if (localPort == publicPort)
            return isPost &&
                string.Equals(path, "/alexa", StringComparison.Ordinal) &&
                !hasQueryString;

        if (localPort == privatePort)
            return !(isPost && isAlexaPath);

        return false;
    }
}
