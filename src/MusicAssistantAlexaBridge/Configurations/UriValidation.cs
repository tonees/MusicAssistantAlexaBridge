using System.Diagnostics.CodeAnalysis;

namespace MusicAssistantAlexaBridge.Configurations;

internal static class UriValidation
{
    public static bool TryCreateHttpUri(
        string? value,
        [NotNullWhen(true)] out Uri? uri,
        bool allowQuery = false,
        int maxLength = 4096)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
            return false;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme is not ("http" or "https"))
            return false;

        if (!string.IsNullOrEmpty(parsed.UserInfo) || !string.IsNullOrEmpty(parsed.Fragment))
            return false;

        if (!allowQuery && !string.IsNullOrEmpty(parsed.Query))
            return false;

        uri = parsed;
        return true;
    }

    public static bool IsDefaultHttps(Uri uri) =>
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        (uri.IsDefaultPort || uri.Port == 443);

    public static bool IsValidHostname(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !value.Contains('/') &&
        !value.Contains('@') &&
        Uri.CheckHostName(value) != UriHostNameType.Unknown;
}
