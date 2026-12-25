namespace MusicAssistantAlexaBridge.Abstractions;

public interface IAlexaHandler
{
    Task<IResult> HandleAsync(HttpRequest req, CancellationToken cancellationToken = default);
}
