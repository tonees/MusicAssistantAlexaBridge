namespace MusicAssistantAlexaBridge.Configurations;

public sealed class BridgeOptions
{
    public string SkillHostname { get; set; } = "";
    public AlexaSettings Alexa { get; set; } = new();
    public AuthenticationSettings Authentication { get; set; } = new();
    public DashboardSettings Dashboard { get; set; } = new();
    public HomeAssistantSettings HomeAssistant { get; set; } = new();
    public MusicAssistantSettings MusicAssistant { get; set; } = new();
    public StorageSettings Storage { get; set; } = new();
    public OpenApiSettings OpenApi { get; set; } = new();
}

public sealed class AlexaSettings
{
    public string SkillId { get; set; } = "";
    public bool VerifySignature { get; set; } = true;
}

public sealed class AuthenticationSettings
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
}

public sealed class DashboardSettings
{
    public int RefreshIntervalSeconds { get; set; } = 10;
}

public sealed class HomeAssistantSettings
{
    public string ApiUrl { get; set; } = "";
    public string Token { get; set; } = "";
    public bool TrustIngress { get; set; }
}

public sealed class MusicAssistantSettings
{
    public string ApiUrl { get; set; } = "";
    public string Token { get; set; } = "";
    public string StreamHostname { get; set; } = "";
}

public sealed class StorageSettings
{
    public string DataDirectory { get; set; } = "./data";
}

public sealed class OpenApiSettings
{
    public bool Enabled { get; set; }
}
