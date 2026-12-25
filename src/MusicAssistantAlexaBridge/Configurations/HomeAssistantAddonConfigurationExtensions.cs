using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;

namespace MusicAssistantAlexaBridge.Configurations;

public static class HomeAssistantAddonConfigurationExtensions
{
    public const string DefaultOptionsPath = "/data/options.json";
    public const string SupervisorCoreApiUrl = "http://supervisor/core";

    private static readonly FrozenDictionary<string, string> KeyMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["skill_hostname"] = "Bridge:SkillHostname",
            ["skill_id"] = "Bridge:Alexa:SkillId",
            ["verify_signature"] = "Bridge:Alexa:VerifySignature",
            ["auth_username"] = "Bridge:Authentication:Username",
            ["auth_password"] = "Bridge:Authentication:Password",
            ["stream_hostname"] = "Bridge:MusicAssistant:StreamHostname",
            ["music_assistant_api_url"] = "Bridge:MusicAssistant:ApiUrl",
            ["music_assistant_token"] = "Bridge:MusicAssistant:Token",
            ["home_assistant_api_url"] = "Bridge:HomeAssistant:ApiUrl",
            ["home_assistant_token"] = "Bridge:HomeAssistant:Token",
            ["dashboard_refresh_interval_seconds"] = "Bridge:Dashboard:RefreshIntervalSeconds",
            ["openapi_enabled"] = "Bridge:OpenApi:Enabled"
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    extension(IConfigurationBuilder builder)
    {
        public IConfigurationBuilder AddHomeAssistantAddonOptions(
            string optionsPath = DefaultOptionsPath,
            Func<string, string?>? getEnvironmentVariable = null)
        {
            var mapped = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(optionsPath))
            {
                using var stream = File.OpenRead(optionsPath);
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in doc.RootElement.EnumerateObject())
                    {
                        if (!KeyMap.TryGetValue(property.Name, out var targetKey))
                            continue;

                        var value = ReadScalarValue(property.Value);
                        if (value is not null)
                            mapped[targetKey] = value;
                    }
                }
            }

            var readEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
            var supervisorToken = readEnv("SUPERVISOR_TOKEN");
            if (!string.IsNullOrWhiteSpace(supervisorToken))
            {
                mapped["Bridge:HomeAssistant:TrustIngress"] = "true";

                var hasCustomHaUrl = mapped.TryGetValue("Bridge:HomeAssistant:ApiUrl", out var haUrl) &&
                    !string.IsNullOrWhiteSpace(haUrl);
                var hasCustomHaToken = mapped.TryGetValue("Bridge:HomeAssistant:Token", out var haToken) &&
                    !string.IsNullOrWhiteSpace(haToken);

                if (!hasCustomHaUrl && !hasCustomHaToken)
                {
                    mapped["Bridge:HomeAssistant:ApiUrl"] = SupervisorCoreApiUrl;
                    mapped["Bridge:HomeAssistant:Token"] = supervisorToken.Trim();
                }
            }

            if (mapped.Count > 0)
                builder.AddInMemoryCollection(mapped);

            return builder;
        }
    }

    private static string? ReadScalarValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => element.TryGetInt64(out var i)
            ? i.ToString(CultureInfo.InvariantCulture)
            : element.GetDouble().ToString(CultureInfo.InvariantCulture),
        _ => null
    };
}
