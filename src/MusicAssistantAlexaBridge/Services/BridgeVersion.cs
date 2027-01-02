using System.Reflection;

namespace MusicAssistantAlexaBridge.Services;

public static class BridgeVersion
{
    public static string Current { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var assembly = typeof(BridgeVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var trimmed = informational.Trim();
            var plusIndex = trimmed.IndexOf('+', StringComparison.Ordinal);
            return plusIndex > 0 ? trimmed[..plusIndex] : trimmed;
        }

        var version = assembly.GetName().Version;
        if (version is null)
            return "0.0.0";

        var build = version.Build >= 0 ? version.Build : 0;
        return $"{version.Major}.{version.Minor}.{build}";
    }
}
