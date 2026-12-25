namespace MusicAssistantAlexaBridge.Models;

public sealed record HomeAssistantCommandResult
{
    public static HomeAssistantCommandResult Unreachable { get; } = new(false, null);

    private HomeAssistantCommandResult(bool isSuccess, int? statusCode)
    {
        IsSuccess = isSuccess;
        StatusCode = statusCode;
    }

    public bool IsSuccess { get; }

    public int? StatusCode { get; }

    public static HomeAssistantCommandResult Success(int statusCode) => new(true, statusCode);

    public static HomeAssistantCommandResult HttpError(int statusCode) => new(false, statusCode);
}
